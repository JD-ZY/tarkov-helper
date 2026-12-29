using System.IO.Compression;

namespace TarkovHelper.Core.Tests;

public sealed class ProgressCopyTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;
    private readonly string _other = Directory.CreateTempSubdirectory().FullName;
    private string ZipPath => Path.Combine(_folder, "copy.zip");

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
        Directory.Delete(_other, recursive: true);
    }

    [Fact]
    public void ACopy_ReplacesTheProgressSomewhereElseAtTheNextStart()
    {
        var saved = new DateTime(2026, 12, 20, 12, 0, 0);
        File.WriteAllText(Path.Combine(_folder, "quest-progress-season.json"), "[\"a\"]");
        File.SetLastWriteTime(Path.Combine(_folder, "quest-progress-season.json"), saved);
        File.WriteAllText(Path.Combine(_folder, "items-cache.json"), "{}");
        File.WriteAllText(Path.Combine(_other, "quest-progress-season.json"), "[\"b\"]");
        File.WriteAllText(Path.Combine(_other, "stash.json"), "{}");
        File.WriteAllText(Path.Combine(_other, "items-cache.json"), "{\"kept\":1}");

        ProgressCopy.Save(_folder, ZipPath);
        Assert.False(ProgressCopy.LoadWaiting(_other, DateTime.Now));
        Assert.True(ProgressCopy.LoadAtNextStart(_other, ZipPath));
        Assert.Equal("[\"b\"]", File.ReadAllText(Path.Combine(_other, "quest-progress-season.json")));

        Assert.True(ProgressCopy.LoadWaiting(_other, new DateTime(2026, 12, 29)));

        Assert.Equal("[\"a\"]", File.ReadAllText(Path.Combine(_other, "quest-progress-season.json")));
        Assert.Equal(saved, File.GetLastWriteTime(Path.Combine(_other, "quest-progress-season.json")));
        Assert.False(File.Exists(Path.Combine(_other, "stash.json")));
        Assert.Equal("{\"kept\":1}", File.ReadAllText(Path.Combine(_other, "items-cache.json")));
        Assert.False(ProgressCopy.LoadWaiting(_other, DateTime.Now));

        // And back again.
        Assert.True(ProgressCopy.LoadAtNextStart(_other, Path.Combine(_other, "progress-before-20261229-000000.zip")));
        ProgressCopy.LoadWaiting(_other, DateTime.Now);
        Assert.Equal("[\"b\"]", File.ReadAllText(Path.Combine(_other, "quest-progress-season.json")));
        Assert.True(File.Exists(Path.Combine(_other, "stash.json")));
    }

    [Theory]
    [InlineData("../settings.json", "{}")]
    [InlineData("virus.exe", "{}")]
    [InlineData("settings.json", "not json")]
    public void AnythingElse_IsRefused(string name, string content)
    {
        using (var zip = ZipFile.Open(ZipPath, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(content);
        }

        Assert.False(ProgressCopy.LoadAtNextStart(_other, ZipPath));
        Assert.Empty(Directory.GetFiles(_other));
    }

    [Fact]
    public void AFileThatIsNoZip_IsRefused()
    {
        File.WriteAllText(ZipPath, "hello");
        Assert.False(ProgressCopy.LoadAtNextStart(_other, ZipPath));
    }
}
