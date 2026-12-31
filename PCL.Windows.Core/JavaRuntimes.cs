using System.Text.Json.Nodes;

namespace Pcl.Windows.Core;

public sealed record JavaRelease(string Component, string Version, string ManifestUrl, string Sha1)
{
    public string Display => Component + " · " + Version;
}

public sealed class JavaRuntimes
{
    private readonly Downloads downloads;
    public JavaRuntimes(Downloads downloads) => this.downloads = downloads;
    private const string Index = "https://launchermeta.mojang.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json";

    public async Task<IReadOnlyList<JavaRelease>> ReleasesAsync(CancellationToken ct)
    {
        var index = await downloads.JsonAsync(Index, ct);
        var platform = index["windows-x64"]?.AsObject() ?? throw new InvalidDataException("没有 Windows x64 Java 清单。");
        return platform.Where(p => p.Key != "minecraft-java-exe" && p.Value is JsonArray)
            .SelectMany(p => p.Value!.AsArray().Select(v => new JavaRelease(p.Key, v!["version"]!["name"]!.ToString(),
                v["manifest"]!["url"]!.ToString(), v["manifest"]!["sha1"]!.ToString()))).ToArray();
    }

    public async Task<string> InstallAsync(JavaRelease release, string root, IProgress<string>? progress, CancellationToken ct)
    {
        LauncherStore.ValidateName(release.Component); LauncherStore.ValidateName(release.Version);
        Directory.CreateDirectory(root);
        string final = Path.Combine(root, release.Component + "-" + release.Version);
        string java = Path.Combine(final, "bin", "java.exe");
        if (File.Exists(java)) return java;
        if (Directory.Exists(final)) throw new IOException("目标目录已存在且不完整，请检查后手动清理。");
        string temp = Path.Combine(root, ".java-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string manifestFile = Path.Combine(temp, "manifest.json");
            await downloads.FileAsync(release.ManifestUrl, manifestFile, release.Sha1, ct: ct);
            var json = JsonNode.Parse(await File.ReadAllTextAsync(manifestFile, ct))!;
            File.Delete(manifestFile);
            var files = json["files"]!.AsObject().ToArray();
            progress?.Report($"下载 Java 文件（{files.Length}）");
            await Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = ct }, async (pair, token) =>
            {
                string dest = LauncherStore.SafeJoin(temp, pair.Key);
                string? type = pair.Value?["type"]?.ToString();
                if (type == "directory") { Directory.CreateDirectory(dest); return; }
                if (type != "file") throw new NotSupportedException("Java 清单包含不支持的链接类型。");
                var raw = pair.Value!["downloads"]!["raw"]!;
                await downloads.FileAsync(raw["url"]!.ToString(), dest, raw["sha1"]!.ToString(), ct: token);
            });
            if (!File.Exists(Path.Combine(temp, "bin", "java.exe"))) throw new InvalidDataException("Java 安装包缺少 java.exe。");
            Directory.Move(temp, final);
            return java;
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }
}
