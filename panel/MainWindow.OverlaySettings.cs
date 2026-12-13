using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace AmtPtpControlPanel.WinUI3;

public sealed partial class MainWindow
{
    sealed record OverlaySlider(Button Undo, string Preference, KeyboardOverlay.Preview Preview)
    {
        public Stack<double> History { get; } = new();
    }

    readonly Dictionary<Slider, OverlaySlider> overlaySliders = new();
    KeyboardOverlay? overlay;
    Slider? previewSlider;
    uint previewPointer;
    double previewStartValue;
    bool undoingSlider;

    void InitializeOverlaySettings()
    {
        OverlayButton.IsChecked = AppPreferences.Enabled("FloatingKeyboard", true);
        FadeIdle.IsOn = AppPreferences.Enabled("OverlayIdleFade", true);

        RegisterOverlaySlider(OverlayTransparency, TransparencyUndo, "OverlayTransparency",
            KeyboardOverlay.DefaultTransparency, KeyboardOverlay.Preview.Active);
        RegisterOverlaySlider(IdleAmount, IdleAmountUndo, "OverlayIdleAmount",
            KeyboardOverlay.DefaultIdleDimming, KeyboardOverlay.Preview.IdleDimming);
        RegisterOverlaySlider(IdleDuration, IdleDurationUndo, "OverlayIdleDuration",
            KeyboardOverlay.DefaultFadeDurationMs, KeyboardOverlay.Preview.FadeDuration);
        RegisterOverlaySlider(OverlayScale, ScaleUndo, "OverlayScale",
            KeyboardOverlay.DefaultScale, KeyboardOverlay.Preview.Active);
        UpdateAppearanceLabels();
    }

    void RegisterOverlaySlider(Slider slider, Button undo, string preference, int defaultValue, KeyboardOverlay.Preview preview)
    {
        var setting = new OverlaySlider(undo, preference, preview);
        overlaySliders.Add(slider, setting);
        slider.Value = Math.Clamp(AppPreferences.ReadInt(preference, defaultValue), slider.Minimum, slider.Maximum);
        slider.ValueChanged += OverlaySliderChanged;
        undo.Click += (_, _) => UndoSliderChange(slider, setting);
        slider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(BeginOverlayPreview), true);
        var endPreview = new PointerEventHandler(EndOverlayPreview);
        slider.AddHandler(UIElement.PointerReleasedEvent, endPreview, true);
        slider.AddHandler(UIElement.PointerCaptureLostEvent, endPreview, true);
        slider.AddHandler(UIElement.PointerCanceledEvent, endPreview, true);
    }

    void OverlaySliderChanged(object sender, RangeBaseValueChangedEventArgs args)
    {
        if (syncingInput || sender is not Slider slider || args.OldValue == args.NewValue) return;
        var setting = overlaySliders[slider];
        if (slider != previewSlider)
        {
            SaveSliderValue(slider, setting);
            if (!undoingSlider) RememberSliderValue(setting, args.OldValue);
        }

        UpdateAppearanceLabels();
        if (setting.Preview == KeyboardOverlay.Preview.Active)
            overlay?.SetAppearance((int)OverlayScale.Value, (int)OverlayTransparency.Value);
        else
            ApplyIdleAppearance();
    }

    static void SaveSliderValue(Slider slider, OverlaySlider setting) =>
        AppPreferences.Set(setting.Preference, (int)slider.Value);

    static void RememberSliderValue(OverlaySlider setting, double previousValue)
    {
        setting.History.Push(previousValue);
        setting.Undo.Visibility = Visibility.Visible;
    }

    void UndoSliderChange(Slider slider, OverlaySlider setting)
    {
        if (!setting.History.TryPeek(out double previousValue)) return;
        undoingSlider = true;
        try { slider.Value = previousValue; }
        finally { undoingSlider = false; }
        setting.History.Pop();
        if (setting.History.Count != 0) return;

        if (slider.IsEnabled) slider.Focus(FocusState.Programmatic);
        else FadeIdle.Focus(FocusState.Programmatic);
        setting.Undo.Visibility = Visibility.Collapsed;
    }

    void LocalizeSliderUndo()
    {
        foreach (var (slider, setting) in overlaySliders)
        {
            string label = string.Format(T("Input.UndoSlider", "Undo change to {0}"), slider.Header);
            AutomationProperties.SetName(setting.Undo, label);
            ToolTipService.SetToolTip(setting.Undo, label);
        }
    }

    void BeginOverlayPreview(object sender, PointerRoutedEventArgs args)
    {
        if (!KeyboardSelected || previewSlider != null || sender is not Slider slider ||
            !args.GetCurrentPoint(slider).Properties.IsLeftButtonPressed) return;

        previewSlider = slider;
        previewStartValue = slider.Value;
        previewPointer = args.Pointer.PointerId;
        UpdateOverlayVisibility();
    }

    void EndOverlayPreview(object sender, PointerRoutedEventArgs args)
    {
        if (ReferenceEquals(sender, previewSlider) && args.Pointer.PointerId == previewPointer)
            CompleteOverlayPreview();
    }

    bool CompleteOverlayPreview()
    {
        if (previewSlider is not { } slider) return false;
        previewSlider = null;
        if (slider.Value != previewStartValue)
        {
            var setting = overlaySliders[slider];
            SaveSliderValue(slider, setting);
            RememberSliderValue(setting, previewStartValue);
        }
        UpdateOverlayVisibility();
        return true;
    }

    void UpdateAppearanceLabels()
    {
        TransparencyValue.Text = $"{OverlayTransparency.Value:0}%";
        IdleAmountValue.Text = $"{IdleAmount.Value:0}%";
        IdleDurationValue.Text = $"{IdleDuration.Value / 1000:0.##} {T("Input.Seconds", "s")}";
        ScaleValue.Text = $"{OverlayScale.Value:0}%";
    }

    void ApplyIdleAppearance() =>
        overlay?.SetIdleFade(FadeIdle.IsOn, (int)IdleAmount.Value, (int)IdleDuration.Value);

    void FadeIdleChanged(object sender, RoutedEventArgs e)
    {
        if (syncingInput) return;
        AppPreferences.Set("OverlayIdleFade", FadeIdle.IsOn);
        ApplyIdleAppearance();
    }

    void CreateOverlay()
    {
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        var color = ((SolidColorBrush)Application.Current.Resources["AccentFillColorDefaultBrush"]).Color;
        overlay = new KeyboardOverlay(surface.Keys, display.WorkArea, RootGrid.XamlRoot.RasterizationScale, dark,
            (uint)(color.R | color.G << 8 | color.B << 16),(int)OverlayScale.Value,(int)OverlayTransparency.Value);
        overlay.SetGestureDimmed(surface.PointingOrScrolling);
        overlay.Highlight(surface.Hover,surface.ModifierContact);
        overlay.SetTouching(surface.HasContacts);
        ApplyIdleAppearance();
    }

    void ToggleOverlay(object sender, RoutedEventArgs e)
    {
        AppPreferences.Set("FloatingKeyboard",OverlayButton.IsChecked==true);
        if (OverlayButton.IsChecked != true)
        {
            overlay?.Dispose();
            overlay=null;
            surface.Positioning=false;
        }
        ApplyInputMode();
        UpdateReceiver();
    }

    void UpdateOverlayVisibility()
    {
        bool enabled=OverlayButton.IsChecked==true;
        bool canPosition = (!surface.Keyboard || surface.Positioning) && KeyboardSelected && enabled;
        PositionButton.Visibility = canPosition ? Visibility.Visible : Visibility.Collapsed;
        PositionButton.IsChecked=surface.Positioning;
        var preview = KeyboardSelected && previewSlider is { } slider
            ? overlaySliders[slider].Preview : KeyboardOverlay.Preview.None;
        bool previewing = preview != KeyboardOverlay.Preview.None;
        bool normallyVisible = enabled && ((surface.Keyboard && deviceReady) || surface.Positioning);
        if (overlay == null && (previewing || normallyVisible)) CreateOverlay();
        if (overlay == null) return;

        overlay.SetPositioning(surface.Positioning && !previewing);
        overlay.SetPreview(preview);
        overlay.SetVisible(previewing || normallyVisible);
    }

    void PositionOverlay(object sender,RoutedEventArgs e)
    {
        surface.Positioning=PositionButton.IsChecked==true;
        ApplyInputMode();
    }
}
