using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Pcl.Windows.Core;

public sealed class Downloads
{
    private readonly HttpClient http;
    public Downloads(HttpClient http) => this.http = http;

    public async Task<JsonNode> JsonAsync(string url, CancellationToken ct = default)
    {
        using var response = await http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) ?? throw new InvalidDataException("JSON 为空。");
    }

    public async Task<string> TextAsync(string url, CancellationToken ct = default)
    {
        using var response = await http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    public static bool HashMatches(string path, string? hash, string algorithm = "sha1")
    {
        if (!File.Exists(path)) return false;
        if (string.IsNullOrEmpty(hash)) return true;
        using var stream = File.OpenRead(path);
        byte[] actual = algorithm.ToLowerInvariant() switch
        {
            "sha1" => SHA1.HashData(stream), "sha256" => SHA256.HashData(stream), "sha512" => SHA512.HashData(stream),
            _ => throw new ArgumentException("不支持的哈希算法。")
        };
        return Convert.ToHexString(actual).Equals(hash, StringComparison.OrdinalIgnoreCase);
    }

    public async Task FileAsync(string url, string destination, string? hash = null, string algorithm = "sha1", CancellationToken ct = default)
    {
        if (HashMatches(destination, hash, algorithm)) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https")
            throw new InvalidDataException("下载地址必须使用 HTTPS。");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        string temp = destination + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            await using (var output = File.Create(temp))
            await using (var input = await response.Content.ReadAsStreamAsync(ct))
                await input.CopyToAsync(output, ct);
            if (!HashMatches(temp, hash, algorithm)) throw new InvalidDataException("下载文件校验失败：" + Path.GetFileName(destination));
            File.Move(temp, destination, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
