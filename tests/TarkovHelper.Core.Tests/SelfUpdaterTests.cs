using System.Diagnostics;
using System.IO.Compression;
using TarkovHelper.Core;

namespace TarkovHelper.Core.Tests;

public sealed class SelfUpdaterTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("O'Brien é ").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string MakeZip(params (string Name, string Text)[] files)
    {
        var path = Path.Combine(_folder, "update.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
        return path;
    }

    [Fact]
    public void BuildUpdateScript_WaitsOnGivenProcessId() =>
        Assert.Contains("Get-Process -Id 12345", SelfUpdater.BuildUpdateScript(12345, "C:\\Temp\\new", "C:\\App", "C:\\App\\x.exe"));

    // Runs the real script, on folders with an apostrophe and an accent.
    [Fact]
    public void UpdateScript_ReplacesFilesLeavesOthersAndStartsTheApp()
    {
        var install = Directory.CreateDirectory(Path.Combine(_folder, "install")).FullName;
        File.WriteAllText(Path.Combine(install, "app.cmd"), "old and a different length");
        File.WriteAllText(Path.Combine(install, "mine.txt"), "keep");
        var unpacked = SelfUpdater.Unpack(
            MakeZip(("app.cmd", "@echo started> \"%~dp0started.txt\""), ("sub/new.txt", "new")), "app.cmd");

        // The script waits for this process, so give it one that's gone.
        var script = SelfUpdater.BuildUpdateScript(int.MaxValue, unpacked, install + "\\", Path.Combine(install, "app.cmd"));
        var scriptPath = Path.Combine(_folder, "update.ps1");
        File.WriteAllText(scriptPath, script, new System.Text.UTF8Encoding(true));
        using var process = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        })!;
        Assert.True(process.WaitForExit(30_000));

        Assert.Equal("new", File.ReadAllText(Path.Combine(install, "sub", "new.txt")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(install, "mine.txt")));
        Assert.StartsWith("@echo", File.ReadAllText(Path.Combine(install, "app.cmd")));
        Assert.True(SpinWait.SpinUntil(() => File.Exists(Path.Combine(install, "started.txt")), 10_000));
        Assert.False(Directory.Exists(unpacked));
        Assert.False(File.Exists(scriptPath));
        Thread.Sleep(500); // lets the started program let go of the folder
    }

    [Fact]
    public void Unpack_RefusesAZipWithoutTheApp()
    {
        var zip = MakeZip(("readme.txt", "hello"));

        Assert.Throws<InvalidDataException>(() => SelfUpdater.Unpack(zip, "app.exe"));
    }
}
