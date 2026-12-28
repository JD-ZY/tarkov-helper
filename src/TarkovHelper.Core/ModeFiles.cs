using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

// Naming and resetting of files that belong to one in-game character. EFT's
// three modes are separate characters, so nothing the player has done may be
// shared between them.
internal static class ModeFiles
{
    // Regular has no suffix, so files from before modes were told apart stay valid.
    public static string Suffix(GameMode mode) => mode switch
    {
        GameMode.Pve => "-pve",
        GameMode.PvpSeason => "-season",
        _ => string.Empty,
    };

    // Keeps a copy of something about to be cleared, since what the player
    // entered by hand can't be recovered from the logs.
    public static void BackUp(string filePath, DateTime time)
    {
        if (File.Exists(filePath))
        {
            File.Copy(filePath, Path.ChangeExtension(filePath, $".before-{time:yyyyMMdd-HHmmss}.json"), overwrite: true);
        }
    }

    // For files the player fills in by hand: if the file was last saved
    // before this character existed, it describes a previous one. Saving
    // (including the clearing itself) makes the file newer than the
    // character, so seeing the same character in the logs again does nothing.
    public static bool ClearIfOlderThan(string filePath, DateTime characterCreatedAt)
    {
        if (!File.Exists(filePath) || File.GetLastWriteTime(filePath) >= characterCreatedAt)
        {
            return false;
        }

        BackUp(filePath, characterCreatedAt);
        File.WriteAllText(filePath, "{}");
        return true;
    }
}
