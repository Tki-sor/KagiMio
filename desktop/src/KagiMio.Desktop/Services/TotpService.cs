using System.Security.Cryptography;

namespace KagiMio.Desktop.Services;

public sealed record TotpSnapshot(string Code, int RemainingSeconds, bool IsExpiringSoon);

/// <summary>
/// RFC 6238 TOTP generator (HMAC-SHA1, 30-second window, 6 digits).
/// </summary>
public sealed class TotpService
{
    public const int PeriodSeconds = 30;
    public const int ExpiringSoonThresholdSeconds = 5;

    public TotpSnapshot Compute(string? base32Secret, DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? DateTimeOffset.UtcNow;
        long unixSeconds = now.ToUnixTimeSeconds();
        int elapsed = (int)(unixSeconds % PeriodSeconds);
        int remaining = PeriodSeconds - elapsed;
        bool expiringSoon = remaining <= ExpiringSoonThresholdSeconds;

        if (string.IsNullOrWhiteSpace(base32Secret))
        {
            return new TotpSnapshot("------", remaining, expiringSoon);
        }

        byte[] key = DecodeBase32(base32Secret);
        if (key.Length == 0)
        {
            return new TotpSnapshot("------", remaining, expiringSoon);
        }

        try
        {
            long counter = unixSeconds / PeriodSeconds;
            Span<byte> counterBytes = stackalloc byte[8];
            for (int i = 7; i >= 0; i--)
            {
                counterBytes[i] = (byte)(counter & 0xFF);
                counter >>= 8;
            }

            Span<byte> hash = stackalloc byte[20];
            HMACSHA1.HashData(key, counterBytes, hash);
            int offset = hash[19] & 0x0F;
            int binary =
                ((hash[offset] & 0x7F) << 24)
                | (hash[offset + 1] << 16)
                | (hash[offset + 2] << 8)
                | hash[offset + 3];
            int otp = binary % 1_000_000;
            return new TotpSnapshot(otp.ToString("D6"), remaining, expiringSoon);
        }
        finally
        {
            Array.Clear(key, 0, key.Length);
        }
    }

    private static byte[] DecodeBase32(string input)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var cleaned = input
            .Trim()
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .TrimEnd('=')
            .ToUpperInvariant();

        if (cleaned.Length == 0)
        {
            return [];
        }

        var output = new List<byte>(cleaned.Length * 5 / 8);
        int buffer = 0;
        int bitsLeft = 0;

        foreach (char c in cleaned)
        {
            int val = alphabet.IndexOf(c);
            if (val < 0)
            {
                return [];
            }

            buffer = (buffer << 5) | val;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                output.Add((byte)((buffer >> bitsLeft) & 0xFF));
            }
        }

        return output.ToArray();
    }
}
