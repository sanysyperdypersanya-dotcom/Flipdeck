using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FlipDock.App.Views;

/// <summary>
/// Horizontal StackPanel that animates its children into place whenever their arranged
/// positions change (used to animate icon reordering and running-icon insertion).
/// </summary>
public sealed class AnimatedStackPanel : Panel
{
    public static readonly DependencyProperty AnimateProperty = DependencyProperty.Register(
        nameof(Animate),
        typeof(bool),
        typeof(AnimatedStackPanel),
        new PropertyMetadata(true));

    public static readonly DependencyProperty DurationProperty = DependencyProperty.Register(
        nameof(Duration),
        typeof(int),
        typeof(AnimatedStackPanel),
        new PropertyMetadata(220));

    private readonly Dictionary<UIElement, Point> _positions = new();

    public bool Animate
    {
        get => (bool)GetValue(AnimateProperty);
        set => SetValue(AnimateProperty, value);
    }

    public int Duration
    {
        get => (int)GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = 0.0;
        var height = 0.0;
        foreach (UIElement child in Children)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            width += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var newPositions = new Dictionary<UIElement, Point>();
        var x = 0.0;
        foreach (UIElement child in Children)
        {
            var y = (finalSize.Height - child.DesiredSize.Height) / 2;
            child.Arrange(new Rect(new Point(x, y), child.DesiredSize));
            newPositions[child] = new Point(x, y);
            x += child.DesiredSize.Width;
        }

        if (Animate)
        {
            AnimateTransitions(newPositions);
        }
        else
        {
            ResetTransforms();
        }

        _positions.Clear();
        foreach (var pair in newPositions)
        {
            _positions[pair.Key] = pair.Value;
        }

        return new Size(x, finalSize.Height);
    }

    private void AnimateTransitions(IReadOnlyDictionary<UIElement, Point> newPositions)
    {
        foreach (var pair in newPositions)
        {
            if (!_positions.TryGetValue(pair.Key, out var old))
            {
                continue;
            }

            var dx = old.X - pair.Value.X;
            var dy = old.Y - pair.Value.Y;
            if (Math.Abs(dx) < 0.5 && Math.Abs(dy) < 0.5)
            {
                continue;
            }

            var transform = pair.Key.RenderTransform as TranslateTransform;
            if (transform is null)
            {
                transform = new TranslateTransform();
                pair.Key.RenderTransform = transform;
            }

            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.BeginAnimation(TranslateTransform.YProperty, null);
            transform.X = dx;
            transform.Y = dy;

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(Duration)) { EasingFunction = ease });
            transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(Duration)) { EasingFunction = ease });
        }
    }

    private void ResetTransforms()
    {
        foreach (UIElement child in Children)
        {
            child.RenderTransform = null;
        }
    }
}
