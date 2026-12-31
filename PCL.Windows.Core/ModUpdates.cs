using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pcl.Windows.Core;

public sealed record ModUpdate(string OldFile, string OldVersion, string NewVersion, ModFile File);
public sealed record UpdateBackup(string OldName, string NewName, string BackupName, string NewSha1);

public sealed class ModUpdates
{
    private readonly Downloads downloads;
    private readonly ModService mods;
    public ModUpdates(Downloads downloads, ModService mods) { this.downloads = downloads; this.mods = mods; }

    public async Task<IReadOnlyList<ModUpdate>> CheckAsync(GameInstance instance, CancellationToken ct)
    {
        string folder = Path.Combine(instance.Directory, "mods");
        if (!Directory.Exists(folder)) return Array.Empty<ModUpdate>();
        string? loader = instance.Loader.StartsWith("Fabric") ? "fabric" :
            instance.Loader.StartsWith("NeoForge") ? "neoforge" : instance.Loader.StartsWith("Forge") ? "forge" : null;
        if (loader is null) return Array.Empty<ModUpdate>();
        var result = new System.Collections.Concurrent.ConcurrentBag<ModUpdate>();
        await Parallel.ForEachAsync(Directory.GetFiles(folder, "*.jar"), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
            async (file, token) =>
            {
                string hash;
                using (var stream = File.OpenRead(file)) hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(stream)).ToLowerInvariant();
                JsonNode current;
                try { current = await downloads.JsonAsync($"https://api.modrinth.com/v2/version_file/{hash}?algorithm=sha1", token); }
                catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { return; }
                string project = current["project_id"]!.ToString();
                string currentId = current["id"]!.ToString();
                var list = await downloads.JsonAsync($"https://api.modrinth.com/v2/project/{project}/version", token);
                var compatible = list.AsArray().Where(v => v!["game_versions"]!.AsArray().Any(x => x!.ToString() == instance.GameVersion) &&
                    v["loaders"]!.AsArray().Any(x => x!.ToString() == loader))
                    .OrderByDescending(v => DateTimeOffset.Parse(v!["date_published"]!.ToString())).ToArray();
                var latest = compatible.FirstOrDefault();
                if (latest is null || latest["id"]!.ToString() == currentId ||
                    DateTimeOffset.Parse(latest["date_published"]!.ToString()) <= DateTimeOffset.Parse(current["date_published"]!.ToString())) return;
                var files = latest["files"]!.AsArray();
                var f = files.FirstOrDefault(x => x?["primary"]?.GetValue<bool>() == true) ?? files.FirstOrDefault();
                if (f is null) return;
                var modFile = new ModFile(f["filename"]!.ToString(), f["url"]!.ToString(),
                    f["hashes"]?["sha1"]?.ToString(), f["hashes"]?["sha512"]?.ToString());
                if (!modFile.Name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) return;
                result.Add(new(Path.GetFileName(file), current["version_number"]!.ToString(), latest["version_number"]!.ToString(), modFile));
            });
        return result.OrderBy(x => x.OldFile).ToArray();
    }

    public async Task<IReadOnlyList<ModUpdate>> CheckCurseAsync(GameInstance instance, CurseForgeService curse, string key,
        IReadOnlyList<ModUpdate> existing, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key)) return Array.Empty<ModUpdate>();
        string folder = Path.Combine(instance.Directory, "mods");
        if (!Directory.Exists(folder)) return Array.Empty<ModUpdate>();
        string? loader = instance.Loader.StartsWith("Fabric") ? "fabric" :
            instance.Loader.StartsWith("NeoForge") ? "neoforge" : instance.Loader.StartsWith("Forge") ? "forge" : null;
        if (loader is null) return Array.Empty<ModUpdate>();
        var files = Directory.GetFiles(folder, "*.jar").Where(f => !existing.Any(e => e.OldFile == Path.GetFileName(f)))
            .Select(f => (Path: f, Fingerprint: CurseForgeService.Fingerprint(f))).ToArray();
        if (files.Length == 0) return Array.Empty<ModUpdate>();
        var matches = await curse.MatchAsync(files.Select(f => f.Fingerprint).Distinct(), key, ct);
        var result = new List<ModUpdate>();
        foreach (var file in files)
        {
            if (!matches.TryGetValue(file.Fingerprint, out var match)) continue;
            var versions = await curse.VersionsAsync(match.Project, key, ct);
            var latest = versions.Where(v => v.GameVersions.Contains(instance.GameVersion) && v.Loaders.Contains(loader) &&
                int.TryParse(v.Id, out int id) && int.TryParse(match.File, out int oldId) && id > oldId)
                .OrderByDescending(v => int.Parse(v.Id)).FirstOrDefault();
            if (latest?.Files.FirstOrDefault() is ModFile candidate && !string.IsNullOrWhiteSpace(candidate.Url))
                result.Add(new(Path.GetFileName(file.Path), match.File, latest.Number, candidate));
        }
        return result;
    }

    public async Task ApplyAsync(GameInstance instance, IReadOnlyList<ModUpdate> updates, CancellationToken ct)
    {
        string modsDir = Path.Combine(instance.Directory, "mods");
        string backups = Path.Combine(instance.Directory, ".pcl-mod-backups");
        Directory.CreateDirectory(backups);
        string batch = Path.Combine(backups, DateTime.UtcNow.ToString("yyyyMMddHHmmssffff") + "-" + Guid.NewGuid().ToString("N"));
        string stage = Path.Combine(batch, "stage");
        Directory.CreateDirectory(stage);
        var records = new List<UpdateBackup>();
        try
        {
            foreach (var update in updates)
            {
                LauncherStore.ValidateName(update.OldFile);
                LauncherStore.ValidateName(update.File.Name);
                string dest = LauncherStore.SafeJoin(modsDir, update.File.Name);
                if (File.Exists(dest) && !update.File.Name.Equals(update.OldFile, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("目标文件已存在：" + update.File.Name);
                if (File.Exists(Path.Combine(stage, update.File.Name))) throw new IOException("更新文件名重复。");
                await mods.InstallFileAsync(update.File, stage, ct);
            }
            ct.ThrowIfCancellationRequested();
            foreach (var update in updates)
            {
                string backupName = Guid.NewGuid().ToString("N") + ".jar";
                string staged = Path.Combine(stage, update.File.Name);
                string newHash;
                using (var stream = File.OpenRead(staged))
                    newHash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(stream)).ToLowerInvariant();
                var record = new UpdateBackup(update.OldFile, update.File.Name, backupName, newHash);
                File.Move(LauncherStore.SafeJoin(modsDir, update.OldFile), Path.Combine(batch, backupName));
                records.Add(record);
                File.Move(Path.Combine(stage, update.File.Name), LauncherStore.SafeJoin(modsDir, update.File.Name));
            }
            LauncherStore.WriteAtomic(Path.Combine(batch, "manifest.json"), JsonSerializer.Serialize(records));
            Directory.Delete(stage, true);
        }
        catch
        {
            Rollback(modsDir, batch, records);
            Directory.Delete(batch, true);
            throw;
        }
    }

    private static void Rollback(string modsDir, string batch, IEnumerable<UpdateBackup> records)
    {
        foreach (var record in records.Reverse())
        {
            string old = LauncherStore.SafeJoin(modsDir, record.OldName);
            string newer = LauncherStore.SafeJoin(modsDir, record.NewName);
            string backup = LauncherStore.SafeJoin(batch, record.BackupName);
            if (File.Exists(newer))
            {
                if (!Downloads.HashMatches(newer, record.NewSha1))
                    throw new IOException("文件已改变，备份保留在：" + batch);
                File.Delete(newer);
            }
            if (File.Exists(backup)) File.Move(backup, old);
        }
    }

    public void UndoLatest(GameInstance instance)
    {
        string backups = Path.Combine(instance.Directory, ".pcl-mod-backups");
        if (!Directory.Exists(backups)) throw new IOException("没有更新备份。");
        string? batch = Directory.GetDirectories(backups).Where(d => File.Exists(Path.Combine(d, "manifest.json")))
            .OrderByDescending(d => d, StringComparer.Ordinal).FirstOrDefault();
        if (batch is null) throw new IOException("没有更新备份。");
        var records = JsonSerializer.Deserialize<List<UpdateBackup>>(File.ReadAllText(Path.Combine(batch, "manifest.json"))) ?? throw new InvalidDataException();
        string modsDir = Path.Combine(instance.Directory, "mods");
        foreach (var record in records)
        {
            if (!File.Exists(LauncherStore.SafeJoin(batch, record.BackupName))) throw new IOException("备份文件缺失。");
            string current = LauncherStore.SafeJoin(modsDir, record.NewName);
            if (File.Exists(current) && !Downloads.HashMatches(current, record.NewSha1))
                throw new IOException("更新后的文件已被修改，无法自动撤回：" + record.NewName);
            if (!record.OldName.Equals(record.NewName, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(LauncherStore.SafeJoin(modsDir, record.OldName))) throw new IOException("原文件名已被占用：" + record.OldName);
        }
        Rollback(modsDir, batch, records);
        Directory.Delete(batch, true);
    }
}
