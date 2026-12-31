using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Pcl.Windows.Core;

public sealed record YggProfile(string Id, string Name);
public sealed record YggLogin(string Server, string AccessToken, string ClientToken, YggProfile Profile);
public sealed record AuthAgent(string Jar, string Server, string Metadata);

public sealed class YggdrasilService
{
    private readonly HttpClient http;
    private readonly Downloads downloads;
    public YggdrasilService(HttpClient http, Downloads downloads) { this.http = http; this.downloads = downloads; }

    private static Uri SecureUri(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo))
            throw new ArgumentException("第三方认证服务必须使用 HTTPS。");
        return uri;
    }
    private async Task<JsonNode> Post(string url, object data, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync(SecureUri(url), data, ct);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"第三方认证服务返回 HTTP {(int)response.StatusCode}。");
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
    }

    public async Task<(string Server, string AccessToken, string ClientToken, IReadOnlyList<YggProfile> Profiles)> AuthenticateAsync(
        string server, string username, string password, CancellationToken ct)
    {
        var uri = SecureUri(server);
        using var head = new HttpRequestMessage(HttpMethod.Head, uri);
        using var response = await http.SendAsync(head, ct);
        response.EnsureSuccessStatusCode();
        if (response.Headers.TryGetValues("x-authlib-injector-api-location", out var locations))
            uri = SecureUri(new Uri(uri, locations.First()).ToString());
        string root = uri.ToString().TrimEnd('/');
        var json = await Post(root + "/authserver/authenticate", new { username, password, requestUser = true,
            agent = new { name = "Minecraft", version = 1 } }, ct);
        var profiles = (json["availableProfiles"] as JsonArray ?? new()).Select(p =>
            new YggProfile(p!["id"]!.ToString(), p["name"]!.ToString())).ToArray();
        if (profiles.Length == 0 && json["selectedProfile"] is JsonNode selected)
            profiles = new[] { new YggProfile(selected["id"]!.ToString(), selected["name"]!.ToString()) };
        if (profiles.Length == 0) throw new InvalidOperationException("认证服务没有返回角色。");
        return (root, json["accessToken"]!.ToString(), json["clientToken"]!.ToString(), profiles);
    }

    public async Task<YggLogin> SelectAsync(string server, string access, string client, YggProfile profile, CancellationToken ct)
    {
        var json = await Post(SecureUri(server).ToString().TrimEnd('/') + "/authserver/refresh", new
        {
            accessToken = access, clientToken = client, requestUser = true,
            selectedProfile = new { id = profile.Id, name = profile.Name }
        }, ct);
        return new(server, json["accessToken"]!.ToString(), json["clientToken"]!.ToString(), profile);
    }

    public async Task<YggLogin> RefreshAsync(YggLogin login, CancellationToken ct) =>
        await SelectAsync(login.Server, login.AccessToken, login.ClientToken, login.Profile, ct);

    public async Task<AuthAgent> AgentAsync(YggLogin login, string directory, CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        var artifacts = await downloads.JsonAsync("https://authlib-injector.yushi.moe/artifacts.json", ct);
        string build = artifacts["latest_build_number"]!.ToString();
        var artifact = await downloads.JsonAsync($"https://authlib-injector.yushi.moe/artifact/{build}.json", ct);
        string hash = artifact["checksums"]!["sha256"]?.ToString() ?? artifact["checksums"]!["sha1"]?.ToString()
            ?? throw new InvalidDataException("缺少 Authlib Injector 校验值。");
        string algorithm = hash.Length == 64 ? "sha256" : "sha1";
        string jar = Path.Combine(directory, "authlib-injector-" + LauncherStore.ValidateName(build) + ".jar");
        await downloads.FileAsync(artifact["download_url"]!.ToString(), jar, hash, algorithm, ct);
        using var response = await http.GetAsync(SecureUri(login.Server), ct);
        response.EnsureSuccessStatusCode();
        string meta = Convert.ToBase64String(await response.Content.ReadAsByteArrayAsync(ct));
        return new(jar, login.Server, meta);
    }
}
