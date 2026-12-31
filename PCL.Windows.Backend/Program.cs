using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pcl.Windows.Core;
using Pcl.Windows.Backend;

var jsonOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
var store = new LauncherStore(Environment.GetEnvironmentVariable("PCL_DATA_DIRECTORY"));
var settings = store.Load();
using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("PCL-Mac-Win/0.3");
var downloads = new Downloads(http);
var minecraft = new MinecraftService(downloads);
var mods = new ModService(downloads);
var loaders = new InstallerLoaders(downloads, minecraft);
var curse = new CurseForgeService(http);
var updates = new ModUpdates(downloads, mods);
var java = new JavaRuntimes(downloads);
var microsoft = new MicrosoftLogin(http);
var profiles = new PlayerProfileService(http);
var ygg = new YggdrasilService(http, downloads);
string accountFile = Path.Combine(store.DataDirectory, "account.dat");
string yggFile = Path.Combine(store.DataDirectory, "yggdrasil.dat");
string CurseKey()
{
    string? env = Environment.GetEnvironmentVariable("PCLMAC_CURSE_FORGE_API_KEY");
    if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
    string path = Path.Combine(AppContext.BaseDirectory, "Resources", "Secrets.properties");
    return File.Exists(path) ? File.ReadLines(path).Select(l => l.Split('=', 2))
        .Where(p => p.Length == 2 && p[0].Trim() == "CURSE_FORGE_API_KEY").Select(p => p[1].Trim()).FirstOrDefault() ?? "" : "";
}
var progress = new ConsoleProgress();
using var cancellation = new CancellationTokenSource();
var ct = cancellation.Token;
string Need(JsonNode r, string key) => r[key]?.ToString() ?? throw new ArgumentException("缺少参数：" + key);
GameInstance Instance(JsonNode r) => MinecraftService.Instances(settings.GameRoot).FirstOrDefault(i => i.Name == Need(r, "instance"))
    ?? throw new InvalidOperationException("找不到实例。");
async Task<Player> GetMicrosoft()
{
    var token = TokenVault.Load(accountFile) ?? throw new InvalidOperationException("请先登录微软账号。");
    var session = await microsoft.RefreshAsync(token);
    TokenVault.Save(accountFile, session.RefreshToken);
    settings.MicrosoftProfileName = session.Player.Name; settings.MicrosoftProfileId = session.Player.Id; store.Save(settings);
    return session.Player;
}
YggLogin LoadYgg() => JsonSerializer.Deserialize<YggLogin>(TokenVault.Load(yggFile) ?? throw new InvalidOperationException("请先登录第三方账号。"))!;
object? result = null;
Process? game = null;
try
{
    string line = await Console.In.ReadLineAsync() ?? throw new InvalidDataException("缺少请求。");
    _ = Task.Run(async () => { if (await Console.In.ReadLineAsync() == "cancel") cancellation.Cancel(); });
    var request = JsonNode.Parse(line)!;
    string op = Need(request, "op");
    switch (op)
    {
        case "state":
            result = new { settings, instances = MinecraftService.Instances(settings.GameRoot), hasMicrosoft = File.Exists(accountFile),
                yggName = File.Exists(yggFile) ? LoadYgg().Profile.Name : null, curseAvailable = !string.IsNullOrEmpty(CurseKey()), dataDirectory = store.DataDirectory };
            break;
        case "saveSettings":
            var incoming = request["settings"]!.Deserialize<LauncherSettings>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            if (string.IsNullOrWhiteSpace(incoming.GameRoot) || incoming.MemoryMb is < 512 or > 65536 ||
                incoming.AccountMode is not ("离线" or "微软" or "第三方")) throw new ArgumentException("设置无效。");
            GameLauncher.OfflinePlayer(incoming.PlayerName);
            settings.GameRoot = Path.GetFullPath(incoming.GameRoot); settings.JavaPath = incoming.JavaPath;
            settings.MemoryMb = incoming.MemoryMb; settings.PlayerName = incoming.PlayerName; settings.AccountMode = incoming.AccountMode;
            settings.SelectedInstance = incoming.SelectedInstance; store.Save(settings); result = settings;
            break;
        case "versions": result = await minecraft.VersionsAsync(ct); break;
        case "loaderVersions": result = await loaders.VersionsAsync(Need(request, "loader"), Need(request, "version"), ct); break;
        case "install":
            var versions = await minecraft.VersionsAsync(ct);
            var version = versions.FirstOrDefault(v => v.Id == Need(request, "version")) ?? throw new InvalidOperationException("游戏版本不存在。");
            string loader = Need(request, "loader"), name = Need(request, "name");
            result = loader is "Forge" or "NeoForge"
                ? await loaders.InstallAsync(settings.GameRoot, version, name, loader, Need(request, "loaderVersion"), settings.JavaPath, progress, ct)
                : await minecraft.InstallAsync(settings.GameRoot, version, name, loader == "Fabric", progress);
            settings.SelectedInstance = name; store.Save(settings);
            break;
        case "javaList": result = await java.ReleasesAsync(ct); break;
        case "javaFind": result = LauncherStore.FindJava(); break;
        case "javaInstall":
            var jr = (await java.ReleasesAsync(ct)).FirstOrDefault(j => j.Component == Need(request, "component"))
                ?? throw new InvalidOperationException("Java 版本不存在。");
            result = await java.InstallAsync(jr, Path.Combine(store.DataDirectory, "Runtimes"), progress, ct); break;
        case "msBegin": result = await microsoft.BeginAsync(); break;
        case "msComplete":
            var code = request["code"]!.Deserialize<DeviceCode>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            var ms = await microsoft.CompleteAsync(code);
            TokenVault.Save(accountFile, ms.RefreshToken);
            settings.MicrosoftProfileName = ms.Player.Name; settings.MicrosoftProfileId = ms.Player.Id; settings.AccountMode = "微软"; store.Save(settings);
            result = new { ms.Player.Name }; break;
        case "msLogout":
            if (File.Exists(accountFile)) File.Delete(accountFile);
            settings.MicrosoftProfileId = null; settings.MicrosoftProfileName = null;
            if (settings.AccountMode == "微软") settings.AccountMode = "离线"; store.Save(settings); break;
        case "yggBegin":
            result = await ygg.AuthenticateAsync(Need(request, "server"), Need(request, "username"), Need(request, "password"), ct);
            // Value tuples have no JSON properties by default.
            var auth = ((string Server, string AccessToken, string ClientToken, IReadOnlyList<YggProfile> Profiles))result;
            result = new { auth.Server, auth.AccessToken, auth.ClientToken, auth.Profiles }; break;
        case "yggSelect":
            var profile = request["profile"]!.Deserialize<YggProfile>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            var ys = await ygg.SelectAsync(Need(request, "server"), Need(request, "accessToken"), Need(request, "clientToken"), profile, ct);
            TokenVault.Save(yggFile, JsonSerializer.Serialize(ys)); settings.AccountMode = "第三方"; store.Save(settings);
            result = new { profile.Name }; break;
        case "yggLogout":
            if (File.Exists(yggFile)) File.Delete(yggFile);
            if (settings.AccountMode == "第三方") settings.AccountMode = "离线"; store.Save(settings); break;
        case "launch":
            var instance = Instance(request);
            AuthAgent? agent = null;
            Player player;
            if (settings.AccountMode == "微软") player = await GetMicrosoft();
            else if (settings.AccountMode == "第三方")
            {
                var session = await ygg.RefreshAsync(LoadYgg(), ct);
                TokenVault.Save(yggFile, JsonSerializer.Serialize(session));
                player = new Player(session.Profile.Name, session.Profile.Id, session.AccessToken, false);
                agent = await ygg.AgentAsync(session, Path.Combine(store.DataDirectory, "Authlib"), ct);
            }
            else player = GameLauncher.OfflinePlayer(settings.PlayerName);
            game = GameLauncher.Start(settings, instance, player, Path.Combine(store.DataDirectory, "Logs"), request["server"]?.ToString(), agent);
            settings.SelectedInstance = instance.Name; store.Save(settings);
            result = new { pid = game.Id }; break;
        case "caps": result = await profiles.CapesAsync((await GetMicrosoft()).AccessToken, ct); break;
        case "cape": await profiles.SetCapeAsync((await GetMicrosoft()).AccessToken, request["id"]?.ToString(), ct); break;
        case "skin": await profiles.SetSkinAsync((await GetMicrosoft()).AccessToken, Need(request, "file"), request["slim"]?.GetValue<bool>() == true, ct); break;
        case "search":
            result = Need(request, "provider") == "CurseForge"
                ? await curse.SearchAsync(Need(request, "query"), Need(request, "type"), CurseKey(), ct)
                : await mods.SearchAsync(Need(request, "query"), Need(request, "type"), ct); break;
        case "modVersions":
            string project = Need(request, "project");
            result = project.StartsWith("cf:") ? await curse.VersionsAsync(project, CurseKey(), ct) : await mods.VersionsAsync(project, ct); break;
        case "modInstall":
            var modInstance = Instance(request);
            var file = request["file"]!.Deserialize<ModFile>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            string folder = Need(request, "type") switch { "mod" => "mods", "resourcepack" => "resourcepacks", "shader" => "shaderpacks", _ => throw new ArgumentException("资源类型无效。") };
            await mods.InstallFileAsync(file, Path.Combine(modInstance.Directory, folder)); break;
        case "modList":
            var listed = Instance(request);
            result = new[] { "mods", "resourcepacks", "shaderpacks" }.SelectMany<string, object>(f => Directory.Exists(Path.Combine(listed.Directory, f))
                ? Directory.GetFiles(Path.Combine(listed.Directory, f)).Select(p => new { path = p, name = Path.GetFileName(p), disabled = p.EndsWith(".disabled") })
                : Array.Empty<object>()).ToArray(); break;
        case "modToggle":
            var toggle = Instance(request);
            string rel = Need(request, "path");
            string full = LauncherStore.SafeJoin(toggle.Directory, rel);
            if (rel.Split('/', '\\')[0] is not ("mods" or "resourcepacks" or "shaderpacks")) throw new ArgumentException("路径无效。");
            File.Move(full, full.EndsWith(".disabled") ? full[..^9] : full + ".disabled"); break;
        case "checkMods":
            var mi = Instance(request);
            var a = await updates.CheckAsync(mi, ct);
            var b = await updates.CheckCurseAsync(mi, curse, CurseKey(), a, ct);
            result = a.Concat(b).ToArray(); break;
        case "applyMods":
            var changes = request["updates"]!.Deserialize<ModUpdate[]>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            await updates.ApplyAsync(Instance(request), changes, ct); break;
        case "undoMods": updates.UndoLatest(Instance(request)); break;
        case "import":
            string archive = Need(request, "file"), packName = Need(request, "name");
            result = archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                ? await new CursePackImport(minecraft, loaders, curse, mods).ImportAsync(archive, settings.GameRoot, packName, settings.JavaPath, CurseKey(), progress, ct)
                : await mods.ImportPackAsync(archive, settings.GameRoot, packName, minecraft, progress, ct, loaders, settings.JavaPath);
            break;
        case "export":
            var format = Enum.Parse<PackFormat>(Need(request, "format"));
            await new PackExport(downloads).ExportAsync(Instance(request), Need(request, "file"), format, progress, ct, curse, CurseKey()); break;
        default: throw new ArgumentException("未知操作。");
    }
    Console.WriteLine(JsonSerializer.Serialize(new { ok = true, result }, jsonOptions));
    Console.Out.Flush();
    if (game is not null) { await game.WaitForExitAsync(); game.Dispose(); }
}
catch (Exception e)
{
    Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = e.Message }, jsonOptions));
    Environment.ExitCode = 1;
}

sealed class ConsoleProgress : IProgress<string>
{
    public void Report(string value) => Console.Error.WriteLine(JsonSerializer.Serialize(new { progress = value }));
}
