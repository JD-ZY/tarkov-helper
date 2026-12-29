using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using SkiaSharp;
using SkiaSharp.Views.WPF;

namespace TarkovHelper.App;

// Item pictures, from the ones that come with the app for recognising items.
// Read with SkiaSharp because not every PC can open WebP by itself. Used in
// XAML as a converter from an item's ID.
public sealed class ItemIcons : IValueConverter
{
    private const int MaxKept = 600;
    private static readonly Dictionary<string, BitmapSource?> Icons = new();

    // Pictures of items newer than this version of the app.
    public static string? DownloadedFolder { get; set; }

    // Look again for ones that weren't there before.
    public static void ForgetMissing()
    {
        foreach (var id in Icons.Where(i => i.Value is null).Select(i => i.Key).ToList())
        {
            Icons.Remove(id);
        }
    }

    public static BitmapSource? Find(string? itemId)
    {
        if (string.IsNullOrEmpty(itemId))
        {
            return null;
        }

        if (!Icons.TryGetValue(itemId, out var icon))
        {
            if (Icons.Count >= MaxKept)
            {
                Icons.Clear();
            }
            Icons[itemId] = icon = Load(itemId);
        }
        return icon;
    }

    private static BitmapSource? Load(string itemId)
    {
        // The ID comes from downloaded data, so don't let it lead anywhere else.
        var name = $"{Path.GetFileName(itemId)}.webp";
        var path = Path.Combine(AppContext.BaseDirectory, "icons", "images", name);
        if (!File.Exists(path) && DownloadedFolder is not null)
        {
            path = Path.Combine(DownloadedFolder, name);
        }
        return File.Exists(path) ? Read(path) : null;
    }

    public static BitmapSource? Read(string path)
    {
        try
        {
            using var bitmap = SKBitmap.Decode(path);
            var icon = bitmap?.ToWriteableBitmap();
            icon?.Freeze();
            return icon;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) => Find(value as string);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
