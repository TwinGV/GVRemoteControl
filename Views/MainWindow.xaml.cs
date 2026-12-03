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
    private readonly LocalConfigService _localConfigService;
    private readonly GlobalHotkeyService _hotkeyService = new();
    private bool _allowClose;
    private bool _pendingRestoreMaximized;
    private bool _hasBeenShownOrLoaded;

    public MainWindow(MainViewModel viewModel, LocalConfigService localConfigService)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _localConfigService = localConfigService;
        DataContext = viewModel;

        RestoreWindowGeometry();

        Loaded += (_, _) =>
        {
            _hasBeenShownOrLoaded = true;
            FocusSearchBox(selectAll: false);
        };
    }

    public void ShowInitialWindow()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (_pendingRestoreMaximized)
        {
            _pendingRestoreMaximized = false;
            WindowState = WindowState.Maximized;
        }
    }

    public void InitializeHiddenForTrayAndHotkeys()
    {
        // Creates the Win32 HWND without showing the window on screen or in the taskbar,
        // allowing OnSourceInitialized to register the global hotkey immediately.
        _ = new WindowInteropHelper(this).EnsureHandle();
    }

    public void RestoreAndFocusSearch(bool selectAll = true)
    {
        if (!IsVisible)
        {
            Show();
        }

        if (_pendingRestoreMaximized)
        {
            _pendingRestoreMaximized = false;
            WindowState = WindowState.Maximized;
        }
        else if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();

        FocusSearchBox(selectAll);
    }

    public void SaveWindowStateToConfig()
    {
        _localConfigService.Update(cfg =>
        {
            cfg.LastSelectedOuFilter = _viewModel.SelectedOu;

            if (!_hasBeenShownOrLoaded && !IsVisible)
            {
                return;
            }

            if (WindowState == WindowState.Maximized)
            {
                Rect restore = RestoreBounds;
                if (!restore.IsEmpty &&
                    double.IsFinite(restore.Left) &&
                    double.IsFinite(restore.Top) &&
                    double.IsFinite(restore.Width) &&
                    double.IsFinite(restore.Height) &&
                    restore.Width >= MinWidth &&
                    restore.Height >= MinHeight)
                {
                    cfg.WindowLeft = restore.Left;
                    cfg.WindowTop = restore.Top;
                    cfg.WindowWidth = restore.Width;
                    cfg.WindowHeight = restore.Height;
                }

                cfg.WindowState = nameof(WindowState.Maximized);
            }
            else
            {
                Rect bounds = WindowState == WindowState.Minimized && !RestoreBounds.IsEmpty
                    ? RestoreBounds
                    : new Rect(
                        Left,
                        Top,
                        ActualWidth > 0 ? ActualWidth : Width,
                        ActualHeight > 0 ? ActualHeight : Height);

                if (double.IsFinite(bounds.Left) &&
                    double.IsFinite(bounds.Top) &&
                    double.IsFinite(bounds.Width) &&
                    double.IsFinite(bounds.Height) &&
                    bounds.Width >= MinWidth &&
                    bounds.Height >= MinHeight)
                {
                    cfg.WindowLeft = bounds.Left;
                    cfg.WindowTop = bounds.Top;
                    cfg.WindowWidth = bounds.Width;
                    cfg.WindowHeight = bounds.Height;
                }

                cfg.WindowState = nameof(WindowState.Normal);
            }
        });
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
        SaveWindowStateToConfig();

        if (!_allowClose && _viewModel.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    private void RestoreWindowGeometry()
    {
        LocalConfig cfg = _localConfigService.Current;

        bool hasSize = cfg.WindowWidth is double w && double.IsFinite(w) && w >= MinWidth
            && cfg.WindowHeight is double h && double.IsFinite(h) && h >= MinHeight;
        bool hasPos = cfg.WindowLeft is double l && double.IsFinite(l)
            && cfg.WindowTop is double t && double.IsFinite(t);

        if (hasSize)
        {
            Width = Math.Min(cfg.WindowWidth!.Value, Math.Max(MinWidth, SystemParameters.VirtualScreenWidth));
            Height = Math.Min(cfg.WindowHeight!.Value, Math.Max(MinHeight, SystemParameters.VirtualScreenHeight));
        }

        if (hasPos && hasSize && IsRectVisibleOnVirtualScreen(cfg.WindowLeft!.Value, cfg.WindowTop!.Value, Width, Height))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = cfg.WindowLeft.Value;
            Top = cfg.WindowTop.Value;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        _pendingRestoreMaximized = string.Equals(cfg.WindowState, nameof(WindowState.Maximized), StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRectVisibleOnVirtualScreen(double left, double top, double width, double height)
    {
        double vsLeft = SystemParameters.VirtualScreenLeft;
        double vsTop = SystemParameters.VirtualScreenTop;
        double vsRight = vsLeft + SystemParameters.VirtualScreenWidth;
        double vsBottom = vsTop + SystemParameters.VirtualScreenHeight;

        const double minVisibleEdge = 80;
        const double minVisibleTitleHeight = 40;

        return left + width >= vsLeft + minVisibleEdge
            && left <= vsRight - minVisibleEdge
            && top >= vsTop - 10
            && top <= vsBottom - minVisibleTitleHeight;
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
