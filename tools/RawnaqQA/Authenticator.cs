using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace RawnaqQA;

internal static class Authenticator
{
    // Same synthetic TOTP calculation as SessionBrowserTests.AuthenticatorCode.
    public static string TestCode(string secret)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var key = new List<byte>();
        var bits = 0;
        var value = 0;
        foreach (var character in secret)
        {
            value = (value << 5) | alphabet.IndexOf(character);
            bits += 5;
            if (bits < 8) continue;
            bits -= 8;
            key.Add((byte)(value >> bits));
        }

        Span<byte> step = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(step, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        var hashed = HMACSHA1.HashData(key.ToArray(), step);
        var offset = hashed[^1] & 15;
        var code = (BinaryPrimitives.ReadInt32BigEndian(hashed.AsSpan(offset, 4)) & int.MaxValue) % 1_000_000;
        return code.ToString("D6", CultureInfo.InvariantCulture);
    }
}
