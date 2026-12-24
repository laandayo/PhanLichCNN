using System.Runtime.InteropServices;
using System.Text;

namespace PhanLich.Settings;

/// <summary>
/// Encrypts / decrypts local secrets (such as SQL Server password) scoped to the current Windows user
/// via DPAPI (crypt32.dll) with zero external NuGet dependencies.
/// </summary>
public static class LocalSecretProtector
{
    private const string DpapiPrefix = "DPAPI:";
    private const uint CryptProtectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public static string Protect(string? plainText)
    {
        if (string.IsNullOrEmpty(plainText) || !OperatingSystem.IsWindows())
            return string.Empty;

        var rawBytes = Encoding.UTF8.GetBytes(plainText);
        var inPtr = IntPtr.Zero;
        var outBlob = new DataBlob();

        try
        {
            inPtr = Marshal.AllocHGlobal(rawBytes.Length);
            Marshal.Copy(rawBytes, 0, inPtr, rawBytes.Length);
            var inBlob = new DataBlob { cbData = rawBytes.Length, pbData = inPtr };

            if (!CryptProtectData(ref inBlob, "PhanLichSqlPassword", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
                return string.Empty;

            if (outBlob.pbData == IntPtr.Zero || outBlob.cbData <= 0)
                return string.Empty;

            var cipherBytes = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, cipherBytes, 0, outBlob.cbData);
            return DpapiPrefix + Convert.ToBase64String(cipherBytes);
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            Array.Clear(rawBytes, 0, rawBytes.Length);
            if (inPtr != IntPtr.Zero) Marshal.FreeHGlobal(inPtr);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    public static string Unprotect(string? protectedText)
    {
        if (string.IsNullOrWhiteSpace(protectedText) ||
            !protectedText.StartsWith(DpapiPrefix, StringComparison.Ordinal) ||
            !OperatingSystem.IsWindows())
        {
            return string.Empty;
        }

        byte[] cipherBytes;
        try
        {
            cipherBytes = Convert.FromBase64String(protectedText[DpapiPrefix.Length..]);
        }
        catch (FormatException)
        {
            return string.Empty;
        }

        if (cipherBytes.Length == 0)
            return string.Empty;

        var inPtr = IntPtr.Zero;
        var outBlob = new DataBlob();

        try
        {
            inPtr = Marshal.AllocHGlobal(cipherBytes.Length);
            Marshal.Copy(cipherBytes, 0, inPtr, cipherBytes.Length);
            var inBlob = new DataBlob { cbData = cipherBytes.Length, pbData = inPtr };

            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
                return string.Empty;

            if (outBlob.pbData == IntPtr.Zero || outBlob.cbData <= 0)
                return string.Empty;

            var plainBytes = new byte[outBlob.cbData];
            try
            {
                Marshal.Copy(outBlob.pbData, plainBytes, 0, outBlob.cbData);
                return Encoding.UTF8.GetString(plainBytes);
            }
            finally
            {
                Array.Clear(plainBytes, 0, plainBytes.Length);
            }
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            if (inPtr != IntPtr.Zero) Marshal.FreeHGlobal(inPtr);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }
}
