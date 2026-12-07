using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using CppSpy.Core;

namespace CppSpy.App.Services;

public sealed record UpdateInfo(string Tag, string Version, string Notes, string DownloadUrl, string ExpectedHash, bool IsPreview = false);

public sealed record UpdateCheck(bool Succeeded, UpdateInfo? Update);

public static class UpdateChecker
{
    private const string LatestUrl = "https://api.github.com/repos/bloforge/cppspy/releases/latest";
    private const string ExeAsset = "CppSpy.exe";
    private const string SumsAsset = "SHA256SUMS.txt";
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(30);
    private static readonly HttpClient Http = CreateClient();

    public static string LocalVersion =>
        Assembly.GetExecutingAssembly().GetName().Version is { } version ? version.ToString(3) : "0.3.0";

    public static bool PreviewRequested => Environment.GetEnvironmentVariable("CPPSPY_UPDATE_PREVIEW") == "1";

    public static UpdateInfo Preview => new("9.9.9", "9.9.9", "sample update log for a preview", "", "", true);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CPPSpy");
        return client;
    }

    private static bool IsExpected(Exception exception) =>
        exception is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException
            or IOException or UnauthorizedAccessException or InvalidOperationException or FormatException;

    public static Task<UpdateCheck> CheckAsync() => Task.Run(async () =>
    {
        using var timeout = new CancellationTokenSource(CheckTimeout);
        try
        {
            return new UpdateCheck(true, await FindUpdateAsync(timeout.Token).ConfigureAwait(false));
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            return new UpdateCheck(false, null);
        }
    });

    private static async Task<UpdateInfo?> FindUpdateAsync(CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestUrl);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await Http.SendAsync(request, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, default, token).ConfigureAwait(false);
        var root = document.RootElement;

        if (!root.TryGetProperty("tag_name", out var tagElement) || tagElement.ValueKind != JsonValueKind.String) return null;
        string tag = tagElement.GetString()!;
        string notes = root.TryGetProperty("body", out var bodyElement) && bodyElement.ValueKind == JsonValueKind.String
            ? bodyElement.GetString()! : "";

        string? exeUrl = null;
        string? sumsUrl = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object) continue;
                if (!asset.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String) continue;
                if (!asset.TryGetProperty("browser_download_url", out var urlElement) || urlElement.ValueKind != JsonValueKind.String) continue;
                string name = nameElement.GetString()!;
                if (string.Equals(name, ExeAsset, StringComparison.OrdinalIgnoreCase)) exeUrl = urlElement.GetString();
                else if (string.Equals(name, SumsAsset, StringComparison.OrdinalIgnoreCase)) sumsUrl = urlElement.GetString();
            }
        }
        if (exeUrl is null || sumsUrl is null) return null;
        if (ReleaseVersion.IsOlder(tag, LocalVersion)) return null;

        string sums = await Http.GetStringAsync(sumsUrl, token).ConfigureAwait(false);
        if (ReadHash(sums, ExeAsset) is not { } expected) return null;

        if (Environment.ProcessPath is not { } running) return null;
        string local = await HashFileAsync(running, token).ConfigureAwait(false);
        if (string.Equals(local, expected, StringComparison.OrdinalIgnoreCase)) return null;

        string version = tag.StartsWith('v') || tag.StartsWith('V') ? tag[1..] : tag;
        return new UpdateInfo(tag, version, notes, exeUrl, expected);
    }

    private static string? ReadHash(string sums, string fileName)
    {
        foreach (var rawLine in sums.Split('\n'))
        {
            var parts = rawLine.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) continue;
            string hash = parts[0];
            string name = parts[1].Trim().TrimStart('*');
            if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) continue;
            if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase)) return hash;
        }
        return null;
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken token)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, true);
        return Convert.ToHexString(await SHA256.HashDataAsync(file, token).ConfigureAwait(false));
    }

    public static Task<string?> InstallAsync(UpdateInfo update) => Task.Run(() => InstallCoreAsync(update));

    private static async Task<string?> InstallCoreAsync(UpdateInfo update)
    {
        if (Environment.ProcessPath is not { } current) return "could not find the running program";
        string folder = Path.Combine(Path.GetTempPath(), "CPPSpy-update");
        string downloaded = Path.Combine(folder, ExeAsset);

        try
        {
            Directory.CreateDirectory(folder);
            using (var response = await Http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                await using var file = new FileStream(downloaded, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                await response.Content.CopyToAsync(file).ConfigureAwait(false);
            }
            string actual = await HashFileAsync(downloaded, default).ConfigureAwait(false);
            if (!string.Equals(actual, update.ExpectedHash, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(downloaded);
                return "the download did not match the published hash. nothing was changed.";
            }
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            TryDelete(downloaded);
            return $"the download failed: {exception.Message}";
        }

        string old = current + ".old";
        try
        {
            if (File.Exists(old)) File.Delete(old);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"could not remove {PathDisplay.Mask(old)}: {exception.Message}";
        }

        try
        {
            File.Move(current, old);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"could not rename the running program: {exception.Message}";
        }

        try
        {
            File.Move(downloaded, current);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Move(old, current);
            }
            catch (Exception restoreException) when (restoreException is IOException or UnauthorizedAccessException)
            {
                return $"could not install the update: {exception.Message}\ncould not restore the old program, it is at {PathDisplay.Mask(old)}: {restoreException.Message}";
            }
            return $"could not install the update: {exception.Message}";
        }

        try
        {
            Process.Start(new ProcessStartInfo(current) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            return $"the update was installed but could not be started: {exception.Message}";
        }
        return null;
    }

    public static bool RemoveLeftover()
    {
        if (Environment.ProcessPath is not { } current) return false;
        string old = current + ".old";
        if (!File.Exists(old)) return false;
        _ = Task.Run(async () =>
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (File.Exists(old)) File.Delete(old);
                    return;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                }
            }
        });
        return true;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }
}
