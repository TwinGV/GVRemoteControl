using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using GVRemoteControl.Services;
using GVRemoteControl.ViewModels;
using Wpf.Ui.Controls;

namespace GVRemoteControl.Views;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _viewModel;
    private readonly GlobalHotkeyService _hotkeyService = new();
    private bool _allowClose;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += (_, _) => FocusSearchBox(selectAll: false);
    }

    public void RestoreAndFocusSearch(bool selectAll = true)
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();

        FocusSearchBox(selectAll);
    }

    public void AllowCloseAndClose()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        nint hwnd = new WindowInteropHelper(this).Handle;
        _hotkeyService.Register(hwnd, () => Dispatcher.Invoke(() => RestoreAndFocusSearch(selectAll: true)));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose && _viewModel.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _hotkeyService.Dispose();
        base.OnClosed(e);
    }

    private void FocusSearchBox(bool selectAll)
    {
        SearchBox.Focus();
        if (selectAll && !string.IsNullOrEmpty(SearchBox.Text))
        {
            SearchBox.SelectAll();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            FocusSearchBox(selectAll: true);
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (!_viewModel.TryHandleEscape())
            {
                Hide();
            }
        }
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down || ComputersGrid.Items.Count == 0)
        {
            return;
        }

        e.Handled = true;
        if (ComputersGrid.SelectedIndex < 0)
        {
            ComputersGrid.SelectedIndex = 0;
        }

        ComputersGrid.UpdateLayout();
        if (ComputersGrid.ItemContainerGenerator.ContainerFromIndex(ComputersGrid.SelectedIndex) is DataGridRow row)
        {
            row.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            row.Focus();
        }
        else
        {
            ComputersGrid.Focus();
        }
    }

    private void ComputersGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _viewModel.SelectedComputer is not null)
        {
            e.Handled = true;
            _viewModel.ConnectDefaultCommand.Execute(_viewModel.SelectedComputer);
        }
    }
}
