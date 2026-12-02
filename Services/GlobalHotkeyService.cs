using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace GVRemoteControl.Services;

/// <summary>
/// Registers the global system-wide Ctrl+Alt+R hotkey via user32.dll and cleans it up on exit.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyId = 0x5241; // "RA"
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkR = 0x52;
    private const int WmHotkey = 0x0312;

    private HwndSource? _hwndSource;
    private Action? _callback;
    private bool _isRegistered;

    public bool Register(nint windowHandle, Action onHotkeyPressed)
    {
        if (windowHandle == nint.Zero)
        {
            return false;
        }

        Unregister();

        _callback = onHotkeyPressed;
        _hwndSource = HwndSource.FromHwnd(windowHandle);
        _hwndSource?.AddHook(WndProc);

        _isRegistered = NativeMethods.RegisterHotKey(
            windowHandle,
            HotkeyId,
            ModControl | ModAlt | ModNoRepeat,
            VkR);

        return _isRegistered;
    }

    public void Unregister()
    {
        if (_hwndSource is not null)
        {
            if (_isRegistered && _hwndSource.Handle != nint.Zero)
            {
                _ = NativeMethods.UnregisterHotKey(_hwndSource.Handle, HotkeyId);
            }

            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        _isRegistered = false;
        _callback = null;
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            _callback?.Invoke();
            handled = true;
        }

        return nint.Zero;
    }

    public void Dispose()
    {
        Unregister();
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool UnregisterHotKey(nint hWnd, int id);
    }
}
