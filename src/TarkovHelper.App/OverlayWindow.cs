using System.Windows;
using System.Windows.Media;

namespace TarkovHelper.App;

// Something shown over the game: a plain window that stays on top, ignores
// clicks and never takes the keyboard. It isn't part of the game in any way.
public abstract class OverlayWindow : Window
{
    protected OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        Focusable = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SetResourceReference(FontFamilyProperty, "BodyFont");
        SetResourceReference(ForegroundProperty, "TextBrush");
        FontSize = 13;
        SourceInitialized += (_, _) => WindowTools.MakeClickThrough(this);
    }

    // area is the game's window in pixels, or null for the main screen.
    protected void ShowOver(Int32Rect? area, Func<Int32Rect, System.Windows.Size, System.Windows.Point> place)
    {
        if (!IsVisible)
        {
            Show();
        }
        UpdateLayout();

        var screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        var over = area ?? new Int32Rect(screen.X, screen.Y, screen.Width, screen.Height);
        var dpi = VisualTreeHelper.GetDpi(this);
        var spot = place(over, new System.Windows.Size(ActualWidth * dpi.DpiScaleX, ActualHeight * dpi.DpiScaleY));
        WindowTools.MoveTo(this, (int)spot.X, (int)spot.Y);
    }
}
