using System.Windows.Controls;
using System.Windows.Input;

namespace FlipDock.App.Widgets;

public partial class ClockWidgetView : UserControl
{
    public ClockWidgetView()
    {
        InitializeComponent();
    }

    private void OnClick(object sender, MouseButtonEventArgs e)
    {
        Calendar.ResetToToday();
        CalPopup.IsOpen = true;
        e.Handled = true;
    }
}
