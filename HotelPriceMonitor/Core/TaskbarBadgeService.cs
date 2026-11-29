using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.BadgeNotifications;
using System;
using System.Runtime.InteropServices;
using Windows.UI;
using Windows.UI.ViewManagement;
using WinRT.Interop;

namespace HotelPriceMonitor.Core;

/// <summary>
/// 任务栏图标角标服务：
/// - 收到推送消息且主窗口未处于前台时显示 NewMessage 角标，打开/激活主窗口后消失；
/// - 开启监控时显示 Playing 角标（NewMessage 优先级更高，打开窗口清除 NewMessage 后若仍在监控则恢复 Playing）；
/// - 可通过“设置 → 外观”开关随时启用或关闭。
/// 打包运行（MSIX）时直接使用 WinUI 3 原生 <see cref="BadgeNotificationManager"/>；
/// 未打包运行（独立 exe / 调试）时自动回退到 Win32 ITaskbarList3.SetOverlayIcon 绘制对应字形角标，兼容 Native AOT。
/// </summary>
internal static class TaskbarBadgeService
{
    private enum DesiredBadge
    {
        None,
        Playing,
        NewMessage
    }

    private static readonly object Gate = new();
    private static readonly bool HasPackageIdentity = CheckHasPackageIdentity();

    private static IntPtr _hwnd;
    private static DispatcherQueue? _dispatcher;
    private static bool _isWindowActive;
    private static bool _isMonitoring;
    private static bool _hasUnreadPush;
    private static bool _disposed;

    // 未打包模式下的 Win32 ITaskbarList3 COM 指针与缓存的 HICON（仅在 UI 线程访问）。
    private static IntPtr _taskbarListPtr;
    private static bool _taskbarListInitFailed;
    private static IntPtr _playingIcon;
    private static IntPtr _newMessageIcon;

    /// <summary>绑定主窗口并监听激活状态；窗口激活后自动清除未读推送角标。</summary>
    public static void AttachWindow(Window window)
    {
        IntPtr hwnd = WindowNative.GetWindowHandle(window);
        lock (Gate)
        {
            _hwnd = hwnd;
            _dispatcher = window.DispatcherQueue;
            _isWindowActive = true;
            _disposed = false;
        }

        window.Activated += OnWindowActivated;
    }

    /// <summary>隐藏到托盘时标记窗口不再处于前台，以便后续推送显示 NewMessage 角标。</summary>
    public static void OnWindowHiddenToTray()
    {
        lock (Gate)
            _isWindowActive = false;
    }

    /// <summary>监控开关变化时更新角标状态（开启时显示 Playing，关闭时清除）。</summary>
    public static void SetMonitoring(bool enabled)
    {
        lock (Gate)
        {
            if (_disposed) return;
            _isMonitoring = enabled;
        }

        QueueApply();
    }

    /// <summary>推送消息已发出：若主窗口未打开在前台，则显示 NewMessage 角标，直到打开窗口。</summary>
    public static void OnPushSent()
    {
        lock (Gate)
        {
            if (_disposed) return;
            if (IsWindowOpenInForegroundLocked()) return;
            _hasUnreadPush = true;
        }

        QueueApply();
    }

    /// <summary>用户在设置 → 外观里开关任务栏角标时立即生效。</summary>
    public static void SetEnabled(bool enabled)
    {
        _ = enabled;
        QueueApply();
    }

    /// <summary>窗口加载完成或从托盘恢复后刷新一次角标，确保任务栏按钮就绪时显示正确。</summary>
    public static void Refresh() => QueueApply();

    /// <summary>应用退出时清除任务栏角标并释放 Win32 图标与 COM 资源。</summary>
    public static void ClearAndDispose()
    {
        DispatcherQueue? dispatcher;
        lock (Gate)
        {
            if (_disposed) return;
            _disposed = true;
            _isMonitoring = false;
            _hasUnreadPush = false;
            dispatcher = _dispatcher;
        }

        if (dispatcher is not null && !dispatcher.HasThreadAccess)
        {
            if (!dispatcher.TryEnqueue(DisposeResourcesOnUiThread))
                ClearPackagedBadgeSafe();
        }
        else
        {
            DisposeResourcesOnUiThread();
        }
    }

    private static void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        bool active = args.WindowActivationState != WindowActivationState.Deactivated;
        lock (Gate)
        {
            if (_disposed) return;
            _isWindowActive = active;
            if (active)
                _hasUnreadPush = false;
        }

        // 窗口从托盘/最小化恢复激活时总是重刷一次，既清除 NewMessage，也把 Playing 重新挂到新任务栏按钮上。
        if (active)
            QueueApply();
    }

    private static bool IsWindowOpenInForegroundLocked()
    {
        if (!_isWindowActive || _hwnd == IntPtr.Zero) return false;
        return IsWindowVisible(_hwnd) && !IsIconic(_hwnd) && GetForegroundWindow() == _hwnd;
    }

    private static DesiredBadge ComputeDesiredBadgeLocked()
    {
        if (_disposed || !AppSettings.BadgeNotificationEnabled) return DesiredBadge.None;
        if (_hasUnreadPush) return DesiredBadge.NewMessage;
        if (_isMonitoring) return DesiredBadge.Playing;
        return DesiredBadge.None;
    }

    private static void QueueApply()
    {
        DispatcherQueue? dispatcher;
        lock (Gate)
            dispatcher = _dispatcher;

        if (dispatcher is null || dispatcher.HasThreadAccess)
        {
            ApplyOnUiThread();
            return;
        }

        dispatcher.TryEnqueue(ApplyOnUiThread);
    }

    private static void ApplyOnUiThread()
    {
        DesiredBadge badge;
        IntPtr hwnd;
        lock (Gate)
        {
            badge = ComputeDesiredBadgeLocked();
            hwnd = _hwnd;
        }

        if (HasPackageIdentity && TryApplyPackagedBadge(badge))
            return;

        if (hwnd != IntPtr.Zero)
            ApplyOverlayIconFallback(hwnd, badge);
    }

    private static bool TryApplyPackagedBadge(DesiredBadge badge)
    {
        try
        {
            BadgeNotificationManager manager = BadgeNotificationManager.Current;
            switch (badge)
            {
                case DesiredBadge.NewMessage:
                    manager.SetBadgeAsGlyph(BadgeNotificationGlyph.NewMessage);
                    break;
                case DesiredBadge.Playing:
                    manager.SetBadgeAsGlyph(BadgeNotificationGlyph.Playing);
                    break;
                default:
                    manager.ClearBadge();
                    break;
            }
            return true;
        }
        catch (Exception ex)
        {
            Logger.Warn("BadgeNotificationManager update failed, falling back to taskbar overlay icon", ex);
            return false;
        }
    }

    private static void ClearPackagedBadgeSafe()
    {
        if (!HasPackageIdentity) return;
        try { BadgeNotificationManager.Current.ClearBadge(); } catch (Exception) { }
    }

    private static void DisposeResourcesOnUiThread()
    {
        ClearPackagedBadgeSafe();

        IntPtr hwnd;
        lock (Gate)
            hwnd = _hwnd;

        if (hwnd != IntPtr.Zero && _taskbarListPtr != IntPtr.Zero)
        {
            try { SetOverlayIconNative(_taskbarListPtr, hwnd, IntPtr.Zero, ""); } catch (Exception) { }
        }

        if (_playingIcon != IntPtr.Zero)
        {
            DestroyIcon(_playingIcon);
            _playingIcon = IntPtr.Zero;
        }

        if (_newMessageIcon != IntPtr.Zero)
        {
            DestroyIcon(_newMessageIcon);
            _newMessageIcon = IntPtr.Zero;
        }

        if (_taskbarListPtr != IntPtr.Zero)
        {
            ReleaseComPointer(_taskbarListPtr);
            _taskbarListPtr = IntPtr.Zero;
        }
    }

    // ---- 未打包模式回退：Win32 ITaskbarList3.SetOverlayIcon + 纯 C# 原生 SDF 抗锯齿矢量角标 ----

    private static void ApplyOverlayIconFallback(IntPtr hwnd, DesiredBadge badge)
    {
        if (!EnsureTaskbarList()) return;

        IntPtr icon = badge switch
        {
            DesiredBadge.NewMessage => GetOrCreateBadgeIcon(ref _newMessageIcon, isNewMessage: true),
            DesiredBadge.Playing => GetOrCreateBadgeIcon(ref _playingIcon, isNewMessage: false),
            _ => IntPtr.Zero
        };

        string description = badge switch
        {
            DesiredBadge.NewMessage => "New message",
            DesiredBadge.Playing => "Monitoring active",
            _ => ""
        };

        try
        {
            SetOverlayIconNative(_taskbarListPtr, hwnd, icon, description);
        }
        catch (Exception ex)
        {
            Logger.Warn("ITaskbarList3.SetOverlayIcon failed", ex);
        }
    }

    private static bool EnsureTaskbarList()
    {
        if (_taskbarListPtr != IntPtr.Zero) return true;
        if (_taskbarListInitFailed) return false;

        Guid clsidTaskbarList = new("56FDF344-FD6D-11D0-958A-006097C9A090");
        Guid iidTaskbarList3 = new("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF");

        int hr = CoCreateInstance(in clsidTaskbarList, IntPtr.Zero, ClsctxInprocServer, in iidTaskbarList3, out IntPtr ptr);
        if (hr < 0 || ptr == IntPtr.Zero)
        {
            _taskbarListInitFailed = true;
            return false;
        }

        int initHr = HrInitNative(ptr);
        if (initHr < 0)
        {
            ReleaseComPointer(ptr);
            _taskbarListInitFailed = true;
            return false;
        }

        _taskbarListPtr = ptr;
        return true;
    }

    private static IntPtr GetOrCreateBadgeIcon(ref IntPtr cache, bool isNewMessage)
    {
        if (cache != IntPtr.Zero) return cache;
        cache = CreateGlyphBadgeIcon(isNewMessage);
        return cache;
    }

    /// <summary>
    /// 使用有向距离场（SDF）+ 4×4 超采样绘制 32×32 高清抗锯齿圆形任务栏角标并直接输出为 32bpp 预乘透明通道 HICON。
    /// NewMessage 使用系统强调色底 + 白色信封，Playing 使用深中性色底 + 白色播放三角，零第三方图形库依赖。
    /// </summary>
    private static unsafe IntPtr CreateGlyphBadgeIcon(bool isNewMessage)
    {
        const int size = 32;
        const int subSamples = 4;
        const float invSub = 1f / subSamples;
        const float invSampleCount = 1f / (subSamples * subSamples);

        var header = new BitmapV5Header
        {
            Size = (uint)Marshal.SizeOf<BitmapV5Header>(),
            Width = size,
            Height = -size, // 负值表示自顶向下 DIB
            Planes = 1,
            BitCount = 32,
            Compression = BiBitfields,
            RedMask = 0x00FF0000,
            GreenMask = 0x0000FF00,
            BlueMask = 0x000000FF,
            AlphaMask = 0xFF000000
        };

        IntPtr hColor = CreateDIBSection(IntPtr.Zero, in header, 0, out IntPtr bitsPtr, IntPtr.Zero, 0);
        if (hColor == IntPtr.Zero || bitsPtr == IntPtr.Zero)
        {
            if (hColor != IntPtr.Zero) DeleteObject(hColor);
            return IntPtr.Zero;
        }

        Color bg = isNewMessage ? GetAccentColor() : Color.FromArgb(248, 42, 42, 42);
        float bgR = bg.R / 255f;
        float bgG = bg.G / 255f;
        float bgB = bg.B / 255f;
        float bgA = bg.A / 255f;
        const float rimAlpha = 190f / 255f;
        const float center = size / 2f;
        const float radius = 14.5f;

        uint* pixels = (uint*)bitsPtr;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float accR = 0f, accG = 0f, accB = 0f, accA = 0f;

                for (int sy = 0; sy < subSamples; sy++)
                {
                    float py = y + (sy + 0.5f) * invSub;
                    for (int sx = 0; sx < subSamples; sx++)
                    {
                        float px = x + (sx + 0.5f) * invSub;

                        // 底圆：半径 14.5
                        float distCircle = Hypot(px - center, py - center) - radius;
                        float bgCov = Math.Clamp(0.5f - distCircle * 2f, 0f, 1f);
                        float sr = bgR * bgA * bgCov;
                        float sg = bgG * bgA * bgCov;
                        float sb = bgB * bgA * bgCov;
                        float sa = bgA * bgCov;

                        // 细浅色描边：半径 13.75，线宽 1.5
                        float distRim = MathF.Abs(Hypot(px - center, py - center) - (radius - 0.75f)) - 0.75f;
                        float rimCov = Math.Clamp(0.5f - distRim * 2f, 0f, 1f) * rimAlpha;
                        if (rimCov > 0f)
                        {
                            float inv = 1f - rimCov;
                            sr = rimCov + sr * inv;
                            sg = rimCov + sg * inv;
                            sb = rimCov + sb * inv;
                            sa = rimCov + sa * inv;
                        }

                        // 白色前景字形
                        float distGlyph = isNewMessage
                            ? SignedDistanceNewMessageGlyph(px, py)
                            : SignedDistancePlayingGlyph(px, py);
                        float glyphCov = Math.Clamp(0.5f - distGlyph * 2f, 0f, 1f);
                        if (glyphCov > 0f)
                        {
                            float inv = 1f - glyphCov;
                            sr = glyphCov + sr * inv;
                            sg = glyphCov + sg * inv;
                            sb = glyphCov + sb * inv;
                            sa = glyphCov + sa * inv;
                        }

                        accR += sr;
                        accG += sg;
                        accB += sb;
                        accA += sa;
                    }
                }

                byte outR = (byte)Math.Clamp(MathF.Round(accR * invSampleCount * 255f), 0f, 255f);
                byte outG = (byte)Math.Clamp(MathF.Round(accG * invSampleCount * 255f), 0f, 255f);
                byte outB = (byte)Math.Clamp(MathF.Round(accB * invSampleCount * 255f), 0f, 255f);
                byte outA = (byte)Math.Clamp(MathF.Round(accA * invSampleCount * 255f), 0f, 255f);
                pixels[y * size + x] = ((uint)outA << 24) | ((uint)outR << 16) | ((uint)outG << 8) | outB;
            }
        }

        IntPtr hMask = CreateBitmap(size, size, 1, 1, IntPtr.Zero);
        if (hMask == IntPtr.Zero)
        {
            DeleteObject(hColor);
            return IntPtr.Zero;
        }

        var iconInfo = new IconInfo
        {
            IsIcon = true,
            MaskBitmap = hMask,
            ColorBitmap = hColor
        };

        IntPtr hIcon = CreateIconIndirect(in iconInfo);
        DeleteObject(hColor);
        DeleteObject(hMask);
        return hIcon;
    }

    /// <summary>信封外框（8.5,10.5 - 23.5,21.5，圆角 1.8，线宽 2.1）+ 信封折线（圆头圆角）的统一 SDF。</summary>
    private static float SignedDistanceNewMessageGlyph(float px, float py)
    {
        const float halfStroke = 1.05f;
        // 圆角矩形外框中心 (16, 16)，半宽高 (7.5, 5.5)，减去圆角 1.8 => (5.7, 3.7)
        float dx = MathF.Abs(px - 16f) - 5.7f;
        float dy = MathF.Abs(py - 16f) - 3.7f;
        float boxDist = Hypot(MathF.Max(dx, 0f), MathF.Max(dy, 0f)) + MathF.Min(MathF.Max(dx, dy), 0f) - 1.8f;
        float boxStroke = MathF.Abs(boxDist) - halfStroke;

        // 信封 V 形折线：(9.2, 11.4) -> (16.0, 16.8) -> (22.8, 11.4)
        float leftFlap = DistanceToSegment(px, py, 9.2f, 11.4f, 16.0f, 16.8f) - halfStroke;
        float rightFlap = DistanceToSegment(px, py, 16.0f, 16.8f, 22.8f, 11.4f) - halfStroke;

        return MathF.Min(boxStroke, MathF.Min(leftFlap, rightFlap));
    }

    /// <summary>播放三角（12.2,9.6 - 23.0,16.0 - 12.2,22.4）的精确 SDF。</summary>
    private static float SignedDistancePlayingGlyph(float px, float py)
    {
        const float ax = 12.2f, ay = 9.6f;
        const float bx = 23.0f, by = 16.0f;
        const float cx = 12.2f, cy = 22.4f;

        float d1 = DistanceToSegment(px, py, ax, ay, bx, by);
        float d2 = DistanceToSegment(px, py, bx, by, cx, cy);
        float d3 = DistanceToSegment(px, py, cx, cy, ax, ay);
        float dist = MathF.Min(d1, MathF.Min(d2, d3));

        // 顺时针顶点叉积判内（屏幕坐标系 Y 向下，A->B->C 为顺时针）
        float c1 = (bx - ax) * (py - ay) - (by - ay) * (px - ax);
        float c2 = (cx - bx) * (py - by) - (cy - by) * (px - bx);
        float c3 = (ax - cx) * (py - cy) - (ay - cy) * (px - cx);
        bool inside = c1 >= 0f && c2 >= 0f && c3 >= 0f;
        return inside ? -dist : dist;
    }

    private static float DistanceToSegment(float px, float py, float ax, float ay, float bx, float by)
    {
        float abx = bx - ax;
        float aby = by - ay;
        float lenSq = abx * abx + aby * aby;
        float t = lenSq > 0f ? Math.Clamp(((px - ax) * abx + (py - ay) * aby) / lenSq, 0f, 1f) : 0f;
        return Hypot(px - (ax + abx * t), py - (ay + aby * t));
    }

    private static float Hypot(float x, float y) => MathF.Sqrt(x * x + y * y);

    private static Color GetAccentColor()
    {
        try
        {
            Color accent = new UISettings().GetColorValue(UIColorType.Accent);
            return Color.FromArgb(255, accent.R, accent.G, accent.B);
        }
        catch (Exception)
        {
            return Color.FromArgb(255, 0, 120, 212);
        }
    }

    // ---- Native AOT 安全的 COM 虚表调用与 Win32 P/Invoke ----

    private const uint ClsctxInprocServer = 0x1;
    private const uint BiBitfields = 3;
    private const int AppModelErrorNoPackage = 15700;

    private static bool CheckHasPackageIdentity()
    {
        try
        {
            uint length = 0;
            int result = GetCurrentPackageFullName(ref length, IntPtr.Zero);
            return result != AppModelErrorNoPackage;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static unsafe int HrInitNative(IntPtr taskbarListPtr)
    {
        IntPtr* vtable = *(IntPtr**)taskbarListPtr;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, int>)vtable[3];
        return fn(taskbarListPtr);
    }

    private static unsafe int SetOverlayIconNative(IntPtr taskbarListPtr, IntPtr hwnd, IntPtr hIcon, string description)
    {
        IntPtr* vtable = *(IntPtr**)taskbarListPtr;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, char*, int>)vtable[18];
        fixed (char* descPtr = description)
        {
            return fn(taskbarListPtr, hwnd, hIcon, descPtr);
        }
    }

    private static unsafe void ReleaseComPointer(IntPtr comPtr)
    {
        IntPtr* vtable = *(IntPtr**)comPtr;
        var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)vtable[2];
        release(comPtr);
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, IntPtr packageFullName);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(
        in Guid rclsid,
        IntPtr pUnkOuter,
        uint dwClsContext,
        in Guid riid,
        out IntPtr ppv);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr CreateIconIndirect(in IconInfo piconinfo);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern IntPtr CreateDIBSection(
        IntPtr hdc,
        in BitmapV5Header pbmi,
        uint usage,
        out IntPtr ppvBits,
        IntPtr hSection,
        uint offset);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, IntPtr lpBits);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr ho);

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool IsIcon;
        public int HotSpotX;
        public int HotSpotY;
        public IntPtr MaskBitmap;
        public IntPtr ColorBitmap;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapV5Header
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
        public uint RedMask;
        public uint GreenMask;
        public uint BlueMask;
        public uint AlphaMask;
        public uint CsType;
        public int EndPointRedX, EndPointRedY, EndPointRedZ;
        public int EndPointGreenX, EndPointGreenY, EndPointGreenZ;
        public int EndPointBlueX, EndPointBlueY, EndPointBlueZ;
        public uint GammaRed;
        public uint GammaGreen;
        public uint GammaBlue;
        public uint Intent;
        public uint ProfileData;
        public uint ProfileSize;
        public uint Reserved;
    }
}
