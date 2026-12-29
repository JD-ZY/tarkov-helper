using System.Windows;
using TarkovHelper.Core;

namespace TarkovHelper.App;

// WebPicture.Link on an Image shows a picture from tarkov.dev, once it has
// been downloaded. The image stays hidden until then.
public static class WebPicture
{
    public static readonly DependencyProperty LinkProperty = DependencyProperty.RegisterAttached(
        "Link", typeof(string), typeof(WebPicture), new PropertyMetadata(null, OnLinkChanged));

    // Set once, when the app starts.
    public static PictureRepository? Pictures { get; set; }

    public static string? GetLink(System.Windows.Controls.Image image) => (string?)image.GetValue(LinkProperty);

    public static void SetLink(System.Windows.Controls.Image image, string? link) => image.SetValue(LinkProperty, link);

    private static async void OnLinkChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var image = (System.Windows.Controls.Image)target;
        image.Source = null;
        image.Visibility = Visibility.Collapsed;
        var link = e.NewValue as string;
        if (Pictures is null || await Pictures.LoadAsync(link) is not { } path)
        {
            return;
        }

        var picture = await Task.Run(() => ItemIcons.Read(path));

        // It may be for something else by now.
        if (picture is not null && GetLink(image) == link)
        {
            image.Source = picture;
            image.Visibility = Visibility.Visible;
        }
    }
}
