using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;
using Windows.Graphics;
using WinRT;
using WinRT.Interop;

namespace HotelPriceMonitor.Controls;

public sealed class SystemTrayIconEventArgs : EventArgs
{
    internal SystemTrayIconEventArgs() { }
    public FlyoutBase? Flyout { get; set; }
}

public sealed partial class SystemTrayIcon : IDisposable
{
    private const uint TrayIconCallbackId = 0x8765;
    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIM_SETVERSION = 0x00000004;

    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_SHOWTIP = 0x00000080;

    private const uint WM_GETMINMAXINFO = 0x0024;
    private const uint WM_ACTIVATE = 0x0006;
    private const uint WM_CONTEXTMENU = 0x007B;
    private const uint WM_USER = 0x0400;
    private const uint NIN_SELECT = WM_USER;

    private const int GWL_STYLE = -16;
    private const uint WS_POPUP = 0x80000000;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const uint SWP_NOOWNERZORDER = 0x0200;
    private const int SW_HIDE = 0;
    private const int SW_SHOW = 5;
    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x00000010;

    private static readonly uint WM_TASKBARCREATED = RegisterWindowMessage("TaskbarCreated");

    private readonly Window _window;
    private readonly nint _windowHandle;
    private readonly TrayWindowMessageMonitor _monitor;
    private IconId _currentIcon;
    private nint _ownedIconHandle;
    private string _tooltip;
    private readonly FrameworkElement _root;
    private FlyoutBase? _currentFlyout;
    private bool _disposed;
    private bool _isVisible;

    public SystemTrayIcon(uint trayiconId, string iconPath, string tooltip)
    {
        TrayIconId = trayiconId;
        _tooltip = tooltip;
        _window = new Window();
        _window.Content = _root = new Grid();
        _windowHandle = WindowNative.GetWindowHandle(_window);
        _window.AppWindow.IsShownInSwitchers = false;

        SetWindowLong(_windowHandle, GWL_STYLE, unchecked((int)WS_POPUP));
        SetWindowPos(_windowHandle, 0, 0, 0, 0, 0, SWP_FRAMECHANGED | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOOWNERZORDER);

        _window.AppWindow.Presenter.As<OverlappedPresenter>().IsAlwaysOnTop = true;
        _monitor = new TrayWindowMessageMonitor(_windowHandle);
        _monitor.WindowMessageReceived += WindowMessageReceived;

        SetIcon(iconPath);
    }

    ~SystemTrayIcon() => Dispose(false);

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    private void Dispose(bool disposing)
    {
        if (_disposed) return;
        _disposed = true;
        if (disposing)
        {
            _monitor.Dispose();
            _window.Close();
        }
        RemoveFromTray(TrayIconId);
        ReleaseOwnedIcon();
    }

    private void CheckDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public uint TrayIconId { get; }

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            CheckDisposed();
            _isVisible = value;
            if (_isVisible) AddToTray(TrayIconId);
            else RemoveFromTray(TrayIconId);
        }
    }

    public ElementTheme RequestedTheme
    {
        get => _root.RequestedTheme;
        set
        {
            CheckDisposed();
            _root.RequestedTheme = value;
        }
    }

    public string Tooltip
    {
        get => _tooltip;
        set
        {
            CheckDisposed();
            if (_tooltip != value)
            {
                _tooltip = value;
                if (IsVisible) SendNotifyIcon(NIM_MODIFY, TrayIconId, 0, Tooltip, 0);
            }
        }
    }

    public event TypedEventHandler<SystemTrayIcon, SystemTrayIconEventArgs>? LeftClick;
    public event TypedEventHandler<SystemTrayIcon, SystemTrayIconEventArgs>? RightClick;

    public void SetIcon(string iconPath)
    {
        CheckDisposed();
        ArgumentNullException.ThrowIfNull(iconPath);

        string resolvedIconPath = Path.IsPathRooted(iconPath)
            ? iconPath
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, iconPath));

        int size = Math.Max((int)(GetDpiForWindow(_windowHandle) / 6d), 1);
        nint hIcon = LoadImage(0, resolvedIconPath, IMAGE_ICON, size, size, LR_LOADFROMFILE);
        if (hIcon == 0)
            throw new ArgumentException($"Failed to load icon from {iconPath}", nameof(iconPath));

        ReleaseOwnedIcon();
        _ownedIconHandle = hIcon;
        _currentIcon = new IconId((ulong)hIcon);
        if (IsVisible)
            SendNotifyIcon(NIM_MODIFY, TrayIconId, (nint)_currentIcon.Value, Tooltip, 0);
    }

    private void ReleaseOwnedIcon()
    {
        if (_ownedIconHandle != 0)
        {
            DestroyIcon(_ownedIconHandle);
            _ownedIconHandle = 0;
        }
    }

    private unsafe void WindowMessageReceived(uint messageId, nuint wParam, nint lParam)
    {
        if (WM_TASKBARCREATED != 0 && messageId == WM_TASKBARCREATED)
        {
            if (_isVisible) AddToTray(TrayIconId);
            return;
        }

        switch (messageId)
        {
            case WM_GETMINMAXINFO:
                var info = (MINMAXINFO*)lParam;
                info->ptMinTrackSize.X = 0;
                info->ptMinTrackSize.Y = 0;
                break;
            case TrayIconCallbackId:
                ProcessTrayIconEvents(lParam);
                break;
            case WM_ACTIVATE:
                if (wParam == 0)
                    _window.DispatcherQueue.TryEnqueue(() => _currentFlyout?.Hide());
                break;
        }
    }

    private unsafe void ShowFlyout(FlyoutBase flyout)
    {
        CheckDisposed();
        CloseFlyout();

        var icon = new NOTIFYICONIDENTIFIER
        {
            cbSize = (uint)sizeof(NOTIFYICONIDENTIFIER),
            hWnd = _windowHandle,
            uID = TrayIconId,
        };

        if (Shell_NotifyIconGetRect(ref icon, out var location) == 0)
        {
            flyout.ShouldConstrainToRootBounds = false;
            _currentFlyout = flyout;
            var grid = (Grid)_window.Content;
            grid.ContextFlyout = flyout;

            _window.AppWindow.MoveAndResize(
                new RectInt32(location.Left, location.Top, 0, 0),
                DisplayArea.GetFromPoint(new PointInt32(0, 0), DisplayAreaFallback.Primary));
            _window.Activate();
            ShowWindow(_windowHandle, SW_SHOW);
            SetForegroundWindow(_windowHandle);

            double scale = grid.XamlRoot?.RasterizationScale ?? 1.0;
            double w = (location.Right - location.Left) / scale;
            double h = (location.Bottom - location.Top) / scale;

            _currentFlyout.ShowAt(_root, new FlyoutShowOptions
            {
                Position = new Point(0, 0),
                ExclusionRect = new Rect(0, 0, w, h)
            });
            _currentFlyout.Closing += CurrentFlyout_Closing;
        }
    }

    private void CurrentFlyout_Closing(FlyoutBase sender, FlyoutBaseClosingEventArgs args)
    {
        sender.Closing -= CurrentFlyout_Closing;
        ShowWindow(_windowHandle, SW_HIDE);
    }

    public void CloseFlyout()
    {
        CheckDisposed();
        if (_currentFlyout is not null)
        {
            _currentFlyout.Closing -= CurrentFlyout_Closing;
            if (_currentFlyout.IsOpen) _currentFlyout.Hide();
            _currentFlyout = null;
        }
        ShowWindow(_windowHandle, SW_HIDE);
    }

    private void AddToTray(uint iconId)
    {
        nint hicon = (nint)_currentIcon.Value;
        SendNotifyIcon(NIM_ADD, iconId, hicon, Tooltip, TrayIconCallbackId);
        SendNotifyIcon(NIM_SETVERSION, iconId, hicon, Tooltip, TrayIconCallbackId);
    }

    private unsafe void RemoveFromTray(uint iconId)
    {
        if (Environment.Is64BitProcess)
        {
            var data = new NOTIFYICONDATAW64 { cbSize = (uint)sizeof(NOTIFYICONDATAW64), hWnd = _windowHandle, uID = iconId };
            Shell_NotifyIcon64(NIM_DELETE, &data);
        }
        else
        {
            var data = new NOTIFYICONDATAW32 { cbSize = (uint)sizeof(NOTIFYICONDATAW32), hWnd = _windowHandle, uID = iconId };
            Shell_NotifyIcon32(NIM_DELETE, &data);
        }
    }

    private unsafe void SendNotifyIcon(uint message, uint iconId, nint hicon, string? tooltip, uint callbackId)
    {
        uint flags = 0;
        if (hicon != 0) flags |= NIF_ICON;
        if (!string.IsNullOrEmpty(tooltip)) flags |= NIF_TIP | NIF_SHOWTIP;
        if (callbackId > 0) flags |= NIF_MESSAGE;

        if (Environment.Is64BitProcess)
        {
            var data = new NOTIFYICONDATAW64
            {
                cbSize = (uint)sizeof(NOTIFYICONDATAW64),
                hWnd = _windowHandle,
                uID = iconId,
                uFlags = flags,
                hIcon = hicon,
                uCallbackMessage = TrayIconCallbackId,
                VersionOrTimeout = 4
            };
            if (!string.IsNullOrEmpty(tooltip))
            {
                int len = Math.Min(127, tooltip.Length);
                for (int i = 0; i < len; i++) data.szTip[i] = tooltip[i];
            }
            Shell_NotifyIcon64(message, &data);
        }
        else
        {
            var data = new NOTIFYICONDATAW32
            {
                cbSize = (uint)sizeof(NOTIFYICONDATAW32),
                hWnd = _windowHandle,
                uID = iconId,
                uFlags = flags,
                hIcon = hicon,
                uCallbackMessage = TrayIconCallbackId,
                VersionOrTimeout = 4
            };
            if (!string.IsNullOrEmpty(tooltip))
            {
                int len = Math.Min(127, tooltip.Length);
                for (int i = 0; i < len; i++) data.szTip[i] = tooltip[i];
            }
            Shell_NotifyIcon32(message, &data);
        }
    }

    private void ProcessTrayIconEvents(nint lParam)
    {
        int iconId = unchecked((short)((long)lParam >> 16));
        if (iconId != TrayIconId) return;

        uint type = (uint)(lParam & 0xffff);
        SystemTrayIconEventArgs? args = null;
        if (type == NIN_SELECT)
            LeftClick?.Invoke(this, args = new SystemTrayIconEventArgs());
        else if (type == WM_CONTEXTMENU)
            RightClick?.Invoke(this, args = new SystemTrayIconEventArgs());

        if (args?.Flyout != null)
            ShowFlyout(args.Flyout);
    }

    private sealed class TrayWindowMessageMonitor : IDisposable
    {
        private GCHandle? _monitorGCHandle;
        private readonly nint _hwnd;
        private readonly object _lockObject = new();
        private static nuint _classIdCounter = 101;
        private readonly nuint _classId;
        private Action<uint, nuint, nint>? _nativeMessage;

        public TrayWindowMessageMonitor(nint hwnd)
        {
            _classId = _classIdCounter++;
            _hwnd = hwnd;
        }

        ~TrayWindowMessageMonitor() => RemoveSubclass();

        public event Action<uint, nuint, nint> WindowMessageReceived
        {
            add
            {
                if (_nativeMessage is null) InstallSubclass();
                _nativeMessage += value;
            }
            remove
            {
                _nativeMessage -= value;
                if (_nativeMessage is null) RemoveSubclass();
            }
        }

        public void Dispose()
        {
            RemoveSubclass();
            GC.SuppressFinalize(this);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static nint SubclassProc(nint hWnd, uint uMsg, nuint wParam, nint lParam, nuint uIdSubclass, nuint dwRefData)
        {
            var handle = GCHandle.FromIntPtr((nint)dwRefData);
            if (handle.IsAllocated && handle.Target is TrayWindowMessageMonitor monitor)
                monitor._nativeMessage?.Invoke(uMsg, wParam, lParam);
            return DefSubclassProc(hWnd, uMsg, wParam, lParam);
        }

        private unsafe void InstallSubclass()
        {
            lock (_lockObject)
            {
                if (!_monitorGCHandle.HasValue)
                {
                    _monitorGCHandle = GCHandle.Alloc(this, GCHandleType.Weak);
                    delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> proc = &SubclassProc;
                    SetWindowSubclass(_hwnd, (nint)proc, _classId, (nuint)GCHandle.ToIntPtr(_monitorGCHandle.Value));
                }
            }
        }

        private unsafe void RemoveSubclass()
        {
            lock (_lockObject)
            {
                if (_monitorGCHandle.HasValue)
                {
                    delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> proc = &SubclassProc;
                    RemoveWindowSubclass(_hwnd, (nint)proc, _classId);
                    _monitorGCHandle.Value.Free();
                    _monitorGCHandle = null;
                }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONIDENTIFIER { public uint cbSize; public nint hWnd; public uint uID; public Guid guidItem; }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct NOTIFYICONDATAW64
    {
        public uint cbSize; public nint hWnd; public uint uID; public uint uFlags; public uint uCallbackMessage; public nint hIcon;
        public fixed ushort szTip[128]; public uint dwState; public uint dwStateMask; public fixed ushort szInfo[256];
        public uint VersionOrTimeout; public fixed ushort szInfoTitle[64]; public uint dwInfoFlags; public Guid guidItem; public nint hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private unsafe struct NOTIFYICONDATAW32
    {
        public uint cbSize; public nint hWnd; public uint uID; public uint uFlags; public uint uCallbackMessage; public nint hIcon;
        public fixed ushort szTip[128]; public uint dwState; public uint dwStateMask; public fixed ushort szInfo[256];
        public uint VersionOrTimeout; public fixed ushort szInfoTitle[64]; public uint dwInfoFlags; public Guid guidItem; public nint hBalloonIcon;
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint RegisterWindowMessage(string lpString);

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool Shell_NotifyIcon32(uint dwMessage, NOTIFYICONDATAW32* lpData);

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool Shell_NotifyIcon64(uint dwMessage, NOTIFYICONDATAW64* lpData);

    [LibraryImport("shell32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out RECT iconLocation);

    [LibraryImport("user32.dll", EntryPoint = "LoadImageW", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint LoadImage(nint hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint hIcon);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("comctl32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowSubclass(nint hWnd, nint pfnSubclass, nuint uIdSubclass, nuint dwRefData);

    [LibraryImport("comctl32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RemoveWindowSubclass(nint hWnd, nint pfnSubclass, nuint uIdSubclass);

    [LibraryImport("comctl32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint DefSubclassProc(nint hWnd, uint uMsg, nuint wParam, nint lParam);
}
