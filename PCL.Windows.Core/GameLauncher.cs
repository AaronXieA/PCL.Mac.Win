using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pcl.Windows.Core;

public sealed record Player(string Name, string Id, string AccessToken, bool Microsoft, string Xuid = "");

public static class GameLauncher
{
    public static Player OfflinePlayer(string name)
    {
        if (!Regex.IsMatch(name, @"^[A-Za-z0-9_]{3,16}$")) throw new ArgumentException("离线名称须为 3 至 16 位字母、数字或下划线。");
        byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        hash[6] = (byte)((hash[6] & 0x0f) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3f) | 0x80);
        return new(name, Convert.ToHexString(hash).ToLowerInvariant(), "0", false);
    }

    public static Process Start(LauncherSettings settings, GameInstance instance, Player player, string logDirectory, string? server = null, AuthAgent? agent = null)
    {
        if (!File.Exists(settings.JavaPath)) throw new FileNotFoundException("请先在设置中选择 Java 可执行文件。");
        if (settings.MemoryMb is < 512 or > 65536) throw new ArgumentException("内存必须在 512 至 65536 MB 之间。");
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(instance.Directory, instance.Name + ".json")))!;
        string libraries = Path.Combine(settings.GameRoot, "libraries");
        var classpath = new List<string>();
        foreach (var lib in manifest["libraries"] as JsonArray ?? new())
        {
            if (lib is null || !VersionRules.Allowed(lib["rules"], osVersion: Environment.OSVersion.Version.ToString())) continue;
            string? name = lib["name"]?.ToString();
            if (name is null || name.Contains("natives-")) continue;
            string path = lib["downloads"]?["artifact"]?["path"]?.ToString() ?? VersionRules.MavenPath(name);
            classpath.Add(LauncherStore.SafeJoin(libraries, path));
        }
        classpath.Add(Path.Combine(instance.Directory, instance.Name + ".jar"));
        var values = new Dictionary<string, string>
        {
            ["natives_directory"] = Path.Combine(instance.Directory, "natives"),
            ["launcher_name"] = "PCL Windows Community", ["launcher_version"] = "0.1",
            ["classpath"] = string.Join(Path.PathSeparator, classpath), ["classpath_separator"] = Path.PathSeparator.ToString(),
            ["library_directory"] = libraries, ["auth_player_name"] = player.Name,
            ["auth_uuid"] = player.Id.Replace("-", ""), ["auth_access_token"] = player.AccessToken,
            ["auth_session"] = player.AccessToken, ["user_type"] = player.Microsoft ? "msa" : "legacy",
            ["version_name"] = instance.Name, ["version_type"] = "PCL Windows Community",
            ["game_directory"] = instance.Directory, ["assets_root"] = Path.Combine(settings.GameRoot, "assets"),
            ["assets_index_name"] = manifest["assetIndex"]?["id"]?.ToString() ?? manifest["assets"]?.ToString() ?? "legacy",
            ["game_assets"] = Path.Combine(settings.GameRoot, "assets", "virtual", manifest["assets"]?.ToString() ?? "legacy"),
            ["user_properties"] = "{}", ["clientid"] = "", ["auth_xuid"] = player.Xuid
        };
        string Expand(string value) => Regex.Replace(value, @"\$\{([^}]+)\}", m =>
            values.TryGetValue(m.Groups[1].Value, out var replacement) ? replacement : m.Value);
        var start = new ProcessStartInfo(settings.JavaPath)
        {
            WorkingDirectory = instance.Directory, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        };
        start.ArgumentList.Add($"-Xmx{settings.MemoryMb}m");
        var jvm = VersionRules.Arguments(manifest["arguments"]?["jvm"]).ToList();
        if (jvm.Count == 0)
            jvm.AddRange(new[] { "-Djava.library.path=${natives_directory}", "-cp", "${classpath}" });
        foreach (string arg in jvm) start.ArgumentList.Add(Expand(arg));
        if (manifest["logging"]?["client"] is JsonNode logging && logging["file"]?["id"] is JsonNode logId && logging["argument"] is JsonNode logArg)
        {
            string logPath = LauncherStore.SafeJoin(Path.Combine(settings.GameRoot, "assets", "log_configs"), logId.ToString());
            start.ArgumentList.Add(logArg.ToString().Replace("${path}", logPath));
        }
        if (agent is not null)
        {
            start.ArgumentList.Add("-javaagent:" + agent.Jar + "=" + agent.Server);
            start.ArgumentList.Add("-Dauthlibinjector.yggdrasil.prefetched=" + agent.Metadata);
        }
        start.ArgumentList.Add(manifest["mainClass"]?.ToString() ?? throw new InvalidDataException("缺少主类。"));
        var game = VersionRules.Arguments(manifest["arguments"]?["game"]).ToList();
        if (game.Count == 0 && manifest["minecraftArguments"] is JsonNode legacy)
            game.AddRange(Tokenize(legacy.ToString()));
        foreach (string arg in game) start.ArgumentList.Add(Expand(arg));
        if (server is not null)
        {
            if (string.IsNullOrWhiteSpace(server) || server.StartsWith('-') || server.Any(char.IsWhiteSpace)) throw new ArgumentException("服务器地址无效。");
            start.ArgumentList.Add("--server"); start.ArgumentList.Add(server);
        }
        Directory.CreateDirectory(logDirectory);
        string log = Path.Combine(logDirectory, $"game-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.log");
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        var gate = new object();
        var writer = new StreamWriter(log, false) { AutoFlush = true };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (gate) writer.WriteLine(player.AccessToken.Length > 3 ? e.Data.Replace(player.AccessToken, "[已隐藏]") : e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (gate) writer.WriteLine(player.AccessToken.Length > 3 ? e.Data.Replace(player.AccessToken, "[已隐藏]") : e.Data); };
        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            _ = Task.Run(() => { process.WaitForExit(); lock (gate) writer.Dispose(); });
            return process;
        }
        catch { writer.Dispose(); process.Dispose(); throw; }
    }

    public static IEnumerable<string> Tokenize(string value)
    {
        foreach (Match match in Regex.Matches(value, "\"([^\"]*)\"|'([^']*)'|(\\S+)"))
            yield return match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value;
    }
}
