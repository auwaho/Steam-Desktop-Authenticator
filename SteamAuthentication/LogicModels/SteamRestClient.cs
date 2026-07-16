using System.Net;
using System.Threading.RateLimiting;
using RestSharp;
using SteamAuthentication.Exceptions;

namespace SteamAuthentication.LogicModels;

public class SteamRestClient
{
    private readonly RestClient _restClient;

    private RateLimiter? _rateLimiter; 
    
    public IWebProxy? Proxy { get; }
    
    // ReSharper disable once MemberCanBeProtected.Global
    public SteamRestClient(IWebProxy? proxy)
    {
        _restClient = new RestClient(
            new RestClientOptions
            {
                Proxy = proxy,
                FollowRedirects = true,
                AutomaticDecompression =
                    DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            });

        Proxy = proxy;
    }

    public SteamRestClient(HttpClient httpClient)
    {
        _restClient = new RestClient(httpClient);
    }

    public void SetRateLimiter(RateLimiter? rateLimiter) => _rateLimiter = rateLimiter;

    public async Task<RestResponse> ExecuteAsync(RestRequest request, CancellationToken ct)
    {
        if (_rateLimiter == null)
        {
            var response = await _restClient.ExecuteAsync(request,ct);

            return response;
        }

        using var lease = await _rateLimiter.AcquireAsync(1, ct);
        
        if (lease.IsAcquired)
        {
            var response = await _restClient.ExecuteAsync(request, ct);

            return response;
        }

        throw new RateLimiterException();
    }

    public async Task<RestResponse> ExecuteGetRequestAsync(string url, CookieContainer cookies,
        IEnumerable<(string name, string value)>? headers, string referer,
        CancellationToken cancellationToken = default)
    {
        var request = new RestRequest(url)
        {
            CookieContainer = cookies,
        };

        AddHeadersToRequest(request, referer);

        if (headers != null)
            foreach (var (name, value) in headers)
                request.AddHeader(name, value);

        var response = await ExecuteAsync(request, cancellationToken);

        return response;
    }

    public async Task<RestResponse> ExecutePostRequestAsync(string url, CookieContainer cookies,
        IEnumerable<(string name, string value)>? headers, string referer,
        string body,
        CancellationToken cancellationToken = default)
    {
        var request = new RestRequest(url, Method.Post)
        {
            CookieContainer = cookies,
        };

        AddHeadersToRequest(request, referer);

        if (headers != null)
            foreach (var (name, value) in headers)
                request.AddHeader(name, value);

        request.AddBody(body, ContentType.FormUrlEncoded);

        var response = await ExecuteAsync(request, cancellationToken);

        return response;
    }
    
    public async Task<RestResponse> ExecutePostRequestAsync(string url, CookieContainer cookies,
        IEnumerable<(string name, string value)>? headers,
        string body,
        CancellationToken cancellationToken = default)
    {
        var request = new RestRequest(url, Method.Post)
        {
            CookieContainer = cookies,
        };

        AddHeadersToRequest(request);

        if (headers != null)
            foreach (var (name, value) in headers)
                request.AddHeader(name, value);

        request.AddBody(body, ContentType.FormUrlEncoded);

        var response = await ExecuteAsync(request, cancellationToken);

        return response;
    }

    public async Task<RestResponse> ExecuteGetRequestAsync(string url, CookieContainer? cookies,
        CancellationToken cancellationToken = default)
    {
        var request = new RestRequest(url)
        {
            CookieContainer = cookies
        };

        AddHeadersToRequest(request);

        var response = await ExecuteAsync(request, cancellationToken);

        return response;
    }

    protected async Task<RestResponse> ExecutePostRequestWithoutHeadersAsync(string url,
        CookieContainer? cookies,
        string body,
        CancellationToken cancellationToken = default)
    {
        var request = new RestRequest(url, Method.Post)
        {
            CookieContainer = cookies,
        };

        request.AddBody(body);

        var response = await ExecuteAsync(request, cancellationToken);

        return response;
    }

    private static void AddHeadersToRequest(RestRequest request, string? referer = Endpoints.SteamCommunityUrl)
    {
        request.AddHeader("Accept", "application/json, text/javascript;q=0.9, */*;q=0.5");
        request.AddHeader("User-Agent", 
            "Mozilla/5.0 (Linux; U; Android 9; en-us; Valve Steam App Version/3) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/44.0.2403.133 Mobile Safari/537.36");
        request.AddHeader("Accept-Encoding", "gzip, deflate, br");
        request.AddHeader("Content-Type", "application/x-www-form-urlencoded; charset=UTF-8");

        if (referer != null)
            request.AddHeader("Referer", referer);
    }
}