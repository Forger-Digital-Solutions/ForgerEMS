using System.ComponentModel;
using System.Windows;
using VentoyToolkitSetup.Wpf.ViewModels;

namespace VentoyToolkitSetup.Wpf;

public partial class FullRebuildWindow : Window
{
    public FullRebuildWindow(FullRebuildViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not FullRebuildViewModel { IsBusy: true })
        {
            Close();
        }
    }

    /// <summary>Closing mid-operation would leave the drive half done with nobody watching.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = DataContext is FullRebuildViewModel { IsBusy: true };
        base.OnClosing(e);
    }
}
