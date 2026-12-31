using System.Text.Json.Nodes;

namespace Pcl.Windows.Core;

public static class VersionRules
{
    public static bool Allowed(JsonNode? rules, string os = "windows", string arch = "x86_64", string? osVersion = null,
        IReadOnlyDictionary<string, bool>? features = null)
    {
        if (rules is not JsonArray array || array.Count == 0) return true;
        bool allowed = false;
        foreach (JsonNode? rule in array)
        {
            if (rule is not JsonObject) continue;
            var system = rule["os"];
            if (system?["name"] is JsonNode name && name.ToString() != os) continue;
            if (system?["arch"] is JsonNode architecture && architecture.ToString() != arch) continue;
            if (system?["version"] is JsonNode version && (osVersion is null ||
                !System.Text.RegularExpressions.Regex.IsMatch(osVersion, version.ToString()))) continue;
            if (rule["features"] is JsonObject featureRules && featureRules.Any(p =>
                (features?.GetValueOrDefault(p.Key) ?? false) != (p.Value?.GetValue<bool>() ?? false))) continue;
            allowed = rule["action"]?.ToString() == "allow";
        }
        return allowed;
    }

    public static IEnumerable<string> Arguments(JsonNode? list)
    {
        if (list is not JsonArray array) yield break;
        foreach (var item in array)
        {
            if (item is JsonValue) { yield return item.ToString(); continue; }
            if (item is not JsonObject || !Allowed(item["rules"], osVersion: Environment.OSVersion.Version.ToString())) continue;
            var value = item["value"];
            if (value is JsonArray values) { foreach (var v in values) if (v is not null) yield return v.ToString(); }
            else if (value is not null) yield return value.ToString();
        }
    }

    public static string MavenPath(string coordinate)
    {
        string[] extParts = coordinate.Split('@', 2);
        string[] parts = extParts[0].Split(':');
        if (parts.Length is < 3 or > 4 || parts.Any(p => string.IsNullOrWhiteSpace(p) || p.Contains('/') || p.Contains('\\') || p == ".."))
            throw new InvalidDataException("Maven 坐标无效：" + coordinate);
        string extension = extParts.Length == 2 ? extParts[1] : "jar";
        string classifier = parts.Length == 4 ? "-" + parts[3] : "";
        return $"{parts[0].Replace('.', '/')}/{parts[1]}/{parts[2]}/{parts[1]}-{parts[2]}{classifier}.{extension}";
    }
}
