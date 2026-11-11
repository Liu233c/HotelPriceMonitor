using Microsoft.Windows.Widgets.Providers;
using System;
using System.Runtime.InteropServices;
using WinRT;

namespace ctripHotelMonitor.Widgets;

internal static class WidgetServer
{
    private const string ProviderClassId = "03e1e6aa-d1f8-45d0-b4a0-7fea03dfe41e";

    [DllImport("ole32.dll")]
    private static extern int CoRegisterClassObject(
        [MarshalAs(UnmanagedType.LPStruct)] Guid rclsid,
        IntPtr pUnk,
        uint dwClsContext,
        uint flags,
        out uint lpdwRegister);

    [DllImport("ole32.dll")]
    private static extern int CoRevokeClassObject(uint dwRegister);

    public static void Run()
    {
        ComWrappersSupport.InitializeComWrappers();
        Guid classId = Guid.Parse(ProviderClassId);
        var factory = new WidgetProviderFactory<WidgetProvider>();
        IntPtr factoryPtr = Marshal.GetIUnknownForObject(factory);
        Marshal.ThrowExceptionForHR(CoRegisterClassObject(classId, factoryPtr, 0x4, 0x1, out uint cookie));

        try
        {
            WidgetProvider.GetEmptyEvent().WaitOne();
        }
        finally
        {
            CoRevokeClassObject(cookie);
            Marshal.Release(factoryPtr);
            GC.KeepAlive(factory);
        }
    }
}

internal static class ComGuids
{
    public const string IClassFactory = "00000001-0000-0000-C000-000000000046";
}

[ComImport, ComVisible(false), InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
 Guid(ComGuids.IClassFactory)]
internal interface IClassFactory
{
    [PreserveSig]
    int CreateInstance(IntPtr pUnkOuter, ref Guid riid, out IntPtr ppvObject);

    [PreserveSig]
    int LockServer(bool fLock);
}

[ComVisible(true)]
internal sealed class WidgetProviderFactory<T> : IClassFactory
    where T : IWidgetProvider, new()
{
    public int CreateInstance(IntPtr pUnkOuter, ref Guid riid, out IntPtr ppvObject)
    {
        ppvObject = IntPtr.Zero;
        if (pUnkOuter != IntPtr.Zero) return ClassNoAggregation;

        IntPtr provider = IntPtr.Zero;
        try
        {
            provider = MarshalInspectable<IWidgetProvider>.FromManaged(new T());
            return Marshal.QueryInterface(provider, in riid, out ppvObject);
        }
        catch (Exception exception)
        {
            return Marshal.GetHRForException(exception);
        }
        finally
        {
            if (provider != IntPtr.Zero) Marshal.Release(provider);
        }
    }

    int IClassFactory.LockServer(bool fLock) => 0;

    private const int ClassNoAggregation = -2147221232;
}
