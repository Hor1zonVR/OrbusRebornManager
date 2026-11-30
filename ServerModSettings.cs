using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OrbusRebornManager;

// Declarative, local administrator settings. Never execute manifest content.
public sealed class ServerModManifest
{
    public int SchemaVersion { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string SettingsFile { get; set; } = "";
    public List<ServerModSetting> AdminSettings { get; set; } = new();
}

public sealed class ServerModSetting
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Description { get; set; } = "";
    public string Type { get; set; } = "";
    public JsonElement Default { get; set; }
    public double Min { get; set; }
    public double Max { get; set; }
    public List<string> Options { get; set; } = new();
    public bool RequiresRestart { get; set; }
}

public static class ServerModSettings
{
    private const string Marker = "// @orbus-server-mod ";
    private const int MaxBytes = 64 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        MaxDepth = 12
    };
    private static bool Key(string s) => s != null &&
        Regex.IsMatch(s, @"\A[A-Za-z][A-Za-z0-9_.-]{0,79}\z");
    private static bool Text(string s, int max) => s != null && s.Length <= max;
    private static string Components(string server) =>
        Path.Combine(ServerHostService.ValidateServerPath(server), "mods", "components");
    private static void NoLink(string path)
    {
        if ((File.Exists(path) || Directory.Exists(path)) &&
            (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Linked mod paths are not supported.");
    }
    private static string ComponentPath(string server, string file)
    {
        if (file == null || file != Path.GetFileName(file) ||
            file.Contains('/') || file.Contains('\\') ||
            !file.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Invalid component name.");
        var folder = Components(server);
        NoLink(Path.GetDirectoryName(folder)!);
        NoLink(folder);
        var path = Path.Combine(folder, file);
        NoLink(path);
        return path;
    }
    public static ServerModManifest? ReadManifest(string server, string file)
    {
        var path = ComponentPath(server, file);
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 2 * 1024 * 1024)
            throw new InvalidOperationException("Component too large.");
        string? line = File.ReadLines(path).Take(32)
            .FirstOrDefault(l => l.StartsWith(Marker, StringComparison.Ordinal));
        return ParseManifestLine(line);
    }
    public static ServerModManifest? ParseManifestLine(string? line)
    {
        if (line == null || !line.StartsWith(Marker, StringComparison.Ordinal)) return null;
        if (line.Length > MaxBytes) throw new InvalidOperationException("Manifest too large.");
        var m = JsonSerializer.Deserialize<ServerModManifest>(line[Marker.Length..], Options)
            ?? throw new InvalidOperationException("Invalid manifest.");
        if (m.SchemaVersion != 1 || !Key(m.Id) || !Text(m.Name, 100) ||
            string.IsNullOrWhiteSpace(m.Name) || !Text(m.Description, 1000) ||
            m.SettingsFile != m.Id + ".settings.json" ||
            m.AdminSettings == null || m.AdminSettings.Count is < 1 or > 32)
            throw new InvalidOperationException("Invalid server mod manifest.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in m.AdminSettings)
        {
            if (s == null || !Key(s.Id) || !keys.Add(s.Id) || !Text(s.Label, 100) ||
                string.IsNullOrWhiteSpace(s.Label) || !Text(s.Description, 500) ||
                s.Type is not ("boolean" or "integer" or "number" or "enum"))
                throw new InvalidOperationException("Invalid setting.");
            if (s.Type is "integer" or "number")
            {
                if (!double.IsFinite(s.Min) || !double.IsFinite(s.Max) || s.Min >= s.Max ||
                    Math.Abs(s.Min) > 1e9 || Math.Abs(s.Max) > 1e9)
                    throw new InvalidOperationException("Invalid numeric limits.");
            }
            if (s.Type == "enum" && (s.Options == null || s.Options.Count is < 1 or > 32 ||
                s.Options.Any(o => string.IsNullOrEmpty(o) || o.Length > 100) ||
                s.Options.Distinct(StringComparer.Ordinal).Count() != s.Options.Count))
                throw new InvalidOperationException("Invalid enum options.");
            Validate(s, s.Default);
        }
        return m;
    }
    public static bool HasManifest(string server, string file)
    {
        try { return ReadManifest(server, file) != null; }
        catch { return false; }
    }
    public static void Validate(ServerModSetting s, JsonElement value)
    {
        bool valid = s.Type switch
        {
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "enum" => value.ValueKind == JsonValueKind.String && s.Options.Contains(value.GetString()!),
            "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var i) && i >= s.Min && i <= s.Max,
            "number" => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var d) &&
                double.IsFinite(d) && d >= s.Min && d <= s.Max,
            _ => false
        };
        if (!valid) throw new InvalidOperationException("Invalid value for " + s.Label);
    }
    private static string SettingsPath(string server, ServerModManifest m)
    {
        var path = Path.Combine(Components(server), m.SettingsFile);
        NoLink(path);
        return path;
    }
    public static Dictionary<string, JsonElement> Load(string server, ServerModManifest m)
    {
        var path = SettingsPath(server, m);
        if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
            throw new InvalidOperationException("Settings file too large.");
        return ParseSettings(m, File.Exists(path) ? File.ReadAllText(path) : null);
    }
    public static Dictionary<string, JsonElement> ParseSettings(ServerModManifest m, string? json)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (json != null)
        {
            if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes)
                throw new InvalidOperationException("Settings file too large.");
            result = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json, Options)
                ?? throw new InvalidOperationException("Invalid settings file.");
        }
        foreach (var s in m.AdminSettings)
        {
            if (!result.ContainsKey(s.Id)) result[s.Id] = s.Default.Clone();
            Validate(s, result[s.Id]);
        }
        return result;
    }
    public static void Save(string server, string component, ServerModManifest m,
        Dictionary<string, JsonElement> original, Dictionary<string, JsonElement> changes)
    {
        var currentManifest = ReadManifest(server, component) ??
            throw new InvalidOperationException("Component disabled or removed.");
        if (JsonSerializer.Serialize(m, Options) != JsonSerializer.Serialize(currentManifest, Options))
            throw new InvalidOperationException("Manifest changed; reopen settings.");
        var latest = Load(server, currentManifest);
        foreach (var s in currentManifest.AdminSettings)
        {
            if (!original.TryGetValue(s.Id, out var old) ||
                latest[s.Id].GetRawText() != old.GetRawText())
                throw new InvalidOperationException("Settings changed externally; reopen settings.");
            if (!changes.TryGetValue(s.Id, out var value))
                throw new InvalidOperationException("Missing setting.");
            Validate(s, value);
            latest[s.Id] = value.Clone();
        }
        var path = SettingsPath(server, currentManifest);
        string json = JsonSerializer.Serialize(latest, Options);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes)
            throw new InvalidOperationException("Settings file too large.");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, json);
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
