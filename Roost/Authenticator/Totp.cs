using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace Roost.Authenticator;

public sealed class TotpAccount
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Issuer { get; set; } = "";
    public string Name { get; set; } = "";
    public byte[] Secret { get; set; } = Array.Empty<byte>();
    public string Algorithm { get; set; } = "SHA1";
    public int Digits { get; set; } = 6;
    public int Period { get; set; } = 30;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Length > 80 || string.IsNullOrWhiteSpace(Name) || Name.Length > 200 ||
            Issuer is null || Issuer.Length > 200 || Secret is null || Secret.Length is < 10 or > 128 ||
            Algorithm is not ("SHA1" or "SHA256" or "SHA512") || Digits is not (6 or 8) || Period is < 15 or > 120)
            throw new InvalidDataException("Invalid TOTP account. Use a name, a Base32 secret, SHA1/SHA256/SHA512, 6 or 8 digits, and a 15–120 second period.");
    }
}

public static class Totp
{
    public static byte[] DecodeBase32(string value)
    {
        string text = new(value.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (text.Length > 256) throw new InvalidDataException("Setup key is too long.");
        int padding = text.IndexOf('=');
        if (padding >= 0)
        {
            if (text[padding..].Any(c => c != '=') || text.Length % 8 != 0 || text.Length - padding != (8 - padding % 8) % 8)
                throw new InvalidDataException("Invalid Base32 setup key padding.");
            text = text[..padding];
        }
        if (text.Length % 8 is 1 or 3 or 6) throw new InvalidDataException("Invalid Base32 setup key length.");
        var bytes = new List<byte>(); int bits = 0, buffer = 0;
        foreach (char character in text.ToUpperInvariant())
        {
            int digit = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(character);
            if (digit < 0) throw new InvalidDataException("Setup key must contain Base32 letters A–Z and digits 2–7.");
            buffer = (buffer << 5) | digit; bits += 5;
            if (bits >= 8) { bits -= 8; bytes.Add((byte)(buffer >> bits)); buffer &= (1 << bits) - 1; }
        }
        if (buffer != 0 || bytes.Count < 10) throw new InvalidDataException("Invalid or too-short Base32 setup key.");
        return bytes.ToArray();
    }

    public static TotpAccount ParseUri(string text)
    {
        if (text.Length > 8192 || !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != "otpauth" || uri.Host != "totp")
            throw new InvalidDataException("Use a single otpauth://totp account URI. HOTP and provider migration QR formats are not supported.");
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = item.Split('=', 2);
            if (pair.Length != 2 || !values.TryAdd(Uri.UnescapeDataString(pair[0]), Uri.UnescapeDataString(pair[1])))
                throw new InvalidDataException("Invalid or duplicate account URI parameters.");
        }
        string label = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        int colon = label.IndexOf(':');
        int digits = ParseNumber("digits", 6), period = ParseNumber("period", 30);
        var account = new TotpAccount
        {
            Issuer = values.GetValueOrDefault("issuer") ?? (colon >= 0 ? label[..colon] : ""),
            Name = colon >= 0 ? label[(colon + 1)..].Trim() : label,
            Secret = DecodeBase32(values.GetValueOrDefault("secret") ?? ""),
            Algorithm = (values.GetValueOrDefault("algorithm") ?? "SHA1").ToUpperInvariant(),
            Digits = digits, Period = period
        };
        try { account.Validate(); return account; }
        catch { CryptographicOperations.ZeroMemory(account.Secret); throw; }
        int ParseNumber(string key, int fallback) => !values.ContainsKey(key) ? fallback :
            int.TryParse(values[key], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : throw new InvalidDataException("Invalid TOTP numeric parameter.");
    }

    public static string Code(TotpAccount account, long unixSeconds)
    {
        account.Validate();
        if (unixSeconds < 0) throw new ArgumentOutOfRangeException(nameof(unixSeconds));
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, unixSeconds / account.Period);
        byte[] hash = account.Algorithm switch
        {
            "SHA256" => HMACSHA256.HashData(account.Secret, counter),
            "SHA512" => HMACSHA512.HashData(account.Secret, counter),
            _ => HMACSHA1.HashData(account.Secret, counter)
        };
        try
        {
            int offset = hash[^1] & 15;
            uint number = BinaryPrimitives.ReadUInt32BigEndian(hash.AsSpan(offset, 4)) & 0x7fffffff;
            return (number % (account.Digits == 8 ? 100000000u : 1000000u)).ToString(new string('0', account.Digits), CultureInfo.InvariantCulture);
        }
        finally { CryptographicOperations.ZeroMemory(hash); }
    }
}
