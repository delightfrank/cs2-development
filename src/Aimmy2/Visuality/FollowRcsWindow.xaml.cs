using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Aimmy2.Class;
using Aimmy2.RCS;
using Aimmy2.Theme;
using Class;
using Color = System.Windows.Media.Color;

namespace Visuality;

public partial class FollowRcsWindow : Window
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    private Rect _windowBounds;
    private bool _tracking;

    public FollowRcsWindow()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => UpdateTracking();
        DisplayManager.DisplayChanged += OnDisplayChanged;
        ThemeManager.ExcludeWindowFromBackground(this);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ClickThroughOverlay.MakeClickThrough(new WindowInteropHelper(this).Handle);
        ForceReposition();
    }

    private void OnDisplayChanged(object? sender, DisplayChangedEventArgs e)
    {
        Application.Current.Dispatcher.Invoke(ForceReposition);
    }

    public void ForceReposition()
    {
        if (DisplayManager.CurrentDisplay is not { } display) return;
        var bounds = display.Bounds;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && _windowBounds != bounds &&
            SetWindowPos(hwnd, IntPtr.Zero, (int)bounds.X, (int)bounds.Y,
                (int)bounds.Width, (int)bounds.Height, SWP_NOZORDER | SWP_NOACTIVATE))
        {
            _windowBounds = bounds;
        }

        UpdateTracking();
    }

    public void UpdateStyle(double dotSize, Color color)
    {
        double clamped = Math.Clamp(dotSize, 2.0, 16.0);
        FollowDot.Width = clamped + 2.0;
        FollowDot.Height = clamped + 2.0;
        FollowDot.Fill = new SolidColorBrush(color);
    }

    private void UpdateTracking()
    {
        bool shouldTrack = IsVisible && AimSettings.FollowRcs;
        if (_tracking == shouldTrack) return;
        _tracking = shouldTrack;

        if (shouldTrack)
            CompositionTarget.Rendering += OnRenderFrame;
        else
        {
            CompositionTarget.Rendering -= OnRenderFrame;
            FollowDot.Opacity = 0;
            DotOffset.X = 0;
            DotOffset.Y = 0;
        }
    }

    private void OnRenderFrame(object? sender, EventArgs e)
    {
        double screenHeight = _windowBounds.Height > 0 ? _windowBounds.Height : DisplayManager.ScreenHeight;
        var offset = RcsCoordinator.Instance.GetFollowDotOffset(screenHeight);

        if (Math.Abs(offset.X) < 0.1f && Math.Abs(offset.Y) < 0.1f)
        {
            FollowDot.Opacity = 0;
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        DotOffset.X = offset.X / dpi.DpiScaleX;
        DotOffset.Y = offset.Y / dpi.DpiScaleY;
        FollowDot.Opacity = 1;
    }

    protected override void OnClosed(EventArgs e)
    {
        CompositionTarget.Rendering -= OnRenderFrame;
        DisplayManager.DisplayChanged -= OnDisplayChanged;
        base.OnClosed(e);
    }
}
