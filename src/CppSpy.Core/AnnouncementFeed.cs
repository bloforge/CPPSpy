using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace CppSpy.Core;

public sealed record AnnouncementDocument(string Markdown, string Hash);

public sealed class AnnouncementFeed
{
    private const int MaxLength = 256 * 1024;
    private readonly HttpClient _http;
    private readonly string _url;
    private EntityTagHeaderValue? _etag;

    public AnnouncementFeed(HttpClient http, string url)
    {
        _http = http;
        _url = url;
    }

    public async Task<Result<AnnouncementDocument?>> FetchAsync(bool conditional, CancellationToken token = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _url);
            if (conditional && _etag is not null) request.Headers.IfNoneMatch.Add(_etag);
            using var response = await _http.SendAsync(request, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotModified) return Result<AnnouncementDocument?>.Ok(null);
            response.EnsureSuccessStatusCode();
            string markdown = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            if (markdown.Length > MaxLength) return Result<AnnouncementDocument?>.Fail("announcements file is too large");
            _etag = response.Headers.ETag;
            return Result<AnnouncementDocument?>.Ok(new AnnouncementDocument(markdown, Hash(markdown)));
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return Result<AnnouncementDocument?>.Fail("could not reach the announcements file");
        }
    }

    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
