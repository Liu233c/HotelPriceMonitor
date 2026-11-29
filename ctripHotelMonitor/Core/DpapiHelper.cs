using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace ctripHotelMonitor.Core;

/// <summary>
/// Windows DPAPI（CurrentUser 范围）加解密公共工具，供 Cookie 会话与代理密码共用。
/// 不弹窗（CRYPTPROTECT_UI_FORBIDDEN），支持可选附加熵值。
/// </summary>
internal static class DpapiHelper
{
    private const uint CryptProtectUiForbidden = 0x1;

    public static byte[] Protect(byte[] data, byte[]? entropy = null) =>
        Transform(data, protect: true, entropy);

    public static byte[] Unprotect(byte[] data, byte[]? entropy = null) =>
        Transform(data, protect: false, entropy);

    public static string ProtectString(string plain, byte[]? entropy = null)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(plain);
            return Convert.ToBase64String(Protect(bytes, entropy));
        }
        catch (Exception)
        {
            return "";
        }
    }

    public static string UnprotectString(string? protectedText, byte[]? entropy = null)
    {
        if (string.IsNullOrEmpty(protectedText)) return "";
        try
        {
            byte[] bytes = Convert.FromBase64String(protectedText);
            return Encoding.UTF8.GetString(Unprotect(bytes, entropy));
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static byte[] Transform(byte[] data, bool protect, byte[]? entropyValue)
    {
        var input = AllocBlob(data);
        var entropy = entropyValue is { Length: > 0 } ? AllocBlob(entropyValue) : default;

        try
        {
            bool success = protect
                ? CryptProtectData(ref input, null, ref entropy, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out DataBlob output)
                : CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output);

            if (!success)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            try
            {
                var result = new byte[output.Size];
                if (output.Size > 0)
                    Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally
            {
                if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            }
        }
        finally
        {
            FreeBlob(input);
            FreeBlob(entropy);
        }
    }

    private static DataBlob AllocBlob(byte[] bytes)
    {
        if (bytes.Length == 0) return default;

        IntPtr pointer = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, pointer, bytes.Length);
        return new DataBlob { Size = bytes.Length, Data = pointer };
    }

    private static void FreeBlob(DataBlob blob)
    {
        if (blob.Data != IntPtr.Zero)
            Marshal.FreeHGlobal(blob.Data);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob input, string? description, ref DataBlob entropy,
        IntPtr reserved, IntPtr prompt, uint flags, out DataBlob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob input, IntPtr description, ref DataBlob entropy,
        IntPtr reserved, IntPtr prompt, uint flags, out DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
