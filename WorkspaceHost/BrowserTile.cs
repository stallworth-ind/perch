using System.IO;

namespace WorkspaceHost;

public sealed class BrowserTile
{
    public string Url { get; set; } = "about:blank";
    public double Zoom { get; set; } = 1;

    public static bool IsWebAddress(string? value) => value == "about:blank" ||
        (Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
         (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) && !string.IsNullOrEmpty(uri.Host));

    public static string AddressOrSearch(string text)
    {
        text = text.Trim();
        if (IsWebAddress(text)) return text;
        if (!text.Any(char.IsWhiteSpace) && (text.Contains('.') || text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)) &&
            !text.Contains("://") && IsWebAddress("https://" + text)) return "https://" + text;
        if (text.Contains("://") || text.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || text.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Enter an http or https address, or search text.");
        return "https://www.bing.com/search?q=" + Uri.EscapeDataString(text);
    }

    public void Validate()
    {
        if (!IsWebAddress(Url) || !double.IsFinite(Zoom) || Zoom is < 0.25 or > 3)
            throw new InvalidDataException("Invalid browser address or zoom (25-300%).");
    }
}
