using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlipDock.App.ViewModels;
using FlipDock.Core.Settings;

namespace FlipDock.App.Views;

public partial class FaceView : UserControl
{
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
        if (sender is not Button { DataContext: BarItemViewModel item } button || DataContext is not FaceViewModel face)
        {
            return;
        }

        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        face.Activate(item, button, shift);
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

    private void OnPinBadgeClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { DataContext: BarItemViewModel item } && DataContext is FaceViewModel face)
        {
            face.PinToCurrentFace(item);
        }
    }

    private void OnCloseBadgeClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { DataContext: BarItemViewModel item } && DataContext is FaceViewModel face)
        {
            face.CloseItem(item);
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            DropOverlay.Visibility = Visibility.Visible;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        e.Handled = true;

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
        {
            return;
        }

        if (DataContext is FaceViewModel face)
        {
            face.AddDroppedFiles(files);
        }
    }
}
