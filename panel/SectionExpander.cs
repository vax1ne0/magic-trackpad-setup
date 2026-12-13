using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;

namespace AmtPtpControlPanel.WinUI3;

public sealed class SectionExpander : Expander
{
    private ToggleButton? header;
    private Border? hoverBackground;
    private bool hovered;
    private Border? collapseClip;
    private Storyboard? collapseAnimation;
    private static readonly TimeSpan CollapseDuration = TimeSpan.FromMilliseconds(180);
    private static readonly CornerRadius RowCornerRadius = new(7);

    public SectionExpander()
    {
        CornerRadius = RowCornerRadius;
        Expanding += (_, _) => StopCollapse();
        Collapsed += AnimateCollapse;
        Unloaded += (_, _) => { StopCollapse(); SetHover(false); };
    }

    protected override void OnApplyTemplate()
    {
        if (header != null)
        {
            SetHover(false);
            header.PointerEntered -= OnHeaderEntered;
            header.PointerExited -= OnHeaderExited;
        }

        if (hoverBackground?.Parent is Grid previousGrid)
            previousGrid.Children.Remove(hoverBackground);
        hoverBackground = null;

        StopCollapse();
        collapseClip = null;
        base.OnApplyTemplate();
        header = GetTemplateChild("ExpanderHeader") as ToggleButton;
        if (header == null) return;
        header.CornerRadius = RowCornerRadius;
        header.MinHeight = 56;
        header.Padding = new Thickness(16, 8, 16, 8);
        if (VisualTreeHelper.GetParent(header) is Grid headerGrid)
        {
            ConfigureCollapse(headerGrid);
            hoverBackground = new Border
            {
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(13, 255, 255, 255)),
                CornerRadius = RowCornerRadius,
                IsHitTestVisible = false
            };
            Grid.SetRow(hoverBackground, Grid.GetRow(header));
            headerGrid.Children.Insert(headerGrid.Children.IndexOf(header), hoverBackground);
            ElementCompositionPreview.GetElementVisual(hoverBackground).Opacity = 0;
        }
        header.PointerEntered += OnHeaderEntered;
        header.PointerExited += OnHeaderExited;
    }

    private void ConfigureCollapse(Grid templateRoot)
    {
        if (ExpandDirection != ExpandDirection.Down || GetTemplateChild("ExpanderContentClip") is not Border clip) return;

        var state = VisualStateManager.GetVisualStateGroups(templateRoot)
            .SelectMany(group => group.States)
            .FirstOrDefault(candidate => candidate.Name == "CollapseDown");
        if (state?.Storyboard is not { } storyboard) return;

        // Keep WinUI's final visibility change. Replace its content slide with
        // a height animation so the neighboring rows move during the collapse.
        var slide = storyboard.Children.OfType<DoubleAnimationUsingKeyFrames>()
            .FirstOrDefault(animation => Storyboard.GetTargetName(animation) == "ExpanderContent");
        if (slide == null) return;
        storyboard.Children.Remove(slide);
        collapseClip = clip;
    }

    private void AnimateCollapse(Expander sender, ExpanderCollapsedEventArgs args)
    {
        if (collapseClip is not { ActualHeight: > 0 } clip || !new UISettings().AnimationsEnabled) return;

        var motion = new DoubleAnimation
        {
            From = clip.ActualHeight,
            To = 0,
            Duration = CollapseDuration,
            EnableDependentAnimation = true,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(motion, clip);
        Storyboard.SetTargetProperty(motion, "Height");
        collapseAnimation = new Storyboard();
        collapseAnimation.Children.Add(motion);
        collapseAnimation.Begin();
    }

    private void StopCollapse()
    {
        collapseAnimation?.Stop();
        collapseAnimation = null;
    }

    private void OnHeaderEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args) => SetHover(true);

    private void OnHeaderExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args) => SetHover(false);

    private void SetHover(bool value)
    {
        if (hovered == value || hoverBackground == null) return;
        hovered = value;

        var visual = ElementCompositionPreview.GetElementVisual(hoverBackground);
        float opacity = value ? 1f : 0f;
        var scale = Vector3.One;

        float width = (float)hoverBackground.ActualWidth;
        float height = (float)hoverBackground.ActualHeight;
        bool animate = new UISettings().AnimationsEnabled && width > 0 && height > 0;
        if (!animate)
        {
            visual.StopAnimation("Scale");
            visual.StopAnimation("Opacity");
            visual.Opacity = opacity;
            visual.Scale = scale;
            return;
        }

        visual.CenterPoint = new Vector3(width / 2, height / 2, 0);
        if (value)
        {
            scale.X += Math.Min(2f / width, 0.01f);
            scale.Y += Math.Min(2.5f / height, 0.05f);
        }

        using var easing = visual.Compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0), new Vector2(0, 1));
        using var growth = visual.Compositor.CreateVector3KeyFrameAnimation();
        growth.InsertKeyFrame(1f, scale, easing);
        growth.Duration = TimeSpan.FromMilliseconds(130);
        visual.StartAnimation("Scale", growth);

        using var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1f, opacity, easing);
        fade.Duration = growth.Duration;
        visual.StartAnimation("Opacity", fade);
    }
}
