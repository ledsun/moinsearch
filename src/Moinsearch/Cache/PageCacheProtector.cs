using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Moinsearch.Cache;

internal interface IPageCacheProtector
{
    byte[] Protect(byte[] plaintext);

    byte[] Unprotect(byte[] protectedData);
}

internal sealed class DpapiPageCacheProtector : IPageCacheProtector
{
    // CRYPTPROTECT_LOCAL_MACHINE is intentionally omitted so only the current user can decrypt the cache.
    private const uint CryptProtectUiForbidden = 0x1;

    public byte[] Protect(byte[] plaintext) => Transform(plaintext, protect: true);

    public byte[] Unprotect(byte[] protectedData) => Transform(protectedData, protect: false);

    private static byte[] Transform(byte[] input, bool protect)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows DPAPIはWindowsでのみ使用できます。");
        }

        if (input.Length == 0)
        {
            throw new ArgumentException("保護するデータが空です。", nameof(input));
        }

        var inputPointer = Marshal.AllocHGlobal(input.Length);
        var inputBlob = new DataBlob
        {
            Size = checked((uint)input.Length),
            Data = inputPointer,
        };
        DataBlob outputBlob = default;

        try
        {
            Marshal.Copy(input, 0, inputPointer, input.Length);
            var succeeded = protect
                ? CryptProtectData(
                    ref inputBlob,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out outputBlob)
                : CryptUnprotectData(
                    ref inputBlob,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out outputBlob);

            if (!succeeded)
            {
                var error = Marshal.GetLastPInvokeError();
                var operation = protect ? "暗号化" : "復号";
                throw new CryptographicException(
                    $"DPAPIでキャッシュデータを{operation}できませんでした。",
                    new Win32Exception(error));
            }

            if (outputBlob.Size > int.MaxValue || (outputBlob.Size > 0 && outputBlob.Data == IntPtr.Zero))
            {
                throw new CryptographicException("DPAPIの応答形式が不正です。");
            }

            var output = new byte[checked((int)outputBlob.Size)];
            if (output.Length > 0)
            {
                Marshal.Copy(outputBlob.Data, output, 0, output.Length);
            }

            return output;
        }
        finally
        {
            if (outputBlob.Data != IntPtr.Zero)
            {
                LocalFree(outputBlob.Data);
            }

            Marshal.FreeHGlobal(inputPointer);
        }
    }

    [DllImport("Crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn,
        IntPtr description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        uint flags,
        out DataBlob dataOut);

    [DllImport("Crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn,
        IntPtr description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        uint flags,
        out DataBlob dataOut);

    [DllImport("Kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public uint Size;
        public IntPtr Data;
    }
}
