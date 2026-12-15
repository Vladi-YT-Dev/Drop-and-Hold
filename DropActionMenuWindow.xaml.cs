using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using DropHold.Models;
using DropHold.Native;
using DropHold.Services;
using Forms = System.Windows.Forms;

namespace DropHold;

public partial class DropActionMenuWindow : Window
{
    public enum DropChoice
    {
        None,
        Copy,
        Cut
    }

    private const double ShadowPad = 6.0;

    private readonly DispatcherTimer _autoCloseTimer;
    private readonly Action<DropChoice> _onCompleted;
    private readonly GraphicsSettings _graphics;
    private readonly FrostedGlassEngine _glassEngine = new();
    private bool _completed;

    public DropActionMenuWindow(int cursorX, int cursorY, GraphicsSettings graphics, Action<DropChoice> onCompleted)
    {
        InitializeComponent();
        _graphics = graphics;
        _onCompleted = onCompleted;

        if (_graphics.EnableShadow)
        {
            MenuCard.Effect = new DropShadowEffect
            {
                BlurRadius = 12,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 0.42,
                Color = Colors.Black
            };
        }

        _autoCloseTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(8)
        };
        _autoCloseTimer.Tick += (_, _) => Finish(DropChoice.Copy);

        Left = cursorX - 52;
        Top = cursorY + 8;

        Loaded += (_, _) =>
        {
            PositionNearCursor(cursorX, cursorY);
            UpdateClipAndBlur();
            Activate();
            _autoCloseTimer.Start();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        long ex = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE).ToInt64();
        ex |= Win32Interop.WS_EX_TOOLWINDOW;
        Win32Interop.SetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE, new IntPtr(ex));
        Win32Interop.SetWindowDisplayAffinity(hwnd, Win32Interop.WDA_EXCLUDEFROMCAPTURE);
    }

    private void PositionNearCursor(int cursorX, int cursorY)
    {
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

        var screen = Forms.Screen.FromPoint(new System.Drawing.Point(cursorX, cursorY));
        var wa = screen.WorkingArea;
        double waLeft = wa.Left * scaleX;
        double waTop = wa.Top * scaleY;
        double waRight = wa.Right * scaleX;
        double waBottom = wa.Bottom * scaleY;

        double targetLeft = cursorX * scaleX - Width / 2.0;
        double targetTop = cursorY * scaleY + 10.0;

        targetLeft = Math.Max(waLeft + 4, Math.Min(targetLeft, waRight - Width - 4));
        if (targetTop + Height > waBottom - 4)
        {
            targetTop = cursorY * scaleY - Height - 6.0;
        }

        Left = targetLeft;
        Top = targetTop;
    }

    private void UpdateClipAndBlur()
    {
        double w = MenuCard.ActualWidth;
        double h = MenuCard.ActualHeight;
        if (w > 0 && h > 0)
        {
            var clip = new RectangleGeometry(new Rect(0, 0, w, h), 10, 10);
            clip.Freeze();
            ClipHost.Clip = clip;
        }

        var source = PresentationSource.FromVisual(this);
        double toDevX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double toDevY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        int cardX = (int)Math.Round((Left + ShadowPad) * toDevX);
        int cardY = (int)Math.Round((Top + ShadowPad) * toDevY);
        int cardW = Math.Max(8, (int)Math.Round(w * toDevX));
        int cardH = Math.Max(8, (int)Math.Round(h * toDevY));

        BackdropBlurImage.Source = _glassEngine.UpdateBlur(
            cardX, cardY, cardW, cardH,
            _graphics.DownsampleFactor,
            _graphics.BlurRadius,
            _graphics.TintOpacity);
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e) => Finish(DropChoice.Copy);

    private void CutButton_Click(object sender, RoutedEventArgs e) => Finish(DropChoice.Cut);

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Finish(DropChoice.Copy);
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        Finish(DropChoice.Copy);
    }

    private void Finish(DropChoice choice)
    {
        if (_completed) return;
        _completed = true;
        _autoCloseTimer.Stop();
        _glassEngine.Dispose();
        Close();
        _onCompleted(choice);
    }
}
