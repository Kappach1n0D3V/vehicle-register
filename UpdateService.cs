using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace VehicleRegister;

internal sealed record UpdateInfo(string CurrentVersion, string LatestVersion, bool Available);

internal sealed class UpdateService : IDisposable
{
    private const string Repository = "Kappach1n0D3V/vehicle-register";
    private const string Api = "https://api.github.com/repos/" + Repository;
    private const string AssetName = "Vehicle-Register-Setup.exe";
    internal const string ReleasesPage = "https://github.com/" + Repository + "/releases/latest";
    private readonly HttpClient client = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly string profile;
    private readonly Version current;
    private ReleaseAsset? available;

    private sealed record ReleaseAsset(Version Version, Uri Download, long Size, byte[] Digest);

    public UpdateService(string profile)
    {
        this.profile = profile;
        var version = typeof(UpdateService).Assembly.GetName().Version!;
        current = new Version(version.Major, version.Minor, Math.Max(0, version.Build));
        client.DefaultRequestHeaders.UserAgent.ParseAdd("VehicleRegister/" + current.ToString(3));
    }

    public string CurrentVersion => current.ToString(3);

    public async Task<UpdateInfo> CheckAsync()
    {
        available = null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        try
        {
            using var response = await client.GetAsync(Api + "/releases/latest", timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException("GitHub could not check for updates right now. Try again later.");

            using var body = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(timeout.Token));
            var release = body.RootElement;
            if (!Version.TryParse(release.GetProperty("tag_name").GetString()?.TrimStart('v', 'V'), out var latest))
                throw new InvalidOperationException("The latest GitHub release has an invalid version.");
            latest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
            if (latest > current)
            {
                foreach (var asset in release.GetProperty("assets").EnumerateArray())
                {
                    if (asset.GetProperty("name").GetString() != AssetName)
                        continue;
                    var download = new Uri(asset.GetProperty("browser_download_url").GetString()!);
                    var digest = asset.GetProperty("digest").GetString() ?? "";
                    var size = asset.GetProperty("size").GetInt64();
                    if (download.Scheme != Uri.UriSchemeHttps || download.Host != "github.com" ||
                        !download.AbsolutePath.StartsWith("/" + Repository + "/releases/download/", StringComparison.OrdinalIgnoreCase) ||
                        !digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71 || size <= 0)
                        throw new InvalidOperationException("The installer in this release cannot be verified.");
                    available = new ReleaseAsset(latest, download, size, Convert.FromHexString(digest[7..]));
                    break;
                }
                if (available is null)
                    throw new InvalidOperationException("The latest release does not contain the Windows installer.");
            }
            return new UpdateInfo(CurrentVersion, latest.ToString(3), available is not null);
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            throw new InvalidOperationException("Couldn't connect to GitHub. Check your internet connection and try again.");
        }
    }

    public async Task<string> DownloadAsync()
    {
        var asset = available ?? throw new InvalidOperationException("Check for a new version first.");
        var folder = Path.Combine(profile, "Updates");
        Directory.CreateDirectory(folder);
        var installer = Path.Combine(folder, "Vehicle-Register-Setup-" + asset.Version.ToString(3) + ".exe");
        var temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        try
        {
            using var response = await client.GetAsync(asset.Download, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException("The installer couldn't be downloaded from GitHub. Check your repository access.");
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
                await input.CopyToAsync(output, timeout.Token);
            }
            await using (var downloaded = File.OpenRead(temporary))
            {
                if (downloaded.Length != asset.Size ||
                    !CryptographicOperations.FixedTimeEquals(await SHA256.HashDataAsync(downloaded, timeout.Token), asset.Digest))
                    throw new InvalidOperationException("The downloaded installer failed its integrity check.");
            }
            File.Move(temporary, installer, overwrite: true);
            return installer;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Couldn't finish downloading the update. Check your connection and available disk space.");
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Dispose() => client.Dispose();
}
