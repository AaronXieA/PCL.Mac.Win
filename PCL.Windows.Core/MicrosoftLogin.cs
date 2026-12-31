using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Pcl.Windows.Core;

public sealed record DeviceCode(string Code, string VerificationUri, string Device, int Interval, int ExpiresIn);
public sealed record MicrosoftSession(Player Player, string RefreshToken);

public sealed class MicrosoftLogin
{
    private const string ClientId = "dd28b3f2-1db5-49b7-9228-99fdb46dfaca";
    private const string OAuth = "https://login.microsoftonline.com/consumers/oauth2/v2.0/";
    private readonly HttpClient http;
    public MicrosoftLogin(HttpClient http) => this.http = http;

    private async Task<JsonNode> PostForm(string url, Dictionary<string, string> fields, CancellationToken ct, bool allowError = false)
    {
        using var response = await http.PostAsync(url, new FormUrlEncodedContent(fields), ct);
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) ?? new JsonObject();
        if (!allowError && !response.IsSuccessStatusCode) throw new InvalidOperationException(json["error_description"]?.ToString() ?? "微软登录失败。");
        return json;
    }

    public async Task<DeviceCode> BeginAsync(CancellationToken ct = default)
    {
        var json = await PostForm(OAuth + "devicecode", new() { ["client_id"] = ClientId, ["scope"] = "XboxLive.signin offline_access" }, ct);
        return new(json["user_code"]!.ToString(), json["verification_uri"]!.ToString(), json["device_code"]!.ToString(),
            int.Parse(json["interval"]!.ToString()), int.Parse(json["expires_in"]!.ToString()));
    }

    public async Task<MicrosoftSession> CompleteAsync(DeviceCode code, CancellationToken ct = default)
    {
        DateTime expires = DateTime.UtcNow.AddSeconds(code.ExpiresIn);
        int interval = Math.Max(1, code.Interval);
        while (DateTime.UtcNow < expires)
        {
            await Task.Delay(TimeSpan.FromSeconds(interval), ct);
            var json = await PostForm(OAuth + "token", new()
            {
                ["client_id"] = ClientId, ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code", ["device_code"] = code.Device
            }, ct, true);
            if (json["access_token"] is not null) return await AuthenticateAsync(json, ct);
            string? error = json["error"]?.ToString();
            if (error == "slow_down") { interval += 5; continue; }
            if (error != "authorization_pending") throw new InvalidOperationException(json["error_description"]?.ToString() ?? "登录失败。");
        }
        throw new TimeoutException("设备验证码已过期。");
    }

    public async Task<MicrosoftSession> RefreshAsync(string refreshToken, CancellationToken ct = default)
    {
        var json = await PostForm(OAuth + "token", new()
        {
            ["client_id"] = ClientId, ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken, ["scope"] = "XboxLive.signin offline_access"
        }, ct);
        return await AuthenticateAsync(json, ct);
    }

    private async Task<JsonNode> PostJson(string url, object body, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync(url, body, ct);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"登录服务返回 HTTP {(int)response.StatusCode}。请检查账号授权及游戏购买状态。");
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
    }

    private async Task<MicrosoftSession> AuthenticateAsync(JsonNode oauth, CancellationToken ct)
    {
        var xbl = await PostJson("https://user.auth.xboxlive.com/user/authenticate", new
        {
            Properties = new { AuthMethod = "RPS", SiteName = "user.auth.xboxlive.com", RpsTicket = "d=" + oauth["access_token"] },
            RelyingParty = "http://auth.xboxlive.com", TokenType = "JWT"
        }, ct);
        var xsts = await PostJson("https://xsts.auth.xboxlive.com/xsts/authorize", new
        {
            Properties = new { SandboxId = "RETAIL", UserTokens = new[] { xbl["Token"]!.ToString() } },
            RelyingParty = "rp://api.minecraftservices.com/", TokenType = "JWT"
        }, ct);
        string uhs = xsts["DisplayClaims"]!["xui"]![0]!["uhs"]!.ToString();
        var mc = await PostJson("https://api.minecraftservices.com/authentication/login_with_xbox",
            new { identityToken = $"XBL3.0 x={uhs};{xsts["Token"]}" }, ct);
        string token = mc["access_token"]!.ToString();
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.minecraftservices.com/minecraft/profile");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("无法获取 Minecraft Java 档案，请检查正版购买状态。");
        var profile = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
        string xuid = xsts["DisplayClaims"]?["xui"]?[0]?["xid"]?.ToString() ?? "";
        return new(new(profile["name"]!.ToString(), profile["id"]!.ToString(), token, true, xuid), oauth["refresh_token"]!.ToString());
    }
}
