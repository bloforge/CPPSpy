using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CppSpy.Core;

public sealed record AnnouncementDocument(string Markdown, string Hash);

public sealed class AnnouncementFeed
{
    private const int MaxLength = 256 * 1024;
    private const string CommitPlaceholder = "{commit}";
    private static readonly Regex MainCommit = new("([0-9a-f]{40}) refs/heads/main\n");
    private readonly HttpClient _http;
    private readonly string _refsUrl;
    private readonly string _fileUrl;
    private string? _checkedCommit;

    public AnnouncementFeed(HttpClient http, string refsUrl, string fileUrl)
    {
        _http = http;
        _refsUrl = refsUrl;
        _fileUrl = fileUrl;
    }

    public async Task<Result<AnnouncementDocument?>> FetchAsync(bool conditional, CancellationToken token = default)
    {
        try
        {
            using var refs = await _http.GetAsync(_refsUrl, token).ConfigureAwait(false);
            refs.EnsureSuccessStatusCode();
            var match = MainCommit.Match(await refs.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            if (!match.Success) return Result<AnnouncementDocument?>.Fail("could not find the main branch");
            string commit = match.Groups[1].Value;
            if (conditional && commit == _checkedCommit) return Result<AnnouncementDocument?>.Ok(null);

            using var response = await _http.GetAsync(_fileUrl.Replace(CommitPlaceholder, commit), token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            string markdown = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            _checkedCommit = commit;
            if (markdown.Length > MaxLength) return Result<AnnouncementDocument?>.Fail("announcements file is too large");
            return Result<AnnouncementDocument?>.Ok(new AnnouncementDocument(markdown, Hash(markdown)));
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return Result<AnnouncementDocument?>.Fail("could not reach the announcements file");
        }
    }

    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
