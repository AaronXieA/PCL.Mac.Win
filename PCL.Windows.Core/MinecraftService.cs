using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pcl.Windows.Core;

public sealed record GameVersion(string Id, string Type, string Url, string? Sha1);
public sealed record GameInstance(string Name, string GameVersion, string Loader, string Directory);

public sealed class MinecraftService
{
    private readonly Downloads downloads;
    public MinecraftService(Downloads downloads) => this.downloads = downloads;
    private const string ManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";

    public async Task<IReadOnlyList<GameVersion>> VersionsAsync(CancellationToken ct = default)
    {
        var root = await downloads.JsonAsync(ManifestUrl, ct);
        return (root["versions"] as JsonArray ?? new()).Select(v => new GameVersion(
            v!["id"]!.ToString(), v["type"]!.ToString(), v["url"]!.ToString(), v["sha1"]?.ToString())).ToArray();
    }

    public static IReadOnlyList<GameInstance> Instances(string root)
    {
        string dir = Path.Combine(root, "versions");
        if (!Directory.Exists(dir)) return Array.Empty<GameInstance>();
        var result = new List<GameInstance>();
        foreach (var path in Directory.GetDirectories(dir))
        {
            string name = Path.GetFileName(path);
            if (name.StartsWith('.') || !File.Exists(Path.Combine(path, name + ".json"))) continue;
            var info = Path.Combine(path, "pcl-instance.json");
            try
            {
                var data = File.Exists(info) ? JsonNode.Parse(File.ReadAllText(info)) : null;
                result.Add(new(name, data?["GameVersion"]?.ToString() ?? name, data?["Loader"]?.ToString() ?? "原版", path));
            }
            catch (JsonException) { result.Add(new(name, name, "未知", path)); }
        }
        return result.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<GameInstance> InstallAsync(string root, GameVersion version, string name, bool fabric,
        IProgress<string>? progress = null, CancellationToken ct = default, string? fabricVersion = null)
    {
        LauncherStore.ValidateName(name);
        string versions = Path.Combine(root, "versions");
        Directory.CreateDirectory(versions);
        string final = LauncherStore.SafeJoin(versions, name);
        if (Directory.Exists(final) || File.Exists(final)) throw new IOException("该实例已存在。");
        string staging = Path.Combine(versions, ".install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            progress?.Report("读取版本清单");
            string manifestFile = Path.Combine(staging, "source.json");
            await downloads.FileAsync(version.Url, manifestFile, version.Sha1, ct: ct);
            var original = JsonNode.Parse(await File.ReadAllTextAsync(manifestFile, ct))!;
            var manifest = original.DeepClone();
            string loader = "原版";
            if (fabric)
            {
                progress?.Report("获取 Fabric Loader");
                var entries = await downloads.JsonAsync("https://meta.fabricmc.net/v2/versions/loader/" + Uri.EscapeDataString(version.Id), ct);
                var entry = (fabricVersion is not null ? entries.AsArray().FirstOrDefault(e => e?["loader"]?["version"]?.ToString() == fabricVersion) :
                    entries.AsArray().FirstOrDefault(e => e?["loader"]?["stable"]?.GetValue<bool>() == true) ?? entries.AsArray().FirstOrDefault()) ?? throw new InvalidOperationException("此版本没有可用的 Fabric Loader。");
                string lv = entry["loader"]!["version"]!.ToString();
                var fabricManifest = await downloads.JsonAsync($"https://meta.fabricmc.net/v2/versions/loader/{Uri.EscapeDataString(version.Id)}/{Uri.EscapeDataString(lv)}/profile/json", ct);
                manifest = MergeManifest(original, fabricManifest);
                loader = "Fabric " + lv;
            }
            manifest["id"] = name;
            var client = original["downloads"]?["client"] ?? throw new InvalidDataException("缺少客户端下载信息。");
            progress?.Report("下载客户端");
            await downloads.FileAsync(client["url"]!.ToString(), Path.Combine(staging, name + ".jar"), client["sha1"]?.ToString(), ct: ct);
            await InstallLibrariesAsync(root, manifest, staging, progress, ct);
            await InstallAssetsAsync(root, manifest, progress, ct);
            if (manifest["logging"]?["client"]?["file"] is JsonNode logFile)
            {
                string logId = LauncherStore.ValidateName(logFile["id"]!.ToString());
                await downloads.FileAsync(logFile["url"]!.ToString(), Path.Combine(root, "assets", "log_configs", logId),
                    logFile["sha1"]?.ToString(), ct: ct);
            }
            File.Delete(manifestFile);
            await File.WriteAllTextAsync(Path.Combine(staging, name + ".json"), manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), ct);
            await File.WriteAllTextAsync(Path.Combine(staging, "pcl-instance.json"),
                JsonSerializer.Serialize(new { GameVersion = version.Id, Loader = loader }), ct);
            ct.ThrowIfCancellationRequested();
            Directory.Move(staging, final);
            progress?.Report("安装完成：" + name);
            return new(name, version.Id, loader, final);
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }

    public static JsonNode MergeManifest(JsonNode parent, JsonNode child)
    {
        var result = parent.DeepClone();
        foreach (var pair in child.AsObject())
        {
            if (pair.Key is "libraries" or "arguments" or "inheritsFrom") continue;
            result[pair.Key] = pair.Value?.DeepClone();
        }
        var libraries = new JsonArray();
        foreach (var item in (parent["libraries"] as JsonArray ?? new()).Concat(child["libraries"] as JsonArray ?? new()))
            libraries.Add(item?.DeepClone());
        result["libraries"] = libraries;
        var args = new JsonObject();
        foreach (string key in new[] { "game", "jvm" })
        {
            var combined = new JsonArray();
            foreach (var item in (parent["arguments"]?[key] as JsonArray ?? new()).Concat(child["arguments"]?[key] as JsonArray ?? new()))
                combined.Add(item?.DeepClone());
            args[key] = combined;
        }
        result["arguments"] = args;
        result.AsObject().Remove("inheritsFrom");
        return result;
    }

    internal async Task InstallLibrariesAsync(string root, JsonNode manifest, string staging, IProgress<string>? progress, CancellationToken ct)
    {
        var jobs = new List<(string Url, string Path, string? Hash, bool Native)>();
        foreach (var lib in manifest["libraries"] as JsonArray ?? new())
        {
            if (lib is null || !VersionRules.Allowed(lib["rules"], osVersion: Environment.OSVersion.Version.ToString())) continue;
            var artifact = lib["downloads"]?["artifact"];
            if (artifact is not null)
            {
                string path = artifact["path"]?.ToString() ?? VersionRules.MavenPath(lib["name"]!.ToString());
                if (artifact["url"] is JsonNode url && url.ToString().Length > 0)
                    jobs.Add((url.ToString(), LauncherStore.SafeJoin(Path.Combine(root, "libraries"), path), artifact["sha1"]?.ToString(), false));
                else if (!File.Exists(LauncherStore.SafeJoin(Path.Combine(root, "libraries"), path)))
                    throw new InvalidDataException("依赖缺少下载地址：" + path);
            }
            else
            {
                string path = VersionRules.MavenPath(lib["name"]!.ToString());
                string repo = lib["url"]?.ToString() ?? "https://libraries.minecraft.net/";
                jobs.Add((repo.TrimEnd('/') + "/" + path, LauncherStore.SafeJoin(Path.Combine(root, "libraries"), path), null, false));
            }
            string? classifier = lib["natives"]?["windows"]?.ToString().Replace("${arch}", "64");
            var native = classifier is null ? null : lib["downloads"]?["classifiers"]?[classifier];
            if (native is not null && native["url"] is JsonNode nativeUrl)
            {
                string path = native["path"]!.ToString();
                jobs.Add((nativeUrl.ToString(), LauncherStore.SafeJoin(Path.Combine(root, "libraries"), path), native["sha1"]?.ToString(), true));
            }
            else if (lib["name"]?.ToString().Contains("natives-windows") == true && artifact is not null)
            {
                // Modern manifests list native jars as ordinary libraries.
                string path = artifact["path"]?.ToString() ?? VersionRules.MavenPath(lib["name"]!.ToString());
                if (artifact["url"] is JsonNode nativeArtifact)
                    jobs.Add((nativeArtifact.ToString(), LauncherStore.SafeJoin(Path.Combine(root, "libraries"), path), artifact["sha1"]?.ToString(), true));
            }
        }
        progress?.Report($"下载依赖（{jobs.Count}）");
        await Parallel.ForEachAsync(jobs.DistinctBy(j => j.Path), new ParallelOptions { MaxDegreeOfParallelism = 12, CancellationToken = ct },
            async (job, token) => await downloads.FileAsync(job.Url, job.Path, job.Hash, ct: token));
        string natives = Path.Combine(staging, "natives");
        Directory.CreateDirectory(natives);
        foreach (var job in jobs.Where(j => j.Native).DistinctBy(j => j.Path))
        {
            using var archive = ZipFile.OpenRead(job.Path);
            foreach (var entry in archive.Entries)
            {
                if (entry.FullName.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase) || entry.Name.Length == 0) continue;
                string dest = LauncherStore.SafeJoin(natives, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, true);
            }
        }
    }

    private async Task InstallAssetsAsync(string root, JsonNode manifest, IProgress<string>? progress, CancellationToken ct)
    {
        if (manifest["assetIndex"] is not JsonNode index) return;
        string id = LauncherStore.ValidateName(index["id"]!.ToString());
        string file = Path.Combine(root, "assets", "indexes", id + ".json");
        await downloads.FileAsync(index["url"]!.ToString(), file, index["sha1"]?.ToString(), ct: ct);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(file, ct))!;
        var objects = json["objects"]?.AsObject() ?? new JsonObject();
        progress?.Report($"下载资源（{objects.Count}）");
        var hashes = objects.Select(p => p.Value?["hash"]?.ToString()).Where(h => h is { Length: 40 } && h.All(Uri.IsHexDigit)).Distinct().ToArray();
        await Parallel.ForEachAsync(hashes, new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = ct }, async (hash, token) =>
        {
            string prefix = hash![..2];
            await downloads.FileAsync($"https://resources.download.minecraft.net/{prefix}/{hash}",
                Path.Combine(root, "assets", "objects", prefix, hash), hash, ct: token);
        });
        if (json["virtual"]?.GetValue<bool>() == true || json["map_to_resources"]?.GetValue<bool>() == true)
        {
            string target = json["virtual"]?.GetValue<bool>() == true
                ? Path.Combine(root, "assets", "virtual", id) : Path.Combine(root, "resources");
            foreach (var pair in objects)
            {
                string? hash = pair.Value?["hash"]?.ToString();
                if (hash is not { Length: 40 } || !hash.All(Uri.IsHexDigit)) continue;
                string dest = LauncherStore.SafeJoin(target, pair.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(Path.Combine(root, "assets", "objects", hash[..2], hash), dest, true);
            }
        }
    }
}
