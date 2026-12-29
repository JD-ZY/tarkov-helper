namespace TarkovHelper.Core;

// A small text file of things that went wrong, for the player to look at or
// attach to a bug report. It never leaves the PC by itself.
public static class AppLog
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Lock = new();

    // Null (nothing is written) until the app sets it.
    public static string? FilePath { get; set; }

    public static void Write(string what, Exception? exception = null)
    {
        if (FilePath is not { } path)
        {
            return;
        }

        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                {
                    File.Move(path, path + ".old", overwrite: true);
                }
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {what}{Environment.NewLine}" +
                    (exception is null ? string.Empty : exception + Environment.NewLine));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nowhere left to report it.
        }
    }
}
