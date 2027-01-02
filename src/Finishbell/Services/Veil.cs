using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Finishbell.Services;

/// <summary>
/// What the phone page and this PC say to each other, hidden and signed. A page opened over plain HTTP gets no cryptography from the browser, so this is built from
/// HMAC-SHA256 alone, which a page can carry along: a keystream for hiding, and a tag over everything for signing (encrypt, then sign). The secret comes with the
/// code the phone scans, in the part of the address that browsers never send. Each visit gets keys of its own, and each message a number that counts once.
/// </summary>
sealed class Veil
{
    public const int Tag = 16; readonly byte[] _hide, _sign, _hideBack, _signBack; ulong _top, _seen; readonly Lock _lock = new();
    public Veil(byte[] secret, byte[] a, byte[] b)
    {
        var k = HMACSHA256.HashData(secret, (byte[])[.. "finishbell phone 1"u8, .. a, .. b]); byte[] Key(string n) => HMACSHA256.HashData(k, Encoding.ASCII.GetBytes(n)); _hide = Key("to pc hide"); _sign = Key("to pc sign"); _hideBack = Key("to phone hide"); _signBack = Key("to phone sign");
    }
    static void Stream(byte[] key, ulong n, Span<byte> data)
    {
        Span<byte> at = stackalloc byte[12], pad = stackalloc byte[32]; BinaryPrimitives.WriteUInt64BigEndian(at, n); for (int i = 0; i < data.Length; i += 32) { BinaryPrimitives.WriteUInt32BigEndian(at[8..], (uint)(i / 32)); HMACSHA256.HashData(key, at, pad); var part = data[i..Math.Min(data.Length, i + 32)]; for (int j = 0; j < part.Length; j++) part[j] ^= pad[j]; }
    }
    static byte[] Sign(byte[] key, ulong n, ReadOnlySpan<byte> data) { using var h = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key); Span<byte> at = stackalloc byte[8]; BinaryPrimitives.WriteUInt64BigEndian(at, n); h.AppendData(at); h.AppendData(data); return h.GetHashAndReset()[..Tag]; }

    static byte[] Close(byte[] hide, byte[] sign, ulong n, byte[] text) { var b = new byte[text.Length + Tag]; text.CopyTo(b, 0); Stream(hide, n, b.AsSpan(0, text.Length)); Sign(sign, n, b.AsSpan(0, text.Length)).CopyTo(b, text.Length); return b; }
    static byte[]? Open(byte[] hide, byte[] sign, ulong n, ReadOnlySpan<byte> b) { if (b.Length < Tag || !CryptographicOperations.FixedTimeEquals(Sign(sign, n, b[..^Tag]), b[^Tag..])) return null; var t = b[..^Tag].ToArray(); Stream(hide, n, t); return t; }

    /// <summary>A message from the phone: its number, the hidden text, the tag. Null if it was not written with our keys, or was here before.</summary>
    public (ulong N, byte[] Text)? Read(ReadOnlySpan<byte> b)
    {
        if (b.Length < 8 + Tag) return null; ulong n = BinaryPrimitives.ReadUInt64BigEndian(b); if (Open(_hide, _sign, n, b[8..]) is not { } t) return null;
        lock (_lock) { if (n == 0) return null; if (n > _top) { ulong by = n - _top; _seen = by >= 64 ? 0 : _seen << (int)by; _seen |= 1; _top = n; } else { ulong back = _top - n; if (back >= 64 || (_seen >> (int)back & 1) != 0) return null; _seen |= 1ul << (int)back; } } return (n, t);
    }
    public byte[] Answer(ulong n, byte[] text) => Close(_hideBack, _signBack, n, text);
    // The other side, for a second PC that follows this one.
    public byte[] Write(ulong n, byte[] text) { var b = new byte[8]; BinaryPrimitives.WriteUInt64BigEndian(b, n); return [.. b, .. Close(_hide, _sign, n, text)]; }
    public byte[]? ReadAnswer(ulong n, ReadOnlySpan<byte> b) => Open(_hideBack, _signBack, n, b);

    /// <summary>Shows that whoever opens a visit has the secret, without saying it.</summary>
    public static string Proof(byte[] secret, string a) => Convert.ToHexString(HMACSHA256.HashData(secret, Encoding.ASCII.GetBytes("hello " + a)))[..32].ToLowerInvariant();
}
