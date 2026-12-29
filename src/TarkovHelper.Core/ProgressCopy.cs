using System.IO.Compression;
using System.Text.Json;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// A copy of everything the player has done and set, in one zip file: for
// another PC, or to go back to. Game data isn't in it, as that can be fetched
// again.
public static class ProgressCopy
{
    private const string WaitingName = "progress-to-load.zip";
    private const long MaxFileBytes = 20 * 1024 * 1024;

    private static readonly string[] PerMode = { "quest-progress", "active-quests", "quest-steps", "hideout-levels", "character", "stash" };

    private static readonly HashSet<string> FileNames = PerMode
        .SelectMany(f => Enum.GetValues<GameMode>().Select(m => $"{f}{ModeFiles.Suffix(m)}.json"))
        .Append("characters.json")
        .Append("settings.json")
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static void Save(string appDataFolder, string zipPath)
    {
        // Made under another name first, so that a copy that fails halfway
        // doesn't take the place of a good one.
        var temporary = zipPath + ".tmp";
        File.Delete(temporary);
        using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
        {
            foreach (var path in FileNames.Select(n => Path.Combine(appDataFolder, n)).Where(File.Exists))
            {
                // Keeps the time it was saved, which says whether it's about
                // the current character (see ModeFiles.ClearIfOlderThan).
                zip.CreateEntryFromFile(path, Path.GetFileName(path));
            }
        }
        File.Move(temporary, zipPath, overwrite: true);
    }

    // Puts a copy in line for the next start: until then the app would only
    // write over it. False if it isn't one.
    public static bool LoadAtNextStart(string appDataFolder, string zipPath)
    {
        if (!IsCopy(zipPath))
        {
            return false;
        }

        File.Copy(zipPath, Path.Combine(appDataFolder, WaitingName), overwrite: true);
        return true;
    }

    // True if a copy was waiting and is now in place. What was there before is
    // kept in a copy of its own.
    public static bool LoadWaiting(string appDataFolder, DateTime now)
    {
        var waiting = Path.Combine(appDataFolder, WaitingName);
        if (!File.Exists(waiting))
        {
            return false;
        }

        try
        {
            if (!IsCopy(waiting))
            {
                return false;
            }

            Save(appDataFolder, Path.Combine(appDataFolder, $"progress-before-{now:yyyyMMdd-HHmmss}.zip"));
            using var zip = ZipFile.OpenRead(waiting);
            foreach (var name in FileNames)
            {
                // Something the copy doesn't have wasn't there when it was made.
                File.Delete(Path.Combine(appDataFolder, name));
                zip.GetEntry(name)?.ExtractToFile(Path.Combine(appDataFolder, name));
            }
            return true;
        }
        finally
        {
            File.Delete(waiting);
        }
    }

    private static bool IsCopy(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries)
            {
                if (!FileNames.Contains(entry.FullName) || entry.Length > MaxFileBytes)
                {
                    return false;
                }

                using var stream = entry.Open();
                using var _ = JsonDocument.Parse(stream);
            }
            return zip.Entries.Count > 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
