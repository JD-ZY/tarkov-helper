using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using TarkovHelper.Core;

namespace TarkovHelper.App;

// A window with this app's own title bar, which remembers where it was.
public class AppWindow : Window
{
    public static readonly DependencyProperty TitleBarContentProperty =
        DependencyProperty.Register(nameof(TitleBarContent), typeof(object), typeof(AppWindow));

    public static readonly DependencyProperty ContentTransformProperty =
        DependencyProperty.Register(nameof(ContentTransform), typeof(Transform), typeof(AppWindow));

    static AppWindow()
    {
        Register(SystemCommands.MinimizeWindowCommand, SystemCommands.MinimizeWindow);
        Register(SystemCommands.MaximizeWindowCommand, SystemCommands.MaximizeWindow);
        Register(SystemCommands.RestoreWindowCommand, SystemCommands.RestoreWindow);
        Register(SystemCommands.CloseWindowCommand, SystemCommands.CloseWindow);

        static void Register(ICommand command, Action<Window> run) =>
            CommandManager.RegisterClassCommandBinding(typeof(AppWindow), new CommandBinding(command, (sender, _) => run((Window)sender)));
    }

    public AppWindow() => SetResourceReference(StyleProperty, "AppWindowStyle");

    // Anything extra to show between the title and the buttons.
    public object? TitleBarContent
    {
        get => GetValue(TitleBarContentProperty);
        set => SetValue(TitleBarContentProperty, value);
    }

    public Transform? ContentTransform
    {
        get => (Transform?)GetValue(ContentTransformProperty);
        set => SetValue(ContentTransformProperty, value);
    }

    private double _wantedScale = 1;

    // The size things really are at the moment.
    public double Scale { get; private set; } = 1;
    public event EventHandler? ScaleChanged;

    // Makes everything below the title bar bigger or smaller.
    public void SetScale(double scale)
    {
        _wantedScale = scale;
        UpdateScale();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        UpdateScale();
    }

    // Never so big that there's less room than in the smallest window, which
    // would cut pages off.
    private void UpdateScale()
    {
        var most = ActualWidth > 0 ? Math.Max(1, Math.Min(ActualWidth / MinWidth, ActualHeight / MinHeight)) : _wantedScale;
        var scale = Math.Min(_wantedScale, most);
        if (scale == Scale)
        {
            return;
        }

        Scale = scale;
        ContentTransform = scale == 1 ? null : new ScaleTransform(scale, scale);

        // The sharpest way to draw letters is only right at their normal size.
        TextOptions.SetTextFormattingMode(this, scale == 1 ? TextFormattingMode.Display : TextFormattingMode.Ideal);
        ScaleChanged?.Invoke(this, EventArgs.Empty);
    }

    // Ignores a place that's no longer on any screen, e.g. a monitor that
    // has been unplugged.
    public void GoTo(WindowPlace? place)
    {
        if (place is null || place.Width < MinWidth || place.Height < MinHeight)
        {
            return;
        }

        var screens = new Rect(
            SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var titleBar = new Rect(place.Left + 60, place.Top, Math.Max(1, place.Width - 120), 40);
        if (!screens.IntersectsWith(titleBar))
        {
            return;
        }

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = place.Left;
        Top = place.Top;
        Width = place.Width;
        Height = place.Height;
        WindowState = place.IsMaximized ? WindowState.Maximized : WindowState.Normal;
    }

    public WindowPlace CurrentPlace
    {
        get
        {
            // While maximised or minimised, this is where it goes back to.
            var bounds = RestoreBounds.IsEmpty ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
            return new WindowPlace
            {
                Left = bounds.Left,
                Top = bounds.Top,
                Width = bounds.Width,
                Height = bounds.Height,
                IsMaximized = WindowState == WindowState.Maximized,
            };
        }
    }
}
