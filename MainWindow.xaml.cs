using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using DropHold.Models;
using DropHold.Native;
using DropHold.Services;
using Microsoft.VisualBasic.FileIO;
using Forms = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;

namespace DropHold;

public partial class MainWindow : Window
{
    private const int HotkeyIdToggle = 9001;
    private const double ShadowPad = 10.0;
    private const double EmptyCardW = 340;
    private const double EmptyCardH = 156;
    private const double FilesCardW = 420;
    private const double FilesBaseCardH = 134;
    private const double FilesRowH = 44;
    private const double FilesMaxCardH = 276;
    private const double PillCardW = 148;
    private const double PillCardH = 36;
    private const double TopMargin = 10;
    private const double AnimationDurationMs = 170.0;

    private enum ShelfState
    {
        Hidden,
        Expanded,
        Pill
    }

    private readonly ObservableCollection<StagedFileItem> _items = [];
    private readonly GlobalDragDetector _dragDetector;
    private readonly FrostedGlassEngine _glassEngine = new();
    private readonly DispatcherTimer _inactivityTimer;
    private readonly DispatcherTimer _dropGraceTimer;
    private readonly DispatcherTimer _blurTimer;

    private readonly DropShadowEffect _cardShadow;

    private GraphicsSettings _graphics;
    private ShelfState _state = ShelfState.Hidden;
    private bool _isGlobalDragActive;
    private bool _isDraggingOver;
    private bool _isDraggingOut;
    private IntPtr _hwnd;
    private HwndSource? _hwndSource;

    private Rect _activeWorkArea;
    private double _dpiScaleX = 1.0;
    private double _dpiScaleY = 1.0;

    // Vertical slide + fade animation state
    private bool _isAnimating;
    private readonly Stopwatch _animWatch = new();
    private double _animStartY;
    private double _animCurrentY;
    private double _animTargetY;
    private double _animStartOpacity;
    private double _animTargetOpacity;
    private int _fixedPxX;
    private int _fixedPxW;
    private int _fixedPxH;
    private double _currentCornerRadius = 12;
    private Action? _onAnimationComplete;

    // Drag-out tracking
    private System.Windows.Point _dragOutStartPoint;
    private bool _dragOutArmed;
    private bool _dragOutAll;
    private StagedFileItem? _dragOutSingleItem;

    public GraphicsSettings CurrentGraphicsSettings => _graphics;

    public MainWindow(GraphicsSettings graphics)
    {
        InitializeComponent();
        _graphics = graphics;

        _cardShadow = new DropShadowEffect
        {
            BlurRadius = 16,
            ShadowDepth = 3,
            Direction = 270,
            Opacity = 0.42,
            Color = Colors.Black
        };
        _cardShadow.Freeze();

        FilesItemsControl.ItemsSource = _items;
        _items.CollectionChanged += OnItemsCollectionChanged;

        _dragDetector = new GlobalDragDetector(Dispatcher);
        _dragDetector.DragStarted += OnGlobalDragStarted;
        _dragDetector.DragEnded += OnGlobalDragEnded;

        _inactivityTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _inactivityTimer.Tick += OnInactivityTick;

        _dropGraceTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(160)
        };
        _dropGraceTimer.Tick += OnDropGraceTick;

        _blurTimer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher);
        _blurTimer.Tick += (_, _) => RefreshFrostedBackdrop();

        ApplyGraphicsSettings(_graphics);

        Left = -10000;
        Top = -10000;
        Show();
        Hide();
    }

    private static SolidColorBrush CreateFrozenBrush(MediaColor c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);

        Win32Interop.ApplyToolNoActivateStyle(this);
        Win32Interop.SetWindowDisplayAffinity(_hwnd, Win32Interop.WDA_EXCLUDEFROMCAPTURE);

        Win32Interop.RegisterHotKey(_hwnd, HotkeyIdToggle, Win32Interop.MOD_CONTROL | Win32Interop.MOD_ALT | Win32Interop.MOD_NOREPEAT, 0x44);

        _dragDetector.SetOwnWindowHandle(_hwnd);
        _dragDetector.Start();
    }

    public void ApplyGraphicsSettings(GraphicsSettings settings)
    {
        _graphics = settings;
        _graphics.Clamp();

        CardHost.Effect = _graphics.EnableShadow ? _cardShadow : null;

        if (_graphics.RefreshFps > 0)
        {
            _blurTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(16, 1000.0 / _graphics.RefreshFps));
            if (IsVisible && _state != ShelfState.Hidden)
            {
                _blurTimer.Start();
            }
        }
        else
        {
            _blurTimer.Stop();
        }

        if (IsVisible && _state != ShelfState.Hidden)
        {
            RefreshFrostedBackdrop();
        }
    }

    private void RefreshFrostedBackdrop()
    {
        if (!IsVisible || _state == ShelfState.Hidden || _fixedPxW <= 0 || _fixedPxH <= 0)
        {
            return;
        }

        int padX = (int)Math.Round(ShadowPad * _dpiScaleX);
        int padY = (int)Math.Round(ShadowPad * _dpiScaleY);
        int cardX = _fixedPxX + padX;
        int cardY = (int)Math.Round(_animCurrentY) + padY;
        int cardW = Math.Max(8, _fixedPxW - padX * 2);
        int cardH = Math.Max(8, _fixedPxH - padY * 2);

        var bmp = _glassEngine.UpdateBlur(
            cardX, cardY, cardW, cardH,
            _graphics.DownsampleFactor,
            _graphics.BlurRadius,
            _graphics.TintOpacity);

        if (bmp != null && !ReferenceEquals(BackdropBlurImage.Source, bmp))
        {
            BackdropBlurImage.Source = bmp;
        }
    }

    private void CardHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateCardClip(_currentCornerRadius);
    }

    private void UpdateCardClip(double radius)
    {
        _currentCornerRadius = radius;

        double w = CardHost.ActualWidth;
        double h = CardHost.ActualHeight;
        if (w > 0 && h > 0)
        {
            var geom = new RectangleGeometry(new Rect(0, 0, w, h), radius, radius);
            geom.Freeze();
            BackdropClipHost.Clip = geom;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_HOTKEY && wParam.ToInt32() == HotkeyIdToggle)
        {
            ToggleOrExpandFromUser();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
        {
            foreach (StagedFileItem item in e.NewItems)
                item.PropertyChanged += OnItemPropertyChanged;
        }
        if (e.OldItems != null)
        {
            foreach (StagedFileItem item in e.OldItems)
                item.PropertyChanged -= OnItemPropertyChanged;
        }

        UpdateContentBindings();
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StagedFileItem.IsSelected))
        {
            UpdateSelectionUI();
        }
    }

    private void UpdateActiveMonitorWorkArea(Win32Interop.POINT? pt = null)
    {
        var screenPt = pt.HasValue
            ? new System.Drawing.Point(pt.Value.X, pt.Value.Y)
            : Forms.Cursor.Position;

        var screen = Forms.Screen.FromPoint(screenPt);
        var wa = screen.WorkingArea;

        double fromDeviceX = 1.0;
        double fromDeviceY = 1.0;
        if (_hwndSource?.CompositionTarget != null)
        {
            var fromDev = _hwndSource.CompositionTarget.TransformFromDevice;
            fromDeviceX = fromDev.M11;
            fromDeviceY = fromDev.M22;

            var toDev = _hwndSource.CompositionTarget.TransformToDevice;
            _dpiScaleX = toDev.M11;
            _dpiScaleY = toDev.M22;
        }

        _activeWorkArea = new Rect(
            wa.Left * fromDeviceX,
            wa.Top * fromDeviceY,
            wa.Width * fromDeviceX,
            wa.Height * fromDeviceY);
    }

    private (double winW, double winH) GetExpandedWindowSize()
    {
        double cardW = _items.Count == 0 ? EmptyCardW : FilesCardW;
        double cardH = _items.Count == 0
            ? EmptyCardH
            : Math.Min(FilesMaxCardH, FilesBaseCardH + _items.Count * FilesRowH);

        return (cardW + ShadowPad * 2, cardH + ShadowPad * 2);
    }

    private void OnGlobalDragStarted(Win32Interop.POINT cursorPt)
    {
        _isGlobalDragActive = true;
        _dropGraceTimer.Stop();
        _inactivityTimer.Stop();

        UpdateActiveMonitorWorkArea(cursorPt);
        TransitionToExpanded(fromHiddenTopSlide: _state == ShelfState.Hidden);
    }

    private void OnGlobalDragEnded()
    {
        _isGlobalDragActive = false;

        if (_isDraggingOver) return;

        if (_items.Count == 0)
        {
            _dropGraceTimer.Stop();
            _dropGraceTimer.Start();
        }
        else if (_state == ShelfState.Expanded)
        {
            RestartInactivityTimerIfIdle();
        }
    }

    private void OnDropGraceTick(object? sender, EventArgs e)
    {
        _dropGraceTimer.Stop();
        if (_items.Count == 0 && !_isGlobalDragActive && !_isDraggingOver)
        {
            TransitionToHidden();
        }
    }

    private void OnInactivityTick(object? sender, EventArgs e)
    {
        _inactivityTimer.Stop();

        if (_state == ShelfState.Expanded &&
            _items.Count > 0 &&
            !_isGlobalDragActive &&
            !_isDraggingOver &&
            !_isDraggingOut)
        {
            TransitionToPill();
        }
    }

    private void RestartInactivityTimerIfIdle()
    {
        _inactivityTimer.Stop();
        if (_state == ShelfState.Expanded &&
            _items.Count > 0 &&
            !_isGlobalDragActive &&
            !_isDraggingOver &&
            !_isDraggingOut)
        {
            _inactivityTimer.Start();
        }
    }

    public void ToggleOrExpandFromUser()
    {
        UpdateActiveMonitorWorkArea();

        if (_state == ShelfState.Hidden || _state == ShelfState.Pill)
        {
            TransitionToExpanded(fromHiddenTopSlide: _state == ShelfState.Hidden);
            RestartInactivityTimerIfIdle();
        }
        else if (_items.Count > 0)
        {
            TransitionToPill();
        }
        else
        {
            TransitionToHidden();
        }
    }

    public void ClearAllFiles()
    {
        _items.Clear();
        _inactivityTimer.Stop();
        if (!_isGlobalDragActive)
        {
            TransitionToHidden();
        }
        else
        {
            TransitionToExpanded(fromHiddenTopSlide: false);
        }
    }

    public void PrepareForExit()
    {
        _inactivityTimer.Stop();
        _dropGraceTimer.Stop();
        _blurTimer.Stop();
        StopRenderAnimation();
        if (_hwnd != IntPtr.Zero)
        {
            Win32Interop.UnregisterHotKey(_hwnd, HotkeyIdToggle);
        }
        _glassEngine.Dispose();
        _dragDetector.Dispose();
    }

    private void TransitionToExpanded(bool fromHiddenTopSlide)
    {
        bool wasPill = _state == ShelfState.Pill;
        _state = ShelfState.Expanded;

        UpdateContentBindings();
        UpdateCardClip(12);
        PillView.Visibility = Visibility.Collapsed;
        EmptyView.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FilesView.Visibility = _items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var (w, h) = GetExpandedWindowSize();
        double targetLeft = _activeWorkArea.Left + (_activeWorkArea.Width - w) / 2.0;
        double targetTop = _activeWorkArea.Top + TopMargin - ShadowPad;

        if (!IsVisible || fromHiddenTopSlide)
        {
            double startTop = _activeWorkArea.Top - h - 6;
            Width = w;
            Height = h;
            Left = targetLeft;
            Top = startTop;
            Opacity = 0.0;
            Show();
            UpdateActiveMonitorWorkArea();
            Win32Interop.SetWindowDisplayAffinity(_hwnd, Win32Interop.WDA_EXCLUDEFROMCAPTURE);

            int pxX = (int)Math.Round(targetLeft * _dpiScaleX);
            int pxW = Math.Max(1, (int)Math.Round(w * _dpiScaleX));
            int pxH = Math.Max(1, (int)Math.Round(h * _dpiScaleY));
            double startPxY = startTop * _dpiScaleY;
            double endPxY = targetTop * _dpiScaleY;

            _animCurrentY = startPxY;
            StartBlurTimerIfNeeded();
            StartVerticalSlideFade(pxX, pxW, pxH, endPxY, 0.0, 1.0);
        }
        else
        {
            int pxX = (int)Math.Round(targetLeft * _dpiScaleX);
            int pxW = Math.Max(1, (int)Math.Round(w * _dpiScaleX));
            int pxH = Math.Max(1, (int)Math.Round(h * _dpiScaleY));
            double endPxY = targetTop * _dpiScaleY;
            double startPxY = wasPill ? endPxY - (14 * _dpiScaleY) : _animCurrentY;
            double startOpacity = wasPill ? 0.0 : Opacity;

            Win32Interop.SetWindowBoundsAtomic(_hwnd, pxX, (int)Math.Round(startPxY), pxW, pxH);
            _animCurrentY = startPxY;
            StartBlurTimerIfNeeded();
            StartVerticalSlideFade(pxX, pxW, pxH, endPxY, startOpacity, 1.0);
        }
    }

    private void TransitionToPill()
    {
        if (_items.Count == 0)
        {
            TransitionToHidden();
            return;
        }

        _state = ShelfState.Pill;
        _inactivityTimer.Stop();

        double curX = _fixedPxW > 0 ? _fixedPxX : Left * _dpiScaleX;
        double curW = _fixedPxW > 0 ? _fixedPxW : Width * _dpiScaleX;
        double curH = _fixedPxH > 0 ? _fixedPxH : Height * _dpiScaleY;
        double slideUpY = (_activeWorkArea.Top - ShadowPad - 14) * _dpiScaleY;

        StartVerticalSlideFade((int)Math.Round(curX), (int)Math.Round(curW), (int)Math.Round(curH), slideUpY, Opacity, 0.0, () =>
        {
            if (_state != ShelfState.Pill) return;

            UpdateContentBindings();
            UpdateCardClip(18);
            EmptyView.Visibility = Visibility.Collapsed;
            FilesView.Visibility = Visibility.Collapsed;
            PillView.Visibility = Visibility.Visible;

            double w = PillCardW + ShadowPad * 2;
            double h = PillCardH + ShadowPad * 2;
            double targetLeft = _activeWorkArea.Left + (_activeWorkArea.Width - w) / 2.0;
            double targetTop = _activeWorkArea.Top + TopMargin - 2 - ShadowPad;

            int pxX = (int)Math.Round(targetLeft * _dpiScaleX);
            int pxW = Math.Max(1, (int)Math.Round(w * _dpiScaleX));
            int pxH = Math.Max(1, (int)Math.Round(h * _dpiScaleY));
            double endPxY = targetTop * _dpiScaleY;
            double startPxY = endPxY - (12 * _dpiScaleY);

            Opacity = 0.0;
            Win32Interop.SetWindowBoundsAtomic(_hwnd, pxX, (int)Math.Round(startPxY), pxW, pxH);
            _animCurrentY = startPxY;
            StartVerticalSlideFade(pxX, pxW, pxH, endPxY, 0.0, 1.0);
        });
    }

    private void TransitionToHidden()
    {
        if (_state == ShelfState.Hidden && !IsVisible) return;

        _state = ShelfState.Hidden;
        _inactivityTimer.Stop();
        _dropGraceTimer.Stop();

        int curX = _fixedPxW > 0 ? _fixedPxX : (int)Math.Round(Left * _dpiScaleX);
        int curW = _fixedPxW > 0 ? _fixedPxW : Math.Max(1, (int)Math.Round(Width * _dpiScaleX));
        int curH = _fixedPxH > 0 ? _fixedPxH : Math.Max(1, (int)Math.Round(Height * _dpiScaleY));
        double targetY = (_activeWorkArea.Top * _dpiScaleY) - curH - (12 * _dpiScaleY);

        StartVerticalSlideFade(curX, curW, curH, targetY, Opacity, 0.0, () =>
        {
            if (_state == ShelfState.Hidden)
            {
                _blurTimer.Stop();
                BackdropBlurImage.Source = null;
                Hide();
                _glassEngine.TrimMemory();
            }
        });
    }

    private void StartBlurTimerIfNeeded()
    {
        if (_graphics.RefreshFps > 0 && !_blurTimer.IsEnabled)
        {
            _blurTimer.Start();
        }
    }

    private void StartVerticalSlideFade(
        int pxX,
        int pxW,
        int pxH,
        double targetPxY,
        double startOpacity,
        double targetOpacity,
        Action? onComplete = null)
    {
        _fixedPxX = pxX;
        _fixedPxW = Math.Max(1, pxW);
        _fixedPxH = Math.Max(1, pxH);

        _animStartY = _isAnimating ? _animCurrentY : (_animCurrentY != 0 ? _animCurrentY : Top * _dpiScaleY);
        _animCurrentY = _animStartY;
        _animTargetY = targetPxY;
        _animStartOpacity = startOpacity;
        _animTargetOpacity = targetOpacity;
        _onAnimationComplete = onComplete;
        _animWatch.Restart();

        RefreshFrostedBackdrop();

        if (!_isAnimating)
        {
            _isAnimating = true;
            CompositionTarget.Rendering += OnAnimationFrame;
        }
    }

    private void StopRenderAnimation()
    {
        if (_isAnimating)
        {
            _isAnimating = false;
            _animWatch.Stop();
            CompositionTarget.Rendering -= OnAnimationFrame;
        }
    }

    private void OnAnimationFrame(object? sender, EventArgs e)
    {
        double t = Math.Clamp(_animWatch.Elapsed.TotalMilliseconds / AnimationDurationMs, 0.0, 1.0);
        double eased = 1.0 - Math.Pow(1.0 - t, 3.0);

        double nextY = Lerp(_animStartY, _animTargetY, eased);
        double nextOpacity = Lerp(_animStartOpacity, _animTargetOpacity, eased);

        _animCurrentY = nextY;
        Opacity = nextOpacity;

        Win32Interop.SetWindowBoundsAtomic(
            _hwnd,
            _fixedPxX,
            (int)Math.Round(nextY),
            _fixedPxW,
            _fixedPxH);

        if (_graphics.RefreshFps == 0 && _state != ShelfState.Hidden)
        {
            RefreshFrostedBackdrop();
        }

        if (t >= 1.0)
        {
            _animCurrentY = _animTargetY;
            Opacity = _animTargetOpacity;
            var complete = _onAnimationComplete;
            _onAnimationComplete = null;
            StopRenderAnimation();
            complete?.Invoke();
        }
    }

    private static double Lerp(double start, double end, double t) => start + (end - start) * t;

    private void UpdateContentBindings()
    {
        int count = _items.Count;
        string noun = count == 1 ? "file" : "files";
        PillCountText.Text = $"{count} {noun}";
        UpdateSelectionUI();

        if (_state == ShelfState.Expanded)
        {
            EmptyView.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            FilesView.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;

            if (IsVisible)
            {
                var (w, h) = GetExpandedWindowSize();
                double left = _activeWorkArea.Left + (_activeWorkArea.Width - w) / 2.0;
                _fixedPxX = (int)Math.Round(left * _dpiScaleX);
                _fixedPxW = Math.Max(1, (int)Math.Round(w * _dpiScaleX));
                _fixedPxH = Math.Max(1, (int)Math.Round(h * _dpiScaleY));
                Win32Interop.SetWindowBoundsAtomic(_hwnd, _fixedPxX, (int)Math.Round(_animCurrentY), _fixedPxW, _fixedPxH);
                RefreshFrostedBackdrop();
            }
        }
    }

    private void UpdateSelectionUI()
    {
        int total = _items.Count;
        int selected = _items.Count(i => i.IsSelected);
        string noun = total == 1 ? "file" : "files";

        HeaderCountText.Text = selected == total
            ? $"{total} {noun}"
            : $"{selected} / {total} selected";

        DragAllText.Text = selected > 0 && selected < total
            ? $"Drag ({selected})"
            : "Drag all";

        DragAllChip.Opacity = selected > 0 || total > 0 ? 1.0 : 0.45;

        if (total == 0)
            SelectAllCheckBox.IsChecked = false;
        else if (selected == total)
            SelectAllCheckBox.IsChecked = true;
        else if (selected == 0)
            SelectAllCheckBox.IsChecked = false;
        else
            SelectAllCheckBox.IsChecked = null;
    }

    // --- Drag-IN handlers ---

    private void Window_PreviewDragEnter(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            e.Effects = System.Windows.DragDropEffects.None;
            e.Handled = true;
            return;
        }

        _isDraggingOver = true;
        _dropGraceTimer.Stop();
        _inactivityTimer.Stop();

        if (_state == ShelfState.Pill)
        {
            TransitionToExpanded(fromHiddenTopSlide: false);
        }

        RefreshFrostedBackdrop();
        EmptyTitleText.Text = "Release to drop";
        EmptySubtitleText.Text = "Files will stay ready to drag anywhere";
        AnimateFolderScale(1.08);

        e.Effects = System.Windows.DragDropEffects.Copy;
        e.Handled = true;
    }

    private void Window_PreviewDragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_PreviewDragLeave(object sender, System.Windows.DragEventArgs e)
    {
        _isDraggingOver = false;
        RefreshFrostedBackdrop();
        EmptyTitleText.Text = "Drop files here";
        EmptySubtitleText.Text = "Release files to hold them at the top";
        AnimateFolderScale(1.0);
    }

    private void Window_PreviewDrop(object sender, System.Windows.DragEventArgs e)
    {
        _isDraggingOver = false;
        _isGlobalDragActive = false;
        _dropGraceTimer.Stop();

        EmptyTitleText.Text = "Drop files here";
        EmptySubtitleText.Text = "Release files to hold them at the top";
        AnimateFolderScale(1.0);

        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] droppedPaths)
        {
            foreach (string path in droppedPaths)
            {
                if (string.IsNullOrWhiteSpace(path)) continue;
                if (!File.Exists(path) && !Directory.Exists(path)) continue;
                if (_items.Any(existing => string.Equals(existing.FullPath, path, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                _items.Add(new StagedFileItem(path));
            }
        }

        e.Handled = true;

        if (_items.Count > 0)
        {
            TransitionToExpanded(fromHiddenTopSlide: false);
            RestartInactivityTimerIfIdle();
        }
        else
        {
            TransitionToHidden();
        }
    }

    private void AnimateFolderScale(double targetScale)
    {
        var anim = new DoubleAnimation(targetScale, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        EmptyFolderScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        EmptyFolderScale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    // --- Hover maximize & 2s inactivity timer ---

    private void PillView_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_state == ShelfState.Pill)
        {
            TransitionToExpanded(fromHiddenTopSlide: false);
            RestartInactivityTimerIfIdle();
        }
    }

    private void Window_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_state == ShelfState.Pill)
        {
            TransitionToExpanded(fromHiddenTopSlide: false);
        }
        RestartInactivityTimerIfIdle();
    }

    private void Window_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_state == ShelfState.Expanded && _items.Count > 0 && !_isGlobalDragActive && !_isDraggingOut)
        {
            RestartInactivityTimerIfIdle();
        }
    }

    private void Window_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        RestartInactivityTimerIfIdle();
    }

    private void SelectAllCheckBox_Click(object sender, RoutedEventArgs e)
    {
        bool selectAll = SelectAllCheckBox.IsChecked == true;
        foreach (var item in _items)
        {
            item.IsSelected = selectAll;
        }
        UpdateSelectionUI();
        RestartInactivityTimerIfIdle();
    }

    private void ItemCheckBox_Click(object sender, RoutedEventArgs e)
    {
        UpdateSelectionUI();
        RestartInactivityTimerIfIdle();
    }

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        ClearAllFiles();
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: StagedFileItem item })
        {
            _items.Remove(item);
            if (_items.Count == 0)
            {
                TransitionToHidden();
            }
            else
            {
                RestartInactivityTimerIfIdle();
            }
        }
    }

    // --- Drag-OUT handlers + Icons-Only Copy/Cut Action Menu ---

    private void FileItem_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep &&
            (FindParent<System.Windows.Controls.Button>(dep) != null ||
             FindParent<ToggleButton>(dep) != null))
        {
            return;
        }

        if (sender is FrameworkElement { DataContext: StagedFileItem item })
        {
            _dragOutStartPoint = e.GetPosition(this);
            _dragOutArmed = true;
            _dragOutAll = false;
            _dragOutSingleItem = item;
        }
    }

    private void FileItem_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        TryStartDragOut(e);
    }

    private void DragAllChip_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragOutStartPoint = e.GetPosition(this);
        _dragOutArmed = true;
        _dragOutAll = true;
        _dragOutSingleItem = null;
    }

    private void DragAllChip_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        TryStartDragOut(e);
    }

    private void TryStartDragOut(System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragOutArmed || e.LeftButton != MouseButtonState.Pressed)
        {
            _dragOutArmed = false;
            return;
        }

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragOutStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragOutStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragOutArmed = false;

        List<StagedFileItem> draggedItems;
        if (_dragOutAll)
        {
            var selected = _items.Where(i => i.IsSelected).ToList();
            draggedItems = selected.Count > 0 ? selected : _items.ToList();
        }
        else if (_dragOutSingleItem != null)
        {
            var selected = _items.Where(i => i.IsSelected).ToList();
            draggedItems = _dragOutSingleItem.IsSelected && selected.Count > 1
                ? selected
                : [_dragOutSingleItem];
        }
        else
        {
            return;
        }

        string[] paths = draggedItems
            .Select(i => i.FullPath)
            .Where(p => File.Exists(p) || Directory.Exists(p))
            .ToArray();

        if (paths.Length == 0) return;

        _isDraggingOut = true;
        _inactivityTimer.Stop();

        System.Windows.DragDropEffects result = System.Windows.DragDropEffects.None;
        try
        {
            var dataObj = new System.Windows.DataObject(System.Windows.DataFormats.FileDrop, paths);
            result = DragDrop.DoDragDrop(this, dataObj, System.Windows.DragDropEffects.Copy);
        }
        finally
        {
            _isDraggingOut = false;
        }

        if (result != System.Windows.DragDropEffects.None)
        {
            foreach (var item in draggedItems)
            {
                _items.Remove(item);
            }

            if (_items.Count == 0)
            {
                TransitionToHidden();
            }
            else
            {
                RestartInactivityTimerIfIdle();
            }

            if (!Win32Interop.GetCursorPos(out var cursorPt) || !Win32Interop.IsBrowserWindowAtPoint(cursorPt))
            {
                ShowCopyOrCutMenuAtCursor(draggedItems);
            }
        }
        else
        {
            RestartInactivityTimerIfIdle();
        }
    }

    private void ShowCopyOrCutMenuAtCursor(List<StagedFileItem> draggedItems)
    {
        Win32Interop.GetCursorPos(out var cursorPt);

        var menu = new DropActionMenuWindow(cursorPt.X, cursorPt.Y, _graphics, choice =>
        {
            if (choice == DropActionMenuWindow.DropChoice.Cut)
            {
                foreach (var item in draggedItems)
                {
                    try
                    {
                        if (File.Exists(item.FullPath))
                        {
                            FileSystem.DeleteFile(item.FullPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                        }
                        else if (Directory.Exists(item.FullPath))
                        {
                            FileSystem.DeleteDirectory(item.FullPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                        }
                    }
                    catch
                    {
                        // Ignore files locked by target app
                    }
                }
            }
        });

        menu.Show();
    }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        DependencyObject? cur = child;
        while (cur != null)
        {
            if (cur is T typed) return typed;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return null;
    }
}
