using System.IO.Compression;
using System.Text.Json.Nodes;

namespace Pcl.Windows.Core;

public sealed class CursePackImport
{
    private readonly MinecraftService minecraft;
    private readonly InstallerLoaders loaders;
    private readonly CurseForgeService curse;
    private readonly ModService mods;
    public CursePackImport(MinecraftService minecraft, InstallerLoaders loaders, CurseForgeService curse, ModService mods)
    { this.minecraft = minecraft; this.loaders = loaders; this.curse = curse; this.mods = mods; }

    public async Task<string> ImportAsync(string archive, string root, string name, string java, string key, IProgress<string>? progress, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("请先保存 CurseForge API 密钥。");
        using var zip = ZipFile.OpenRead(archive);
        var entry = zip.GetEntry("manifest.json") ?? throw new InvalidDataException("缺少 CurseForge 整合包清单。");
        using var reader = new StreamReader(entry.Open());
        var manifest = JsonNode.Parse(await reader.ReadToEndAsync(ct))!;
        string version = manifest["minecraft"]?["version"]?.ToString() ?? throw new InvalidDataException("缺少游戏版本。");
        var available = await minecraft.VersionsAsync(ct);
        var game = available.FirstOrDefault(v => v.Id == version) ?? throw new InvalidDataException("找不到游戏版本。");
        var loader = (manifest["minecraft"]?["modLoaders"] as JsonArray)?.FirstOrDefault(x => x?["primary"]?.GetValue<bool>() == true)
            ?? (manifest["minecraft"]?["modLoaders"] as JsonArray)?.FirstOrDefault();
        string loaderId = loader?["id"]?.ToString() ?? "";
        GameInstance instance;
        if (loaderId.StartsWith("fabric-"))
            instance = await minecraft.InstallAsync(root, game, name, true, progress, ct, loaderId[7..]);
        else if (loaderId.StartsWith("forge-") || loaderId.StartsWith("neoforge-"))
        {
            bool neo = loaderId.StartsWith("neoforge-");
            string lv = neo ? loaderId[9..] : version + "-" + loaderId[6..];
            instance = await loaders.InstallAsync(root, game, name, neo ? "NeoForge" : "Forge", lv, java, progress, ct);
        }
        else if (loaderId.Length == 0) instance = await minecraft.InstallAsync(root, game, name, false, progress, ct);
        else throw new NotSupportedException("不支持此整合包加载器。");
        try
        {
            foreach (var file in manifest["files"] as JsonArray ?? new())
            {
                ct.ThrowIfCancellationRequested();
                if (file?["required"]?.GetValue<bool>() == false) continue;
                int project = int.Parse(file!["projectID"]!.ToString()), id = int.Parse(file["fileID"]!.ToString());
                var mod = await curse.FileAsync(project, id, key, ct);
                await mods.InstallFileAsync(mod, Path.Combine(instance.Directory, "mods"), ct);
            }
            string prefix = (manifest["overrides"]?.ToString() ?? "overrides").TrimEnd('/') + "/";
            if (prefix != "overrides/") throw new NotSupportedException("不支持自定义覆盖目录。");
            foreach (var item in zip.Entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.Ordinal) && e.Name.Length > 0))
            {
                ct.ThrowIfCancellationRequested();
                string dest = ModService.PackDestination(instance.Directory, name, item.FullName[prefix.Length..]);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                item.ExtractToFile(dest, true);
            }
            progress?.Report("整合包导入完成：" + name);
            return name;
        }
        catch { Directory.Delete(instance.Directory, true); throw; }
    }
}
