using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Pcl.Windows.Core;

public sealed record PlayerCape(string Id, string Name, bool Active);

public sealed class PlayerProfileService
{
    private readonly HttpClient http;
    private const string Root = "https://api.minecraftservices.com/minecraft/profile";
    public PlayerProfileService(HttpClient http) => this.http = http;

    private static HttpRequestMessage Request(HttpMethod method, string url, string token)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }
    public async Task<IReadOnlyList<PlayerCape>> CapesAsync(string token, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Get, Root, token);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
        return (json["capes"] as JsonArray ?? new()).Select(c => new PlayerCape(c!["id"]!.ToString(),
            c["alias"]?.ToString() ?? c["id"]!.ToString(), c["state"]?.ToString() == "ACTIVE")).ToArray();
    }
    public async Task SetCapeAsync(string token, string? id, CancellationToken ct)
    {
        using var request = Request(id is null ? HttpMethod.Delete : HttpMethod.Put, Root + "/capes/active", token);
        if (id is not null) request.Content = JsonContent.Create(new { capeId = id });
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
    }
    public async Task SetSkinAsync(string token, string file, bool slim, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Post, Root + "/skins", token);
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(slim ? "slim" : "classic"), "variant");
        var image = new StreamContent(File.OpenRead(file));
        image.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(image, "file", Path.GetFileName(file));
        request.Content = form;
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
    }
}
