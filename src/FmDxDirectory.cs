// Directory contract used by the official FM-DX Server Map:
// https://github.com/NoobishSVK/fm-dx-servermap/blob/f03f421e7dbc430fdd2111750da8585da5e5a5e6/maps.js
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

internal static class FmDxDirectory
{
    public const string DirectoryUrl = "https://servers.fmdx.org/api/";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1024 * 1024 };

    public static async Task<ReceiverEntry[]> FetchAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, DirectoryUrl);
        request.Headers.UserAgent.ParseAdd("UndercroftReceiver/1.1");
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        return Read(bytes);
    }

    internal static ReceiverEntry[] Read(ReadOnlyMemory<byte> data)
    {
        using var doc = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 16 });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("dataset", out var rows) ||
            rows.ValueKind != JsonValueKind.Array)
            throw new IOException("FM-DX directory did not return its receiver list.");
        var entries = new Dictionary<string, ReceiverEntry>(StringComparer.Ordinal);
        foreach (var row in rows.EnumerateArray().Take(1500))
        {
            // FM-DX defines 0 unreachable, 1 public-tunable, 2 locked.
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("status", out var status) ||
                status.ValueKind != JsonValueKind.Number || !status.TryGetInt32(out var value) || value != 1)
                continue;
            var address = FmDxWire.Field(row, "url", 256);
            if (!Discovery.Validate(address, out var uri) || uri.IsLoopback || uri.Query.Length != 0 ||
                uri.Fragment.Length != 0 || !IsPublicHost(uri.IdnHost)) continue;
            var name = FmDxWire.Field(row, "name", 125);
            if (name.Length == 0) continue;
            var city = FmDxWire.Field(row, "city", 64);
            var country = FmDxWire.Field(row, "countryName", 64);
            if (country.Length == 0) country = FmDxWire.Field(row, "country", 8).ToUpperInvariant();
            var place = string.Join(", ", new[] { city, country }.Where(v => v.Length != 0));
            var url = uri.AbsoluteUri.TrimEnd('/');
            double? lat = null, lon = null;
            if (row.TryGetProperty("coords", out var coords) && coords.ValueKind == JsonValueKind.Array &&
                coords.GetArrayLength() == 2 &&
                double.TryParse(coords[0].ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var a) &&
                double.TryParse(coords[1].ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var b) &&
                a is >= -90 and <= 90 && b is >= -180 and <= 180)
            { lat = a; lon = b; }
            entries.TryAdd(url, new ReceiverEntry(name, url, "FM-DX", place, lat, lon));
        }
        return entries.Values.ToArray();
    }

    private static bool IsPublicHost(string host)
    {
        if (!IPAddress.TryParse(host, out var ip))
        {
            var name = host.TrimEnd('.');
            return name.Contains('.') && !name.EndsWith(".local", StringComparison.OrdinalIgnoreCase) &&
                !name.EndsWith(".internal", StringComparison.OrdinalIgnoreCase) &&
                !name.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
        }
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            return (ip.GetAddressBytes()[0] & 0xe0) == 0x20 && !IPAddress.IsLoopback(ip);
        var b = ip.GetAddressBytes();
        return b[0] is > 0 and < 224 and not (10 or 127) &&
            !(b[0] == 169 && b[1] == 254) && !(b[0] == 172 && b[1] is >= 16 and <= 31) &&
            !(b[0] == 192 && b[1] == 168) && !(b[0] == 100 && b[1] is >= 64 and <= 127);
    }
}
