using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Pcl.Windows.Core;

public sealed record LauncherRelease(Version Version, string Tag, string Url, string Sha256, string Notes);

public sealed class LauncherUpdates
{
    private readonly HttpClient http;
    public LauncherUpdates(HttpClient http) => this.http = http;

    public static bool TryVersion(string tag, out Version version)
    {
        version = new Version(0, 0);
        string value = tag.StartsWith('v') ? tag[1..] : tag;
        if (!Version.TryParse(value, out var parsed)) return false;
        version = parsed;
        return true;
    }

    public async Task<LauncherRelease?> CheckAsync(Version current, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/AaronXieA/PCL.Mac.Win/releases/latest");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
        string tag = json["tag_name"]!.ToString();
        if (!TryVersion(tag, out var version) || version <= current) return null;
        var asset = (json["assets"] as JsonArray)?.FirstOrDefault(a => a?["name"]?.ToString() == "PCL.Windows-win-x64.zip")
            ?? throw new InvalidDataException("最新版本缺少 Windows 更新包。");
        string digest = asset["digest"]?.ToString() ?? "";
        if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) || digest.Length != 71 || !digest[7..].All(Uri.IsHexDigit))
            throw new InvalidDataException("更新包缺少 SHA-256 校验值。");
        string url = asset["browser_download_url"]!.ToString();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != "github.com" ||
            !uri.AbsolutePath.StartsWith("/AaronXieA/PCL.Mac.Win/releases/download/", StringComparison.Ordinal))
            throw new InvalidDataException("更新包地址无效。");
        return new(version, tag, url, digest[7..], json["body"]?.ToString() ?? "");
    }

    public async Task<string> StageAsync(LauncherRelease release, string stagingRoot, CancellationToken ct)
    {
        Directory.CreateDirectory(stagingRoot);
        string dir = Path.Combine(stagingRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string zipPath = Path.Combine(dir, "update.zip");
            await new Downloads(http).FileAsync(release.Url, zipPath, release.Sha256, "sha256", ct);
            string stage = Path.Combine(dir, "files");
            Directory.CreateDirectory(stage);
            using var zip = ZipFile.OpenRead(zipPath);
            if (zip.Entries.Count > 20000 || zip.Entries.Sum(e => e.Length) > 1024L * 1024 * 1024)
                throw new InvalidDataException("更新包大小超出限制。");
            foreach (var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.Name.Length == 0) continue;
                string dest = LauncherStore.SafeJoin(stage, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, false);
            }
            if (!File.Exists(Path.Combine(stage, "PCL.Windows.exe")) || !File.Exists(Path.Combine(stage, "PCL.Windows.dll")))
                throw new InvalidDataException("更新包格式错误。");
            File.Delete(zipPath);
            return stage;
        }
        catch { Directory.Delete(dir, true); throw; }
    }
}
