using GVRemoteControl.ViewModels;
using Wpf.Ui.Controls;

namespace GVRemoteControl.Views.Pages;

public partial class SettingsDialog : FluentWindow
{
    public SettingsDialog(SettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.RequestClose += saved =>
        {
            DialogResult = saved;
            Close();
        };
    }
}
