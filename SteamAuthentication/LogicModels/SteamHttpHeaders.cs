using System.Net;

namespace SteamAuthentication.LogicModels;

internal static class SteamHttpHeaders
{
    public const string MobileUserAgent =
        "Mozilla/5.0 (Linux; U; Android 9; en-us; Valve Steam App Version/3) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/44.0.2403.133 Mobile Safari/537.36";

    public const string AcceptEncoding = "gzip, deflate, br";

    public const DecompressionMethods SupportedDecompressionMethods =
        DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli;
}
