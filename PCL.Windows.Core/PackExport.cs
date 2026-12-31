using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pcl.Windows.Core;

public enum PackFormat { Modrinth, CurseForge, Zip }

public sealed class PackExport
{
    private readonly Downloads downloads;
    public PackExport(Downloads downloads) => this.downloads = downloads;

    public async Task ExportAsync(GameInstance instance, string destination, PackFormat format, IProgress<string>? progress, CancellationToken ct,
        CurseForgeService? curse = null, string? curseKey = null)
    {
        bool mrpack = format == PackFormat.Modrinth;
        bool cfpack = format == PackFormat.CurseForge;
        var files = new List<(string Full, string Relative)>();
        foreach (string folder in new[] { "mods", "config", "resourcepacks", "shaderpacks", "kubejs", "defaultconfigs" })
        {
            string dir = Path.Combine(instance.Directory, folder);
            if (!Directory.Exists(dir) || File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint)) continue;
            Collect(dir);
        }
        void Collect(string dir)
        {
            foreach (string file in Directory.GetFiles(dir))
                if (!File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint) && !file.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                    files.Add((file, Path.GetRelativePath(instance.Directory, file).Replace('\\', '/')));
            foreach (string child in Directory.GetDirectories(dir))
                if (!File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint)) Collect(child);
        }

        var indexFiles = new JsonArray();
        var cfFiles = new JsonArray();
        IReadOnlyDictionary<uint, (string Project, string File)> cfMatches = new Dictionary<uint, (string, string)>();
        if (cfpack)
        {
            if (curse is null || string.IsNullOrWhiteSpace(curseKey)) throw new InvalidOperationException("导出 CurseForge 整合包需要 API 密钥。");
            var fingerprints = files.Where(f => f.Relative.StartsWith("mods/", StringComparison.Ordinal) && f.Relative.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
                .Select(f => CurseForgeService.Fingerprint(f.Full)).Distinct().ToArray();
            if (fingerprints.Length > 0) cfMatches = await curse.MatchAsync(fingerprints, curseKey, ct);
        }
        var overrides = new List<(string Full, string Relative)>();
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report("检查资源：" + file.Relative);
            if (cfpack && file.Relative.StartsWith("mods/", StringComparison.Ordinal) && file.Relative.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            {
                if (cfMatches.TryGetValue(CurseForgeService.Fingerprint(file.Full), out var cfMatch) &&
                    int.TryParse(cfMatch.Project[3..], out int projectId) && int.TryParse(cfMatch.File, out int fileId))
                    cfFiles.Add(new JsonObject { ["projectID"] = projectId, ["fileID"] = fileId, ["required"] = true });
                else overrides.Add(file);
                continue;
            }
            if (!mrpack || !file.Relative.StartsWith("mods/", StringComparison.Ordinal) ||
                !file.Relative.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) { overrides.Add(file); continue; }
            byte[] sha1, sha512;
            using (var stream = File.OpenRead(file.Full))
            {
                sha1 = SHA1.HashData(stream); stream.Position = 0; sha512 = SHA512.HashData(stream);
            }
            string hash = Convert.ToHexString(sha1).ToLowerInvariant();
            JsonNode? version = null;
            try { version = await downloads.JsonAsync($"https://api.modrinth.com/v2/version_file/{hash}?algorithm=sha1", ct); }
            catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { }
            var match = (version?["files"] as JsonArray)?.FirstOrDefault(f =>
                f?["hashes"]?["sha1"]?.ToString().Equals(hash, StringComparison.OrdinalIgnoreCase) == true);
            string? url = match?["url"]?.ToString();
            if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https")
            { overrides.Add(file); continue; }
            indexFiles.Add(new JsonObject
            {
                ["path"] = file.Relative,
                ["hashes"] = new JsonObject { ["sha1"] = hash, ["sha512"] = Convert.ToHexString(sha512).ToLowerInvariant() },
                ["downloads"] = new JsonArray(JsonValue.Create(url)), ["fileSize"] = new FileInfo(file.Full).Length
            });
        }
        var deps = new JsonObject { ["minecraft"] = instance.GameVersion };
        if (instance.Loader.StartsWith("Fabric ")) deps["fabric-loader"] = instance.Loader[7..];
        else if (instance.Loader.StartsWith("Forge ")) deps["forge"] = instance.Loader[6..].Replace(instance.GameVersion + "-", "");
        else if (instance.Loader.StartsWith("NeoForge ")) deps["neoforge"] = instance.Loader[9..];
        else if (mrpack && instance.Loader != "原版") throw new NotSupportedException("无法识别加载器。");
        string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                if (mrpack)
                {
                    var index = new JsonObject { ["formatVersion"] = 1, ["game"] = "minecraft", ["versionId"] = "1.0.0",
                        ["name"] = instance.Name, ["dependencies"] = deps, ["files"] = indexFiles };
                    using var writer = new StreamWriter(zip.CreateEntry("modrinth.index.json").Open());
                    writer.Write(index.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                }
                if (cfpack)
                {
                    string? loaderId = instance.Loader.StartsWith("Fabric ") ? "fabric-" + instance.Loader[7..] :
                        instance.Loader.StartsWith("Forge ") ? "forge-" + instance.Loader[6..].Replace(instance.GameVersion + "-", "") :
                        instance.Loader.StartsWith("NeoForge ") ? "neoforge-" + instance.Loader[9..] : null;
                    if (loaderId is null && instance.Loader != "原版") throw new NotSupportedException("无法识别加载器。");
                    var loaders = new JsonArray();
                    if (loaderId is not null) loaders.Add(new JsonObject { ["id"] = loaderId, ["primary"] = true });
                    var manifest = new JsonObject { ["manifestType"] = "minecraftModpack", ["manifestVersion"] = 1,
                        ["name"] = instance.Name, ["version"] = "1.0.0", ["author"] = "",
                        ["minecraft"] = new JsonObject { ["version"] = instance.GameVersion, ["modLoaders"] = loaders },
                        ["files"] = cfFiles, ["overrides"] = "overrides" };
                    using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open());
                    writer.Write(manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                }
                foreach (var file in overrides)
                {
                    ct.ThrowIfCancellationRequested();
                    zip.CreateEntryFromFile(file.Full, (format != PackFormat.Zip ? "overrides/" : "") + file.Relative, CompressionLevel.Optimal);
                }
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temp, destination, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
