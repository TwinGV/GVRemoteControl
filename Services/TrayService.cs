using System.IO;
using System.Windows;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace GVRemoteControl.Services;

/// <summary>
/// Manages the Windows system tray NotifyIcon and context menu using explicit WinForms aliases
/// to prevent namespace collisions with WPF types.
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _contextMenu;
    private readonly Drawing.Icon _trayIcon;
    private readonly bool _ownsTrayIcon;
    private bool _disposed;

    public event Action? OpenRequested;
    public event Action? ScanNetworkRequested;
    public event Action? ExitRequested;

    public TrayService()
    {
        (_trayIcon, _ownsTrayIcon) = LoadTrayIcon();

        _contextMenu = new WinForms.ContextMenuStrip();

        var openItem = new WinForms.ToolStripMenuItem("Открыть GVRemoteControl")
        {
            Font = new Drawing.Font(_contextMenu.Font, Drawing.FontStyle.Bold)
        };
        openItem.Click += (_, _) =>
        {
            if (!_disposed)
            {
                OpenRequested?.Invoke();
            }
        };

        var scanItem = new WinForms.ToolStripMenuItem("Сканировать сеть");
        scanItem.Click += (_, _) =>
        {
            if (!_disposed)
            {
                ScanNetworkRequested?.Invoke();
            }
        };

        var exitItem = new WinForms.ToolStripMenuItem("Выход");
        exitItem.Click += (_, _) =>
        {
            if (!_disposed)
            {
                ExitRequested?.Invoke();
            }
        };

        _contextMenu.Items.Add(openItem);
        _contextMenu.Items.Add(scanItem);
        _contextMenu.Items.Add(new WinForms.ToolStripSeparator());
        _contextMenu.Items.Add(exitItem);

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _trayIcon,
            Text = "GVRemoteControl (Ctrl+Alt+R)",
            ContextMenuStrip = _contextMenu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (!_disposed && e.Button == WinForms.MouseButtons.Left)
            {
                OpenRequested?.Invoke();
            }
        };

        _notifyIcon.MouseDoubleClick += (_, e) =>
        {
            if (!_disposed && e.Button == WinForms.MouseButtons.Left)
            {
                OpenRequested?.Invoke();
            }
        };
    }

    private static (Drawing.Icon Icon, bool OwnsIcon) LoadTrayIcon()
    {
        try
        {
            var resourceInfo = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (resourceInfo?.Stream is not null)
            {
                using Stream stream = resourceInfo.Stream;
                return (new Drawing.Icon(stream), true);
            }
        }
        catch
        {
            // Fallback below if pack resource is unavailable.
        }

        return (Drawing.SystemIcons.Application, false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _contextMenu.Dispose();
        if (_ownsTrayIcon)
        {
            _trayIcon.Dispose();
        }
    }
}
