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
    private Border? hoverBackground;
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
        Unloaded += (_,_) => { StopClosing(); SetHover(false); };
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
            SetHover(false);
            header.PointerEntered -= OnHeaderEntered;
            header.PointerExited -= OnHeaderExited;
        }

        if (hoverBackground?.Parent is Grid previousGrid)
            previousGrid.Children.Remove(hoverBackground);
        hoverBackground = null;

        StopClosing();
        base.OnApplyTemplate();
        contentClip=GetTemplateChild("ExpanderContentClip") as Border;
        header = GetTemplateChild("ExpanderHeader") as ToggleButton;
        if (header == null) return;
        header.CornerRadius = RowCornerRadius;
        header.MinHeight = 56;
        header.Padding = new Thickness(16, 8, 16, 8);
        if (VisualTreeHelper.GetParent(header) is Grid headerGrid)
        {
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
