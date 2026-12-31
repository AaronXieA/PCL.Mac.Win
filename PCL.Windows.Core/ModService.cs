using System.IO.Compression;
using System.Text.Json.Nodes;

namespace Pcl.Windows.Core;

public sealed record ModProject(string Id, string Title, string Description, string Type);
public sealed record ModFile(string Name, string Url, string? Sha1, string? Sha512);
public sealed record ModVersion(string Id, string Name, string Number, string[] GameVersions, string[] Loaders, ModFile[] Files);

public sealed class ModService
{
    private readonly Downloads downloads;
    public ModService(Downloads downloads) => this.downloads = downloads;
    private const string Api = "https://api.modrinth.com/v2";

    public async Task<IReadOnlyList<ModProject>> SearchAsync(string query, string type, CancellationToken ct = default)
    {
        string facets = Uri.EscapeDataString("[[\"project_type:" + type + "\"]]");
        var json = await downloads.JsonAsync($"{Api}/search?limit=40&query={Uri.EscapeDataString(query)}&facets={facets}", ct);
        return (json["hits"] as JsonArray ?? new()).Select(x => new ModProject(x!["project_id"]!.ToString(),
            x["title"]!.ToString(), x["description"]?.ToString() ?? "", type)).ToArray();
    }

    public async Task<IReadOnlyList<ModVersion>> VersionsAsync(string project, CancellationToken ct = default)
    {
        var json = await downloads.JsonAsync($"{Api}/project/{Uri.EscapeDataString(project)}/version", ct);
        return json.AsArray().Select(x => new ModVersion(x!["id"]!.ToString(), x["name"]!.ToString(), x["version_number"]!.ToString(),
            (x["game_versions"] as JsonArray ?? new()).Select(v => v!.ToString()).ToArray(),
            (x["loaders"] as JsonArray ?? new()).Select(v => v!.ToString()).ToArray(),
            (x["files"] as JsonArray ?? new()).Select(f => new ModFile(f!["filename"]!.ToString(), f["url"]!.ToString(),
                f["hashes"]?["sha1"]?.ToString(), f["hashes"]?["sha512"]?.ToString())).ToArray())).ToArray();
    }

    public async Task InstallFileAsync(ModFile file, string directory, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(file.Url)) throw new NotSupportedException("作者未允许直接下载，请在 CurseForge 网站获取此文件。");
        LauncherStore.ValidateName(file.Name);
        string dest = LauncherStore.SafeJoin(directory, file.Name);
        await downloads.FileAsync(file.Url, dest, file.Sha512 ?? file.Sha1, file.Sha512 is not null ? "sha512" : "sha1", ct);
    }

    public async Task<string> ImportPackAsync(string archivePath, string root, string name, MinecraftService minecraft,
        IProgress<string>? progress = null, CancellationToken ct = default, InstallerLoaders? loaders = null, string? javaPath = null)
    {
        using var zip = ZipFile.OpenRead(archivePath);
        var indexEntry = zip.GetEntry("modrinth.index.json") ?? throw new InvalidDataException("缺少 Modrinth 整合包索引。");
        using var reader = new StreamReader(indexEntry.Open());
        var index = JsonNode.Parse(await reader.ReadToEndAsync(ct))!;
        var deps = index["dependencies"]!;
        if (deps["quilt-loader"] is not null) throw new NotSupportedException("暂不支持 Quilt 整合包。");
        string version = deps["minecraft"]!.ToString();
        var versions = await minecraft.VersionsAsync(ct);
        var game = versions.FirstOrDefault(v => v.Id == version) ?? throw new InvalidDataException("找不到游戏版本。");
        string? forge = deps["forge"]?.ToString();
        string? neo = deps["neoforge"]?.ToString();
        GameInstance instance;
        if (forge is not null || neo is not null)
        {
            if (loaders is null || javaPath is null) throw new InvalidOperationException("导入此整合包需要 Java。");
            string loader = forge is not null ? "Forge" : "NeoForge";
            string loaderVersion = forge is not null ? version + "-" + forge : neo!;
            instance = await loaders.InstallAsync(root, game, name, loader, loaderVersion, javaPath, progress, ct);
        }
        else
            instance = await minecraft.InstallAsync(root, game, name, deps["fabric-loader"] is not null, progress, ct,
                deps["fabric-loader"]?.ToString());
        try
        {
            foreach (var file in index["files"] as JsonArray ?? new())
            {
                ct.ThrowIfCancellationRequested();
                if (file?["env"]?["client"]?.ToString() == "unsupported") continue;
                string relative = file!["path"]!.ToString();
                string dest = PackDestination(instance.Directory, name, relative);
                string url = file["downloads"]![0]!.ToString();
                string? hash = file["hashes"]?["sha512"]?.ToString() ?? file["hashes"]?["sha1"]?.ToString();
                bool sha512 = file["hashes"]?["sha512"] is not null;
                await downloads.FileAsync(url, dest, hash, sha512 ? "sha512" : "sha1", ct);
            }
            foreach (var entry in zip.Entries)
            {
                string? relative = entry.FullName.StartsWith("overrides/", StringComparison.Ordinal) ? entry.FullName[10..] :
                    entry.FullName.StartsWith("client-overrides/", StringComparison.Ordinal) ? entry.FullName[17..] : null;
                if (string.IsNullOrEmpty(relative) || entry.Name.Length == 0) continue;
                // Pack overrides may contain game data, never the launcher's version metadata.
                string dest = PackDestination(instance.Directory, name, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, true);
            }
            progress?.Report("整合包导入完成：" + name);
            return name;
        }
        catch
        {
            // Only remove the new instance created by this import.
            Directory.Delete(instance.Directory, true);
            throw;
        }
    }
    internal static string PackDestination(string root, string name, string relative)
    {
        string first = relative.Split('/', '\\')[0];
        if (new[] { "natives", "pcl-instance.json", name + ".json", name + ".jar" }
            .Contains(first, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("整合包覆盖了实例元数据。");
        return LauncherStore.SafeJoin(root, relative);
    }

}
