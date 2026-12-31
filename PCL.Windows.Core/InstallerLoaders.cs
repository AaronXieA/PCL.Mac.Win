using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace Pcl.Windows.Core;

public sealed class InstallerLoaders
{
    private readonly Downloads downloads;
    private readonly MinecraftService minecraft;
    public InstallerLoaders(Downloads downloads, MinecraftService minecraft) { this.downloads = downloads; this.minecraft = minecraft; }

    public async Task<IReadOnlyList<string>> VersionsAsync(string loader, string gameVersion, CancellationToken ct)
    {
        string url = loader switch
        {
            "Forge" => "https://maven.minecraftforge.net/net/minecraftforge/forge/maven-metadata.xml",
            "NeoForge" => "https://maven.neoforged.net/releases/net/neoforged/neoforge/maven-metadata.xml",
            _ => throw new ArgumentException("未知加载器。")
        };
        var doc = XDocument.Parse(await downloads.TextAsync(url, ct));
        var versions = doc.Descendants("version").Select(x => x.Value);
        if (loader == "Forge") versions = versions.Where(v => v.StartsWith(gameVersion + "-", StringComparison.Ordinal));
        else
        {
            var parts = gameVersion.Split('.');
            if (parts.Length < 2 || parts[0] != "1" || !int.TryParse(parts[1], out int minor) ||
                (parts.Length > 2 && !int.TryParse(parts[2], out _))) return Array.Empty<string>();
            string prefix = minor + "." + (parts.Length > 2 ? parts[2] : "0") + ".";
            versions = versions.Where(v => v.StartsWith(prefix, StringComparison.Ordinal));
        }
        return versions.Reverse().ToArray();
    }

    public async Task<GameInstance> InstallAsync(string root, GameVersion game, string name, string loader, string version,
        string javaPath, IProgress<string>? progress, CancellationToken ct)
    {
        if (!File.Exists(javaPath)) throw new FileNotFoundException("请先在设置中选择 Java。");
        if (loader is not ("Forge" or "NeoForge") || version.Any(c => !char.IsLetterOrDigit(c) && c != '.' && c != '-' && c != '+'))
            throw new ArgumentException("加载器版本无效。");
        var available = await VersionsAsync(loader, game.Id, ct);
        if (!available.Contains(version)) throw new ArgumentException("该加载器版本与游戏版本不匹配。");
        var instance = await minecraft.InstallAsync(root, game, name, false, progress, ct);
        string temp = Path.Combine(root, ".loader-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            string baseDir = Path.Combine(temp, "versions", game.Id);
            Directory.CreateDirectory(baseDir);
            string manifestPath = Path.Combine(instance.Directory, name + ".json");
            var parent = JsonNode.Parse(await File.ReadAllTextAsync(manifestPath, ct))!;
            parent["id"] = game.Id;
            await File.WriteAllTextAsync(Path.Combine(baseDir, game.Id + ".json"), parent.ToJsonString(), ct);
            File.Copy(Path.Combine(instance.Directory, name + ".jar"), Path.Combine(baseDir, game.Id + ".jar"));
            await File.WriteAllTextAsync(Path.Combine(temp, "launcher_profiles.json"), "{\"profiles\":{}}", ct);
            string url = loader == "Forge"
                ? $"https://maven.minecraftforge.net/net/minecraftforge/forge/{version}/forge-{version}-installer.jar"
                : $"https://maven.neoforged.net/releases/net/neoforged/neoforge/{version}/neoforge-{version}-installer.jar";
            string installer = Path.Combine(temp, "installer.jar");
            string sha1 = (await downloads.TextAsync(url + ".sha1", ct)).Trim().Split(' ')[0];
            if (sha1.Length != 40 || !sha1.All(Uri.IsHexDigit)) throw new InvalidDataException("安装器校验值无效。");
            progress?.Report("下载 " + loader + " 安装器");
            await downloads.FileAsync(url, installer, sha1, ct: ct);
            var info = new ProcessStartInfo(javaPath)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                RedirectStandardError = true, WorkingDirectory = temp
            };
            info.ArgumentList.Add("-jar"); info.ArgumentList.Add(installer);
            info.ArgumentList.Add("--installClient"); info.ArgumentList.Add(temp);
            progress?.Report("运行 " + loader + " 官方安装器");
            using var process = Process.Start(info) ?? throw new IOException("无法启动安装器。");
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            try { await process.WaitForExitAsync(ct); }
            catch (OperationCanceledException) { if (!process.HasExited) process.Kill(true); throw; }
            string stdout = await output; string stderr = await error;
            if (process.ExitCode != 0) throw new IOException("加载器安装失败：" + Tail(stderr + "\n" + stdout));
            string versionDir = Path.Combine(temp, "versions");
            JsonNode? child = null;
            foreach (string dir in Directory.GetDirectories(versionDir))
            {
                string id = Path.GetFileName(dir);
                string json = Path.Combine(dir, id + ".json");
                if (id == game.Id || !File.Exists(json)) continue;
                var candidate = JsonNode.Parse(await File.ReadAllTextAsync(json, ct));
                if (candidate?["inheritsFrom"]?.ToString() == game.Id) { child = candidate; break; }
            }
            if (child is null) throw new InvalidDataException("安装器未生成可识别的版本清单：" + Tail(stdout));
            string libRoot = Path.Combine(temp, "libraries");
            if (Directory.Exists(libRoot))
            {
                foreach (string file in Directory.GetFiles(libRoot, "*", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    string dest = LauncherStore.SafeJoin(Path.Combine(root, "libraries"), Path.GetRelativePath(libRoot, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    if (!File.Exists(dest)) File.Copy(file, dest);
                }
            }
            var merged = MinecraftService.MergeManifest(parent, child);
            merged["id"] = name;
            await minecraft.InstallLibrariesAsync(root, merged, instance.Directory, progress, ct);
            LauncherStore.WriteAtomic(manifestPath, merged.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            string label = loader + " " + version;
            LauncherStore.WriteAtomic(Path.Combine(instance.Directory, "pcl-instance.json"), JsonSerializer.Serialize(new { GameVersion = game.Id, Loader = label }));
            return instance with { Loader = label };
        }
        catch
        {
            Directory.Delete(instance.Directory, true);
            throw;
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }

    private static string Tail(string text) => text.Length > 1500 ? text[^1500..] : text;
}
