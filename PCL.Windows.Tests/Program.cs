using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pcl.Windows.Core;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
static void Throws<T>(Action action) where T : Exception
{
    try { action(); } catch (T) { return; }
    throw new Exception("Expected " + typeof(T).Name);
}
static string Sha(byte[] bytes) => Convert.ToHexString(SHA1.HashData(bytes)).ToLowerInvariant();
static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
static byte[] Zip(string name, string value)
{
    using var memory = new MemoryStream();
    using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
    using (var writer = new StreamWriter(zip.CreateEntry(name).Open())) writer.Write(value);
    return memory.ToArray();
}

string temp = Path.Combine(Path.GetTempPath(), "pcl-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
try
{
    Check(LauncherUpdates.TryVersion("v0.2.0", out var releaseVersion) && releaseVersion > new Version(0, 1, 0), "Release version");
    Check(!LauncherUpdates.TryVersion("vbad", out _), "Invalid release version");
    Check(GameLauncher.OfflinePlayer("Notch").Id == "b50ad385829d3141a2167e7d7539ba7f", "Offline UUID");
    Throws<ArgumentException>(() => GameLauncher.OfflinePlayer("a"));
    foreach (string name in new[] { "..", "CON", "aux.txt", "a/b", "bad:", "trailing.", " leading" })
        Throws<ArgumentException>(() => LauncherStore.ValidateName(name));
    Throws<InvalidDataException>(() => LauncherStore.SafeJoin(temp, "../escape"));
    Throws<InvalidDataException>(() => LauncherStore.SafeJoin(temp, @"C:\escape"));
    Throws<InvalidDataException>(() => LauncherStore.SafeJoin(temp, @"mods\..\escape"));
    Check(VersionRules.MavenPath("a.b:c:1:natives-windows@jar") == "a/b/c/1/c-1-natives-windows.jar", "Maven path");
    Check(VersionRules.Allowed(null), "Unrestricted rule");
    Check(!VersionRules.Allowed(JsonNode.Parse("""[{"action":"allow","os":{"name":"osx"}}]""")), "OS restriction");
    Check(VersionRules.Allowed(JsonNode.Parse("""[{"action":"allow"},{"action":"disallow","os":{"name":"osx"}}]""")), "Rule order");
    Check(!VersionRules.Allowed(JsonNode.Parse("""[{"action":"allow","features":{"is_demo_user":true}}]""")), "Feature restriction");
    Check(GameLauncher.Tokenize("""--name "hello world" --flag 'two words' plain""").SequenceEqual(new[] { "--name", "hello world", "--flag", "two words", "plain" }), "Legacy tokens");

    var blobs = new Dictionary<string, byte[]>();
    void Add(string path, byte[] data) => blobs[path] = data;
    void Json(string path, object obj) => Add(path, JsonSerializer.SerializeToUtf8Bytes(obj));
    byte[] client = Bytes("client"), library = Bytes("library"), native = Zip("lwjgl.dll", "native"), asset = Bytes("asset"), log = Bytes("logging");
    string assetHash = Sha(asset);
    Add("/client", client); Add("/library", library); Add("/native", native); Add("/asset", asset); Add("/logging", log);
    string url = "https://example.test";
    Json("/index", new { objects = new Dictionary<string, object> { ["sound/test"] = new { hash = assetHash, size = asset.Length } } });
    var manifest = new
    {
        id = "1.20.1", mainClass = "example.Main", downloads = new { client = new { url = url + "/client", sha1 = Sha(client) } },
        assetIndex = new { id = "test", url = url + "/index" },
        libraries = new object[] {
            new { name = "a:b:1", downloads = new { artifact = new { path = "a/b/1/b-1.jar", url = url + "/library", sha1 = Sha(library) },
                classifiers = new Dictionary<string, object> { ["natives-windows"] = new { path = "a/b/1/b-1-natives-windows.jar", url = url + "/native", sha1 = Sha(native) } } },
                natives = new Dictionary<string, string> { ["windows"] = "natives-windows" } }
        },
        arguments = new { jvm = new[] { "-cp", "${classpath}" }, game = new[] { "--username", "${auth_player_name}" } },
        logging = new { client = new { argument = "-Dlog=${path}", file = new { id = "log.xml", url = url + "/logging", sha1 = Sha(log) } } }
    };
    Json("/manifest", manifest);
    Json("/v2/versions/loader/1.20.1", new[] { new { loader = new { version = "0.16.0", stable = true } } });
    Json("/v2/versions/loader/1.20.1/0.16.0/profile/json", new { mainClass = "fabric.Main", libraries = Array.Empty<object>(), arguments = new { game = new[] { "--fabric" } } });
    blobs["/mcasset"] = asset;
    using var http = new HttpClient(new FakeHandler(blobs, assetHash));
    var downloads = new Downloads(http);
    var service = new MinecraftService(downloads);
    var game = new GameVersion("1.20.1", "release", url + "/manifest", Sha(blobs["/manifest"]));
    var instance = await service.InstallAsync(temp, game, "Test", true);
    Check(instance.Loader == "Fabric 0.16.0", "Fabric metadata");
    Check(File.ReadAllText(Path.Combine(instance.Directory, "Test.jar")) == "client", "Client installed");
    Check(File.ReadAllText(Path.Combine(instance.Directory, "natives", "lwjgl.dll")) == "native", "Native extracted");
    Check(File.ReadAllText(Path.Combine(temp, "assets", "objects", assetHash[..2], assetHash)) == "asset", "Asset installed");
    Check(File.Exists(Path.Combine(temp, "assets", "log_configs", "log.xml")), "Logging installed");
    var merged = JsonNode.Parse(File.ReadAllText(Path.Combine(instance.Directory, "Test.json")))!;
    Check(merged["mainClass"]!.ToString() == "fabric.Main", "Merged main class");
    Check(merged["arguments"]!["game"]!.AsArray().Count == 3, "Merged arguments");
    Check(MinecraftService.Instances(temp).Count == 1, "Instance discovery");
    try { await service.InstallAsync(temp, game, "Test", false); throw new Exception("Duplicate allowed"); }
    catch (IOException) { }
    try { await downloads.FileAsync(url + "/client", Path.Combine(temp, "bad"), new string('0', 40)); throw new Exception("Hash accepted"); }
    catch (InvalidDataException) { }
    Check(!File.Exists(Path.Combine(temp, "bad")), "Failed download cleaned up");
    using var cancel = new CancellationTokenSource(); cancel.Cancel();
    try { await service.InstallAsync(temp, game, "Cancelled", false, ct: cancel.Token); throw new Exception("Cancellation ignored"); }
    catch (OperationCanceledException) { }
    Check(!Directory.Exists(Path.Combine(temp, "versions", "Cancelled")), "Cancelled install cleaned up");

    string modDir = Path.Combine(instance.Directory, "mods"); Directory.CreateDirectory(modDir);
    File.WriteAllText(Path.Combine(modDir, "old.jar"), "old");
    Add("/newmod", Bytes("new"));
    var modService = new ModService(downloads);
    var updater = new ModUpdates(downloads, modService);
    await updater.ApplyAsync(instance, new[] { new ModUpdate("old.jar", "1", "2",
        new ModFile("new.jar", url + "/newmod", Sha(Bytes("new")), null)) }, CancellationToken.None);
    Check(File.ReadAllText(Path.Combine(modDir, "new.jar")) == "new" && !File.Exists(Path.Combine(modDir, "old.jar")), "Update applied");
    File.WriteAllText(Path.Combine(modDir, "new.jar"), "changed");
    Throws<IOException>(() => updater.UndoLatest(instance));
    Check(File.ReadAllText(Path.Combine(modDir, "new.jar")) == "changed", "Undo preserves modified file");
    File.WriteAllText(Path.Combine(modDir, "new.jar"), "new");
    updater.UndoLatest(instance);
    Check(File.ReadAllText(Path.Combine(modDir, "old.jar")) == "old" && !File.Exists(Path.Combine(modDir, "new.jar")), "Update undone");
    string fingerprintA = Path.Combine(temp, "fingerprint-a"), fingerprintB = Path.Combine(temp, "fingerprint-b");
    File.WriteAllText(fingerprintA, "a b\nc\td"); File.WriteAllText(fingerprintB, "abcd");
    Check(CurseForgeService.Fingerprint(fingerprintA) == CurseForgeService.Fingerprint(fingerprintB), "CurseForge whitespace normalization");
    string pack = Path.Combine(temp, "export.mrpack");
    await new PackExport(downloads).ExportAsync(instance, pack, PackFormat.Modrinth, null, CancellationToken.None);
    using (var zip = ZipFile.OpenRead(pack))
    {
        Check(zip.GetEntry("modrinth.index.json") is not null, "Pack index");
        Check(zip.GetEntry("overrides/mods/old.jar") is not null, "Unmatched mod override");
    }
    await new PackExport(downloads).ExportAsync(instance, Path.Combine(temp, "export.zip"), PackFormat.Zip, null, CancellationToken.None);
    Console.WriteLine("All offline tests passed.");

    if (args.Contains("--online"))
    {
        using var live = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        live.DefaultRequestHeaders.UserAgent.ParseAdd("PCL-Windows-Community/0.1");
        var d = new Downloads(live);
        var versions = await new MinecraftService(d).VersionsAsync();
        var java = await new JavaRuntimes(d).ReleasesAsync(CancellationToken.None);
        Check(versions.Count > 0 && java.Count > 0, "Online metadata");
        Console.WriteLine($"Online metadata passed: {versions.Count} game versions, {java.Count} Java releases.");
    }
}
finally { Directory.Delete(temp, true); }

sealed class FakeHandler(Dictionary<string, byte[]> blobs, string assetHash) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string path = request.RequestUri!.AbsolutePath;
        if (request.RequestUri.Host == "resources.download.minecraft.net" && path == "/" + assetHash[..2] + "/" + assetHash) path = "/mcasset";
        return Task.FromResult(blobs.TryGetValue(path, out var bytes)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
