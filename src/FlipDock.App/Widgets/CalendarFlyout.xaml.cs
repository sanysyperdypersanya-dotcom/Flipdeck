using System.Windows;
using System.Windows.Controls;
using FlipDock.App.ViewModels;

namespace FlipDock.App.Widgets;

public partial class CalendarFlyout : UserControl
{
    private readonly CalendarFlyoutViewModel _viewModel = new(DateTime.Today);

    public CalendarFlyout()
    {
        InitializeComponent();
        DataContext = _viewModel;
    }

    public void ResetToToday() => _viewModel.ResetToToday();

    private void OnPrev(object sender, RoutedEventArgs e) => _viewModel.Move(-1);

    private void OnNext(object sender, RoutedEventArgs e) => _viewModel.Move(1);
}
