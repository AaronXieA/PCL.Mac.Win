using System.Text.Json.Nodes;
using System.Net.Http.Json;
using System.Buffers.Binary;

namespace Pcl.Windows.Core;

public sealed class CurseForgeService
{
    private readonly HttpClient http;
    private const string Root = "https://api.curseforge.com/v1";
    public CurseForgeService(HttpClient http) => this.http = http;

    private async Task<JsonNode> GetAsync(string path, string key, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("请先在设置中保存 CurseForge API 密钥。");
        using var request = new HttpRequestMessage(HttpMethod.Get, Root + path);
        request.Headers.Add("x-api-key", key);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!["data"]!;
    }

    public async Task<IReadOnlyList<ModProject>> SearchAsync(string query, string type, string key, CancellationToken ct)
    {
        int classId = type switch { "mod" => 6, "resourcepack" => 12, "modpack" => 4471, "shader" => 6552, _ => throw new ArgumentException() };
        var data = await GetAsync($"/mods/search?gameId=432&classId={classId}&pageSize=40&searchFilter={Uri.EscapeDataString(query)}", key, ct);
        return data.AsArray().Select(x => new ModProject("cf:" + x!["id"], x["name"]!.ToString(), x["summary"]?.ToString() ?? "", type)).ToArray();
    }

    public async Task<IReadOnlyList<ModVersion>> VersionsAsync(string id, string key, CancellationToken ct)
    {
        if (!id.StartsWith("cf:") || !int.TryParse(id[3..], out int modId)) throw new ArgumentException("项目 ID 无效。");
        var data = await GetAsync($"/mods/{modId}/files?pageSize=50", key, ct);
        return data.AsArray().Where(x => x?["isAvailable"]?.GetValue<bool>() != false).Select(x =>
        {
            string[] versions = (x!["gameVersions"] as JsonArray ?? new()).Select(v => v!.ToString()).ToArray();
            var hashes = x["hashes"] as JsonArray ?? new();
            string? sha1 = hashes.FirstOrDefault(h => h?["algo"]?.ToString() == "1")?["value"]?.ToString();
            var file = new ModFile(x["fileName"]!.ToString(), x["downloadUrl"]?.ToString() ?? "", sha1, null);
            return new ModVersion(x["id"]!.ToString(), x["displayName"]!.ToString(), x["displayName"]!.ToString(),
                versions, versions.Select(v => v.ToLowerInvariant()).Where(v => v is "fabric" or "forge" or "neoforge" or "quilt").ToArray(), new[] { file });
        }).ToArray();
    }
    public async Task<ModFile> FileAsync(int projectId, int fileId, string key, CancellationToken ct)
    {
        var file = await GetAsync($"/mods/{projectId}/files/{fileId}", key, ct);
        string? sha1 = (file["hashes"] as JsonArray)?.FirstOrDefault(h => h?["algo"]?.ToString() == "1")?["value"]?.ToString();
        return new(file["fileName"]!.ToString(), file["downloadUrl"]?.ToString() ?? "", sha1, null);
    }

    public async Task<IReadOnlyDictionary<uint, (string Project, string File)>> MatchAsync(IEnumerable<uint> fingerprints, string key, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key)) return new Dictionary<uint, (string, string)>();
        using var request = new HttpRequestMessage(HttpMethod.Post, Root + "/fingerprints/432");
        request.Headers.Add("x-api-key", key);
        request.Content = JsonContent.Create(new { fingerprints = fingerprints.Select(f => unchecked((int)f)).ToArray() });
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
        var result = new Dictionary<uint, (string, string)>();
        foreach (var match in json["data"]?["exactMatches"] as JsonArray ?? new())
        {
            var file = match!["file"]!;
            if (uint.TryParse(file["fileFingerprint"]?.ToString(), out uint fp))
                result[fp] = ("cf:" + match["id"], file["id"]!.ToString());
        }
        return result;
    }

    public static uint Fingerprint(string path)
    {
        byte[] bytes = File.ReadAllBytes(path).Where(b => b is not (9 or 10 or 13 or 32)).ToArray();
        const uint m = 0x5bd1e995;
        uint h = 1u ^ (uint)bytes.Length;
        int i = 0;
        unchecked
        {
            while (bytes.Length - i >= 4)
            {
                uint k = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i, 4));
                k *= m; k ^= k >> 24; k *= m;
                h *= m; h ^= k; i += 4;
            }
            switch (bytes.Length - i)
            {
                case 3: h ^= (uint)bytes[i + 2] << 16; goto case 2;
                case 2: h ^= (uint)bytes[i + 1] << 8; goto case 1;
                case 1: h ^= bytes[i]; h *= m; break;
            }
            h ^= h >> 13; h *= m; h ^= h >> 15;
        }
        return h;
    }

}
