using System.Runtime.InteropServices;

namespace Warnet.Contracts;

// Windows DPAPI (CryptProtectData): encrypts a secret so only this Windows user (or this computer) can read it back.
// Used for the Midtrans key on the cashier PC and the pairing key on customer PCs. Another computer cannot decrypt it.
public static class Dpapi
{
    public static string Protect(string plain, bool machine) =>
        Convert.ToBase64String(Run(System.Text.Encoding.UTF8.GetBytes(plain), machine, protect: true));

    // null when it cannot be decrypted (another computer / user, damaged).
    public static string? Unprotect(string? protectedBase64, bool machine)
    {
        if (string.IsNullOrEmpty(protectedBase64)) return null;
        try { return System.Text.Encoding.UTF8.GetString(Run(Convert.FromBase64String(protectedBase64), machine, protect: false)); }
        catch (Exception ex) when (ex is FormatException or System.ComponentModel.Win32Exception) { return null; }
    }

    private const int UiForbidden = 0x1, LocalMachine = 0x4;

    private static byte[] Run(byte[] input, bool machine, bool protect)
    {
        var inBlob = new Blob { Size = input.Length, Data = Marshal.AllocHGlobal(input.Length) };
        var outBlob = new Blob();
        try
        {
            Marshal.Copy(input, 0, inBlob.Data, input.Length);
            var flags = UiForbidden | (machine ? LocalMachine : 0);
            var ok = protect
                ? CryptProtectData(ref inBlob, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, flags, ref outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, flags, ref outBlob);
            if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            var result = new byte[outBlob.Size];
            Marshal.Copy(outBlob.Data, result, 0, outBlob.Size);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(inBlob.Data);
            if (outBlob.Data != IntPtr.Zero) LocalFree(outBlob.Data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Blob dataIn, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref Blob dataIn, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);
}
