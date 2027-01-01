using System.Runtime.InteropServices;

namespace Finishbell.Services;

/// <summary>Files only this Windows account can read, for what should not lie around as plain text.</summary>
static class Sealed
{
    [StructLayout(LayoutKind.Sequential)] struct BLOB { public int Size; public nint Data; }
    public static byte[] Close(byte[] b) => Do(b, true); public static byte[] Open(byte[] b) => Do(b, false);
    static byte[] Do(byte[] b, bool on)
    {
        nint p = Marshal.AllocHGlobal(b.Length); Marshal.Copy(b, 0, p, b.Length); var i = new BLOB { Size = b.Length, Data = p };
        try { if (!(on ? CryptProtectData(ref i, null, 0, 0, 0, 1, out var o) : CryptUnprotectData(ref i, 0, 0, 0, 0, 1, out o))) throw new InvalidDataException("the file belongs to another account"); var r = new byte[o.Size]; Marshal.Copy(o.Data, r, 0, r.Length); Awake.LocalFree(o.Data); return r; } finally { Marshal.FreeHGlobal(p); }
    }
    [DllImport("crypt32.dll", CharSet = CharSet.Unicode)] static extern bool CryptProtectData(ref BLOB i, string? name, nint e, nint r, nint p, uint f, out BLOB o);
    [DllImport("crypt32.dll")] static extern bool CryptUnprotectData(ref BLOB i, nint name, nint e, nint r, nint p, uint f, out BLOB o);
}
