using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;

namespace AmtPtpControlPanel.WinUI3;

public sealed class SectionExpander : Expander
{
    private ToggleButton? header;
    private object? restingBackground;
    private bool hovered;
    private static readonly CornerRadius RowCornerRadius = new(7);

    private Border? contentClip;
    private Storyboard? closing;
    private static readonly TimeSpan CloseDuration=TimeSpan.FromMilliseconds(200);

    public SectionExpander()
    {
        CornerRadius = RowCornerRadius;
        Collapsed += OnCollapsed;
        Expanding += (_,_) => StopClosing();
        Unloaded += (_,_) => { StopClosing(); RestoreHeaderBackground(); };
    }

    private void StopClosing()
    {
        closing?.Stop();
        closing=null;
        contentClip?.ClearValue(HeightProperty);
    }

    private void OnCollapsed(Expander sender, ExpanderCollapsedEventArgs args)
    {
        if(contentClip is null || contentClip.ActualHeight<=0 || !new UISettings().AnimationsEnabled)return;
        var motion=new DoubleAnimation {
            From=contentClip.ActualHeight, To=0, Duration=CloseDuration,
            EnableDependentAnimation=true,
            EasingFunction=new QuadraticEase { EasingMode=EasingMode.EaseOut }
        };
        var storyboard=new Storyboard();
        Storyboard.SetTarget(motion,contentClip);
        Storyboard.SetTargetProperty(motion,"Height");
        storyboard.Children.Add(motion);
        // Hold zero until the next expansion so the last frame cannot jump back to Auto.
        closing=storyboard;
        storyboard.Begin();
    }

    protected override void OnApplyTemplate()
    {
        if (header != null)
        {
            RestoreHeaderBackground();
            header.PointerEntered -= OnHeaderEntered;
            header.PointerExited -= OnHeaderExited;
        }

        StopClosing();
        base.OnApplyTemplate();
        contentClip=GetTemplateChild("ExpanderContentClip") as Border;
        header = GetTemplateChild("ExpanderHeader") as ToggleButton;
        if (header == null) return;
        header.CornerRadius = RowCornerRadius;
        header.MinHeight = 56;
        header.Padding = new Thickness(16, 8, 16, 8);
        header.PointerEntered += OnHeaderEntered;
        header.PointerExited += OnHeaderExited;
    }

    private void OnHeaderEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args)
    {
        if (header == null || hovered) return;
        hovered = true;
        AnimateHover(header, true);
        restingBackground = header.ReadLocalValue(Control.BackgroundProperty);
        // Blend the hover tint over the existing fill so its opacity is preserved.
        var resting = header.Background as SolidColorBrush;
        var color = resting?.Color ?? Microsoft.UI.Colors.Transparent;
        double alpha = color.A / 255.0 * (resting?.Opacity ?? 1);
        const double tint = 0.035;
        double combined = tint + alpha * (1 - tint);
        byte Blend(byte channel) => (byte)Math.Round((255 * tint + channel * alpha * (1 - tint)) / combined);
        header.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(
            (byte)Math.Round(combined * 255), Blend(color.R), Blend(color.G), Blend(color.B)));
    }

    private void OnHeaderExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args)
    {
        RestoreHeaderBackground();
    }

    private void RestoreHeaderBackground()
    {
        if (header == null || !hovered) return;
        if (restingBackground == DependencyProperty.UnsetValue)
            header.ClearValue(Control.BackgroundProperty);
        else
            header.SetValue(Control.BackgroundProperty, restingBackground);
        restingBackground = null;
        hovered = false;
        AnimateHover(header, false);
    }

    private static void AnimateHover(ToggleButton row, bool enlarge)
    {
        if (!new UISettings().AnimationsEnabled) return;

        var visual = ElementCompositionPreview.GetElementVisual(row);
        visual.CenterPoint = new Vector3(visual.Size / 2, 0);
        var animation = visual.Compositor.CreateVector3KeyFrameAnimation();
        var easing = visual.Compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0), new Vector2(0, 1));
        // Add one DIP at each side and 1.25 DIPs at the top and bottom.
        var scale = enlarge ? new Vector3(
            1 + 2f / Math.Max(1, visual.Size.X),
            1 + 2.5f / Math.Max(1, visual.Size.Y), 1f) : Vector3.One;
        animation.InsertKeyFrame(1f, scale, easing);
        animation.Duration = TimeSpan.FromMilliseconds(130);
        visual.StartAnimation("Scale", animation);
    }
}
