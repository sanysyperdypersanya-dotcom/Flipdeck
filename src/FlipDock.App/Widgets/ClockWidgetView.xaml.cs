using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlipDock.App.ViewModels;

namespace FlipDock.App.Widgets;

public partial class ClockWidgetView : UserControl
{
    public ClockWidgetView()
    {
        InitializeComponent();
        CalPopup.Closed += (_, _) => SetCalendarOpen(false);
    }

    private void OnClick(object sender, MouseButtonEventArgs e)
    {
        Calendar.ResetToToday();
        SetCalendarOpen(true);
        CalPopup.IsOpen = true;
        e.Handled = true;
    }

    private void SetCalendarOpen(bool open)
    {
        if (DataContext is ClockWidgetViewModel viewModel)
        {
            viewModel.IsCalendarOpen = open;
        }
    }
}
