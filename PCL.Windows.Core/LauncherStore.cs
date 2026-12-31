using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pcl.Windows.Core;

public sealed class LauncherSettings
{
    public string GameRoot { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCL-Community", ".minecraft");
    public string JavaPath { get; set; } = "";
    public int MemoryMb { get; set; } = 4096;
    public string PlayerName { get; set; } = "Steve";
    public string AccountMode { get; set; } = "离线";
    public string? SelectedInstance { get; set; }
    public string? MicrosoftProfileId { get; set; }
    public string? MicrosoftProfileName { get; set; }
}

public sealed class LauncherStore
{
    public string DataDirectory { get; }
    public string SettingsPath => Path.Combine(DataDirectory, "settings.json");
    public LauncherStore(string? directory = null)
    {
        DataDirectory = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCL-Community");
        Directory.CreateDirectory(DataDirectory);
    }

    public LauncherSettings Load()
    {
        if (!File.Exists(SettingsPath)) return new();
        return JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(SettingsPath)) ?? new();
    }

    public void Save(LauncherSettings settings) => WriteAtomic(SettingsPath, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));

    public static void WriteAtomic(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, contents); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static string ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.StartsWith('.') ||
            name.IndexOfAny("<>:\"/\\|?*".ToCharArray()) >= 0 || name.Any(char.IsControl) ||
            name.EndsWith('.') || Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase))
            throw new ArgumentException("实例名称包含 Windows 不允许的字符或保留名称。");
        return name;
    }

    public static string SafeJoin(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':') ||
            relative.Split('/', '\\').Any(p => p == ".." || p == "."))
            throw new InvalidDataException("路径无效。");
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(fullRoot, relative.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("路径超出目录。");
        return full;
    }

    public static IReadOnlyList<string> FindJava()
    {
        var candidates = new List<string>();
        string? javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrEmpty(javaHome)) candidates.Add(Path.Combine(javaHome, "bin", "java.exe"));
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
        foreach (var vendor in new[] { "Java", "Eclipse Adoptium", "Microsoft", "Zulu", "Amazon Corretto", "BellSoft", "Semeru" })
        {
            string parent = Path.Combine(root, vendor);
            if (Directory.Exists(parent))
                foreach (string dir in Directory.GetDirectories(parent))
                    candidates.Add(Path.Combine(dir, "bin", "java.exe"));
        }
        foreach (string path in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            if (!string.IsNullOrWhiteSpace(path)) candidates.Add(Path.Combine(path.Trim('"'), "java.exe"));
        return candidates.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
