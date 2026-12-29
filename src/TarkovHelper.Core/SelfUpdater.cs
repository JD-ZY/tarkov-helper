using System.Diagnostics;
using System.IO.Compression;

namespace TarkovHelper.Core;

// Replaces the running app's own files with a freshly downloaded update and
// relaunches. A running .exe can't overwrite itself on Windows, so this
// unpacks the update next to it in the temp folder, then hands off to a
// short-lived PowerShell script that waits for this process to exit, copies
// the files over and starts the new exe.
//
// Versions up to 1.2.0 unpack the zip straight over their install folder, so
// a release must stay a flat zip with TarkovHelper.App.exe at the top.
public class SelfUpdater
{
    // Split out from ApplyUpdateAndRestart so the script content itself
    // (the part with actual logic worth getting wrong) is testable without
    // triggering the process-exit side effect below.
    internal static string BuildUpdateScript(int waitForPid, string unpackedDir, string installDir, string exePath)
    {
        // Waits on the PID rather than a fixed sleep, since shutdown time
        // isn't constant across machines. Robocopy retries files that are
        // still in use for a moment (antivirus scans a new exe), and leaves
        // anything that isn't in the update alone. The app is started again
        // whatever happens, so a failed update never leaves it closed.
        return $$"""
            while (Get-Process -Id {{waitForPid}} -ErrorAction SilentlyContinue) {
                Start-Sleep -Milliseconds 200
            }
            & robocopy.exe {{Quote(unpackedDir)}} {{Quote(installDir.TrimEnd('\\'))}} /E /R:15 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
            Remove-Item -LiteralPath {{Quote(unpackedDir)}} -Recurse -Force -ErrorAction SilentlyContinue
            Start-Process -FilePath {{Quote(exePath)}}
            Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force -ErrorAction SilentlyContinue
            """;
    }

    // A single-quoted PowerShell string: only the quote itself is special,
    // and Windows user names can have one ("O'Brien").
    private static string Quote(string text) => $"'{text.Replace("'", "''")}'";

    // Unpacks the update, checking that it is one. Takes a while, so not on
    // the UI thread. Returns the folder to pass to ApplyUpdateAndRestart.
    public static string Unpack(string zipPath, string exeName)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"TarkovHelperUpdate_{Guid.NewGuid():N}");
        try
        {
            ZipFile.ExtractToDirectory(zipPath, folder);
            if (!File.Exists(Path.Combine(folder, exeName)))
            {
                throw new InvalidDataException("The update doesn't contain the app.");
            }
        }
        catch (Exception)
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
            throw;
        }

        File.Delete(zipPath);
        return folder;
    }

    // Exits the CURRENT process - control never returns to the caller on
    // success. installDir is the folder containing the running exe.
    public void ApplyUpdateAndRestart(string unpackedDir, string installDir, string exeName)
    {
        var scriptPath = Path.Combine(Path.GetTempPath(), $"TarkovHelperUpdate_{Guid.NewGuid()}.ps1");
        var script = BuildUpdateScript(Environment.ProcessId, unpackedDir, installDir, Path.Combine(installDir, exeName));

        // With a byte order mark: without one, Windows PowerShell misreads
        // any accented letter in the paths.
        File.WriteAllText(scriptPath, script, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
        });

        Environment.Exit(0);
    }
}
