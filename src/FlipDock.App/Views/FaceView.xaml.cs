using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlipDock.App.ViewModels;

namespace FlipDock.App.Views;

public partial class FaceView : UserControl
{
    public FaceView()
    {
        InitializeComponent();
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
}
