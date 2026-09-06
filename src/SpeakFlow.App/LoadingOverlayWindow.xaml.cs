using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace SpeakFlow;

internal partial class LoadingOverlayWindow : Window
{
    private const int ExtendedStyleIndex = -20;
    private const nint NoActivate = 0x08000000;
    private const nint ToolWindow = 0x00000080;
    private const nint Transparent = 0x00000020;
    private readonly DispatcherTimer _hideTimer = new();

    internal LoadingOverlayWindow()
    {
        InitializeComponent();
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            HideQuietly();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        nint handle = new WindowInteropHelper(this).Handle;
        nint style = GetWindowLongPtr(handle, ExtendedStyleIndex);
        SetWindowLongPtr(handle, ExtendedStyleIndex, style | NoActivate | ToolWindow | Transparent);
    }

    internal void ShowProgress(string message)
    {
        _hideTimer.Stop();
        MessageText.Text = message;
        ActivityBar.Visibility = Visibility.Visible;
        ShowQuietly();
    }

    internal void ShowMessage(string message, TimeSpan duration)
    {
        MessageText.Text = message;
        ActivityBar.Visibility = Visibility.Collapsed;
        ShowQuietly();
        _hideTimer.Stop();
        _hideTimer.Interval = duration;
        _hideTimer.Start();
    }

    internal void HideQuietly()
    {
        _hideTimer.Stop();
        if (IsVisible) Hide();
    }

    private void ShowQuietly()
    {
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }
        PositionNearScreenBottom();
        Opacity = 0.98;
    }

    private void PositionNearScreenBottom()
    {
        var area = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double left = area.Left / dpi.DpiScaleX;
        double top = area.Top / dpi.DpiScaleY;
        double width = area.Width / dpi.DpiScaleX;
        double height = area.Height / dpi.DpiScaleY;
        Left = left + Math.Max(0, (width - Width) / 2);
        Top = top + Math.Max(0, height - Height - 56);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint newStyle);
}
