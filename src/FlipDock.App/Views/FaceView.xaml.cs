using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FlipDock.App.ViewModels;
using FlipDock.Core.Settings;

namespace FlipDock.App.Views;

public partial class FaceView : UserControl
{
    private const string PinnedDragFormat = "FlipDock.PinnedAppId";
    private BarItemViewModel? _dragItem;
    private BarItemViewModel? _dragPinnedItem;
    private FaceViewModel? _dragFace;
    private FrameworkElement? _dragSourceContainer;
    private double _dragRowCenterY;
    private bool _dragPreviewChanged;
    private bool _dragCommitted;
    private Point _dragStart;
    private bool _suppressClick;

    public FaceView()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyVisualStyle();
        DataContextChanged += (_, _) => ApplyVisualStyle();
        SizeChanged += (_, _) => UpdateScrollerWidth();
        WidgetHost.SizeChanged += (_, _) => UpdateScrollerWidth();
    }

    private PanelVisualStyle CurrentVisualStyle =>
        (DataContext as FaceViewModel)?.VisualStyle ?? PanelVisualStyle.Capsule;

    private void ApplyVisualStyle()
    {
        if (AppsColumn is null)
        {
            return;
        }

        AppsColumn.Width = CurrentVisualStyle == PanelVisualStyle.Capsule
            ? GridLength.Auto
            : new GridLength(1, GridUnitType.Star);
        UpdateScrollerWidth();
    }

    private void UpdateScrollerWidth()
    {
        if (AppsScroller is null)
        {
            return;
        }

        if (CurrentVisualStyle != PanelVisualStyle.Capsule)
        {
            AppsScroller.ClearValue(MaxWidthProperty);
            return;
        }

        var chrome = CapsuleSurface.Margin.Left + CapsuleSurface.Margin.Right
            + CapsuleSurface.BorderThickness.Left + CapsuleSurface.BorderThickness.Right + 6;
        var widgets = WidgetHost.Visibility == Visibility.Visible ? WidgetHost.ActualWidth : 0;
        AppsScroller.MaxWidth = Math.Max(80, ActualWidth - chrome - widgets);
    }

    private void OnAppsPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (AppsScroller.ScrollableWidth <= 0)
        {
            return;
        }

        var step = Math.Sign(e.Delta) * 120.0;
        AppsScroller.ScrollToHorizontalOffset(
            Math.Clamp(AppsScroller.HorizontalOffset - step, 0, AppsScroller.ScrollableWidth));
        e.Handled = true;
    }

    private void OnItemClick(object sender, RoutedEventArgs e)
    {
        if (_suppressClick)
        {
            _suppressClick = false;
            return;
        }

        if (sender is not Button { DataContext: BarItemViewModel item } button || DataContext is not FaceViewModel face)
        {
            return;
        }

        AnimateLaunchBounce(button, face);

        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        face.Activate(item, button, shift);
    }

    private static void AnimateLaunchBounce(Button button, FaceViewModel face)
    {
        if (!face.AnimateLaunch)
        {
            return;
        }

        var scale = new ScaleTransform(1, 1);
        button.RenderTransformOrigin = new Point(0.5, 0.5);
        button.RenderTransform = scale;

        var animation = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(430) };
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(0)));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(1.22, KeyTime.FromPercent(0.4))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut },
        });
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(0.93, KeyTime.FromPercent(0.7)));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(1)));

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    private void OnItemPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _suppressClick = false;
        if (e.ChangedButton == MouseButton.Left
            && sender is Button { DataContext: BarItemViewModel { Model.Pinned: not null } item })
        {
            _dragItem = item;
            _dragStart = e.GetPosition(this);
        }
        else
        {
            _dragItem = null;
        }
    }

    private void OnItemPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed
            || _dragItem is not { } item
            || item.Model.Pinned is not { } pinned)
        {
            return;
        }

        var position = e.GetPosition(this);
        if (Math.Abs(position.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(position.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragItem = null;
        _dragPinnedItem = item;
        _suppressClick = true;
        HideReorderMarker();

        _dragFace = DataContext as FaceViewModel;
        _dragPreviewChanged = false;
        _dragCommitted = false;
        _dragSourceContainer = null;
        _dragRowCenterY = _dragStart.Y;
        if (_dragFace is not null && AppsItems.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement container)
        {
            _dragSourceContainer = container;
            var bounds = container.TransformToAncestor(FaceRoot)
                .TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
            _dragRowCenterY = bounds.Top + bounds.Height / 2;
            container.Opacity = 0.22;
        }

        var startPoint = new Point(_dragStart.X, _dragRowCenterY);
        ShowDragGhost(item, startPoint);
        try
        {
            DragDrop.DoDragDrop(
                (DependencyObject)sender,
                new DataObject(PinnedDragFormat, pinned.Id),
                DragDropEffects.Move);
        }
        finally
        {
            HideDragGhost();
            HideReorderMarker();
            if (_dragSourceContainer is not null)
            {
                _dragSourceContainer.Opacity = 1;
                _dragSourceContainer = null;
            }

            if (!_dragCommitted && _dragPreviewChanged)
            {
                _dragFace?.ReloadItems();
            }

            _dragFace = null;
            _dragPinnedItem = null;
            _dragPreviewChanged = false;
            _dragCommitted = false;
        }
    }

    /// <summary>Middle click closes the window(s) of a running app without activating it.</summary>
    private void OnItemPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle)
        {
            return;
        }

        if (sender is Button { DataContext: BarItemViewModel item } && DataContext is FaceViewModel face && item.IsRunning)
        {
            e.Handled = true;
            face.CloseItem(item);
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(PinnedDragFormat))
        {
            e.Effects = DragDropEffects.Move;
            var point = e.GetPosition(FaceRoot);
            UpdateDragGhost(point);
            ApplyLiveReorder(point);
            HideReorderMarker();
            DropOverlay.Visibility = Visibility.Collapsed;
        }
        else if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            DropOverlay.Visibility = Visibility.Visible;
            HideReorderMarker();
        }
        else
        {
            e.Effects = DragDropEffects.None;
            HideReorderMarker();
        }

        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        HideReorderMarker();
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        HideReorderMarker();
        HideDragGhost();
        e.Handled = true;

        if (e.Data.GetData(PinnedDragFormat) is string pinnedId && DataContext is FaceViewModel reorderFace)
        {
            var item = reorderFace.Items.FirstOrDefault(i =>
                i.Model.Pinned is { } pinned && string.Equals(pinned.Id, pinnedId, StringComparison.OrdinalIgnoreCase));
            if (item is not null)
            {
                var finalIndex = reorderFace.Items.IndexOf(item);
                if (finalIndex >= 0)
                {
                    reorderFace.MovePinned(item, finalIndex);
                }

                _dragCommitted = true;
            }

            return;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
        {
            return;
        }

        if (DataContext is FaceViewModel face)
        {
            face.AddDroppedFiles(files);
        }
    }

    private void ApplyLiveReorder(Point point)
    {
        if (_dragFace is not { } face || _dragPinnedItem is not { } item)
        {
            return;
        }

        var pinnedCount = face.Config.PinnedApps.Count;
        var current = face.Items.IndexOf(item);
        if (pinnedCount < 2 || current < 0 || current >= pinnedCount)
        {
            return;
        }

        if (!TryGetDropTarget(point, out var insertion, out _, out _))
        {
            return;
        }

        // insertion is a position in the current list (including the dragged placeholder).
        var finalIndex = insertion > current ? insertion - 1 : insertion;
        finalIndex = Math.Clamp(finalIndex, 0, pinnedCount - 1);
        if (finalIndex == current)
        {
            return;
        }

        face.Items.Move(current, finalIndex);
        _dragPreviewChanged = true;
    }

    private void UpdateReorderMarker(Point point)
    {
        if (!TryGetDropTarget(point, out _, out var markerX, out var markerY))
        {
            HideReorderMarker();
            return;
        }

        Canvas.SetLeft(ReorderMarker, markerX - ReorderMarker.Width / 2);
        Canvas.SetTop(ReorderMarker, markerY);
        ReorderMarker.Visibility = Visibility.Visible;
    }

    private void HideReorderMarker()
    {
        ReorderMarker.Visibility = Visibility.Collapsed;
    }

    private void ShowDragGhost(BarItemViewModel item, Point point)
    {
        DragGhostText.Text = item.Initial;
        DragGhostText.Visibility = item.Icon is null ? Visibility.Visible : Visibility.Collapsed;
        DragGhostIcon.Source = item.Icon;
        DragGhostIcon.Visibility = item.Icon is null ? Visibility.Collapsed : Visibility.Visible;
        PositionDragGhost(point);
        DragGhost.Visibility = Visibility.Visible;
    }

    private void UpdateDragGhost(Point point)
    {
        if (DragGhost.Visibility != Visibility.Visible)
        {
            if (_dragFace is null)
            {
                return;
            }

            DragGhost.Visibility = Visibility.Visible;
        }

        PositionDragGhost(point);
    }

    private void PositionDragGhost(Point point)
    {
        Canvas.SetLeft(DragGhost, point.X - DragGhost.Width / 2);
        Canvas.SetTop(DragGhost, _dragRowCenterY - DragGhost.Height / 2);
    }

    private void HideDragGhost()
    {
        DragGhost.Visibility = Visibility.Collapsed;
    }

    private bool TryGetDropTarget(Point point, out int targetIndex, out double markerX, out double markerY)
    {
        targetIndex = -1;
        markerX = 0;
        markerY = 0;
        if (DataContext is not FaceViewModel face)
        {
            return false;
        }

        var pinnedCount = face.Config.PinnedApps.Count;
        if (pinnedCount == 0)
        {
            return false;
        }

        FrameworkElement? last = null;
        var count = Math.Min(pinnedCount, AppsItems.Items.Count);
        for (var i = 0; i < count; i++)
        {
            if (AppsItems.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container)
            {
                continue;
            }

            last = container;
            var bounds = container.TransformToAncestor(FaceRoot)
                .TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
            if (point.X < bounds.Left + bounds.Width / 2)
            {
                targetIndex = i;
                markerX = bounds.Left;
                markerY = bounds.Top + (bounds.Height - ReorderMarker.Height) / 2;
                return true;
            }
        }

        if (last is null)
        {
            return false;
        }

        var lastBounds = last.TransformToAncestor(FaceRoot)
            .TransformBounds(new Rect(0, 0, last.ActualWidth, last.ActualHeight));
        targetIndex = pinnedCount;
        markerX = lastBounds.Right;
        markerY = lastBounds.Top + (lastBounds.Height - ReorderMarker.Height) / 2;
        return true;
    }
}
