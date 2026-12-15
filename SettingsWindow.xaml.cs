using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DropHold.Models;
using DropHold.Native;
using DropHold.Services;

namespace DropHold;

public partial class SettingsWindow : Window
{
    private const double ShadowPad = 10.0;

    private readonly GraphicsSettings _settings;
    private readonly Action<GraphicsSettings> _onChanged;
    private readonly FrostedGlassEngine _glassEngine = new();
    private bool _loading = true;

    public SettingsWindow(GraphicsSettings settings, Action<GraphicsSettings> onChanged)
    {
        _loading = true;
        _settings = settings;
        _onChanged = onChanged;

        InitializeComponent();

        CardHost.Effect = new DropShadowEffect
        {
            BlurRadius = 16,
            ShadowDepth = 3,
            Direction = 270,
            Opacity = 0.42,
            Color = Colors.Black
        };

        SyncControlsFromSettings();

        Loaded += (_, _) =>
        {
            UpdateClip();
            RefreshBackdrop();
        };
        LocationChanged += (_, _) => RefreshBackdrop();
        Closed += (_, _) => _glassEngine.Dispose();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32Interop.SetWindowDisplayAffinity(hwnd, Win32Interop.WDA_EXCLUDEFROMCAPTURE);
    }

    private void SyncControlsFromSettings()
    {
        _loading = true;
        BlurSlider.Value = _settings.BlurRadius;
        TintSlider.Value = Math.Round(_settings.TintOpacity * 100.0);
        DownsampleSlider.Value = _settings.DownsampleFactor;
        ShadowCheckBox.IsChecked = _settings.EnableShadow;

        foreach (ComboBoxItem item in FpsComboBox.Items)
        {
            if (item.Tag is string tag && int.TryParse(tag, out int fps) && fps == _settings.RefreshFps)
            {
                FpsComboBox.SelectedItem = item;
                break;
            }
        }
        if (FpsComboBox.SelectedItem == null) FpsComboBox.SelectedIndex = 2;

        UpdateValueLabels();
        _loading = false;
    }

    private void UpdateValueLabels()
    {
        BlurValueText.Text = $"{_settings.BlurRadius}";
        TintValueText.Text = $"{Math.Round(_settings.TintOpacity * 100.0)}%";
        DownsampleValueText.Text = $"1/{_settings.DownsampleFactor}x";
    }

    private void ApplyAndSave()
    {
        UpdateValueLabels();
        _settings.Save();
        _onChanged(_settings);
        RefreshBackdrop();
    }

    private void CardHost_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateClip();

    private void UpdateClip()
    {
        double w = CardHost.ActualWidth;
        double h = CardHost.ActualHeight;
        if (w > 0 && h > 0)
        {
            var clip = new RectangleGeometry(new Rect(0, 0, w, h), 12, 12);
            clip.Freeze();
            ClipHost.Clip = clip;
        }
    }

    private void RefreshBackdrop()
    {
        if (!IsVisible) return;
        double w = CardHost.ActualWidth;
        double h = CardHost.ActualHeight;
        if (w <= 0 || h <= 0) return;

        var source = PresentationSource.FromVisual(this);
        double toDevX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double toDevY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        int cardX = (int)Math.Round((Left + ShadowPad) * toDevX);
        int cardY = (int)Math.Round((Top + ShadowPad) * toDevY);
        int cardW = Math.Max(8, (int)Math.Round(w * toDevX));
        int cardH = Math.Max(8, (int)Math.Round(h * toDevY));

        BackdropBlurImage.Source = _glassEngine.UpdateBlur(
            cardX, cardY, cardW, cardH,
            _settings.DownsampleFactor,
            _settings.BlurRadius,
            _settings.TintOpacity);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void EcoPreset_Click(object sender, RoutedEventArgs e)
    {
        _settings.ApplyPreset(GraphicsPreset.Eco);
        SyncControlsFromSettings();
        ApplyAndSave();
    }

    private void BalancedPreset_Click(object sender, RoutedEventArgs e)
    {
        _settings.ApplyPreset(GraphicsPreset.Balanced);
        SyncControlsFromSettings();
        ApplyAndSave();
    }

    private void UltraPreset_Click(object sender, RoutedEventArgs e)
    {
        _settings.ApplyPreset(GraphicsPreset.Ultra);
        SyncControlsFromSettings();
        ApplyAndSave();
    }

    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || !IsLoaded) return;
        _settings.Preset = GraphicsPreset.Custom;
        _settings.BlurRadius = (int)BlurSlider.Value;
        _settings.TintOpacity = Math.Clamp(TintSlider.Value / 100.0, 0.0, 0.75);
        _settings.DownsampleFactor = (int)DownsampleSlider.Value;
        ApplyAndSave();
    }

    private void FpsComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        if (FpsComboBox.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out int fps))
        {
            _settings.Preset = GraphicsPreset.Custom;
            _settings.RefreshFps = fps;
            ApplyAndSave();
        }
    }

    private void ShadowCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        _settings.Preset = GraphicsPreset.Custom;
        _settings.EnableShadow = ShadowCheckBox.IsChecked == true;
        ApplyAndSave();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
