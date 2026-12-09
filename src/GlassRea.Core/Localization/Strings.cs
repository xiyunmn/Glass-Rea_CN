using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GlassRea.Core.Localization;

public sealed record LanguageOption(string Code, string Name);

/// <summary>
/// Lightweight JSON-backed localization for Core, Service, App and Setup.
/// Defaults to English until <see cref="Use"/> is called so existing behavior and tests stay unchanged.
/// Supports built-in embedded language packs (<c>lang-&lt;code&gt;.json</c>) and external JSON overrides in
/// <c>%LocalAppData%\Glass-Rea\Languages\&lt;code&gt;.json</c>.
/// </summary>
public static partial class Strings
{
    public const string Auto = "auto";
    public const string English = "en";
    public const string SimplifiedChinese = "zh-Hans";

    public static readonly string DefaultExternalDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Glass-Rea", "Languages");

    private sealed record ScopeState(string Choice, string Current, FrozenDictionary<string, string> Map);

    private static string _systemCulture = CultureInfo.InstalledUICulture.Name;
    private static volatile string _choice = English;
    private static volatile string _current = English;
    private static volatile FrozenDictionary<string, string> _active = FrozenDictionary<string, string>.Empty;
    private static volatile int _scopeDepth;
    private static readonly AsyncLocal<ScopeState?> ScopedState = new();

    /// <summary>The configured preference: "auto", "en", "zh-Hans", or an external pack code.</summary>
    public static string Choice => (_scopeDepth > 0 ? ScopedState.Value?.Choice : null) ?? _choice;

    /// <summary>The active resolved language code ("en", "zh-Hans", or an external pack code).</summary>
    public static string Current => (_scopeDepth > 0 ? ScopedState.Value?.Current : null) ?? _current;

    public static bool IsEnglish => string.Equals(Current, English, StringComparison.OrdinalIgnoreCase);
    public static bool IsChinese => string.Equals(Current, SimplifiedChinese, StringComparison.OrdinalIgnoreCase);

    /// <summary>Raised after <see cref="Use"/> changes the active language or pack contents.</summary>
    public static event Action? Changed;

    /// <summary>
    /// Captures the user's Windows UI language before startup code switches thread cultures to InvariantCulture.
    /// </summary>
    public static void CaptureSystemLanguage(string? cultureName = null)
    {
        var name = cultureName;
        if (string.IsNullOrWhiteSpace(name)) name = CultureInfo.CurrentUICulture.Name;
        if (string.IsNullOrWhiteSpace(name)) name = CultureInfo.InstalledUICulture.Name;
        _systemCulture = string.IsNullOrWhiteSpace(name) ? "en-US" : name;
    }

    /// <summary>Normalizes a user choice or Windows culture tag to a language pack code.</summary>
    public static string Resolve(string? choice)
    {
        var raw = choice?.Trim();
        if (string.IsNullOrEmpty(raw) || raw.Equals(Auto, StringComparison.OrdinalIgnoreCase))
            return FromSystemCulture(_systemCulture);
        if (raw.Equals(English, StringComparison.OrdinalIgnoreCase) || raw.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
            return English;
        if (raw.Equals(SimplifiedChinese, StringComparison.OrdinalIgnoreCase)
            || raw.Equals("zh", StringComparison.OrdinalIgnoreCase)
            || raw.StartsWith("zh-", StringComparison.OrdinalIgnoreCase))
            return SimplifiedChinese;
        return raw;
    }

    internal static string FromSystemCulture(string? cultureName) =>
        !string.IsNullOrWhiteSpace(cultureName) && cultureName.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? SimplifiedChinese : English;

    /// <summary>Activates a language preference ("auto", "en", "zh-Hans", or a custom pack code).</summary>
    public static void Use(string? choice, string? externalDirectory = null)
    {
        var normalizedChoice = string.IsNullOrWhiteSpace(choice) ? Auto : choice.Trim();
        var resolved = Resolve(normalizedChoice);
        var map = LoadPack(resolved, externalDirectory ?? DefaultExternalDirectory);
        var changed = !string.Equals(_current, resolved, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(_choice, normalizedChoice, StringComparison.OrdinalIgnoreCase)
            || map.Count != _active.Count;
        _choice = normalizedChoice;
        _current = resolved;
        _active = map;
        if (changed) Changed?.Invoke();
    }

    /// <summary>
    /// Reads a saved language preference from a Glass-Rea <c>preferences.json</c> file, falling back to <see cref="Auto"/>.
    /// Used by the installer/uninstaller so setup follows the user's chosen language when available.
    /// </summary>
    public static string ReadSavedChoice(string? preferencesPath = null)
    {
        try
        {
            var path = preferencesPath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Glass-Rea", "preferences.json");
            if (!File.Exists(path)) return Auto;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("Language", out var prop) && prop.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(prop.GetString()))
                return prop.GetString()!.Trim();
        }
        catch { /* fall back to system language */ }
        return Auto;
    }

    /// <summary>Lists built-in languages plus any extra JSON language packs found in the external folder.</summary>
    public static IReadOnlyList<LanguageOption> Available(string? externalDirectory = null)
    {
        var list = new List<LanguageOption>
        {
            new(Auto, T("lang.auto", "Follow system")),
            new(English, "English"),
            new(SimplifiedChinese, "简体中文"),
        };
        var dir = externalDirectory ?? DefaultExternalDirectory;
        try
        {
            if (Directory.Exists(dir))
            {
                var seen = new HashSet<string>(list.Select(o => o.Code), StringComparer.OrdinalIgnoreCase);
                foreach (var file in Directory.EnumerateFiles(dir, "*.json").OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                {
                    var code = Path.GetFileNameWithoutExtension(file);
                    if (string.IsNullOrWhiteSpace(code) || !seen.Add(code)) continue;
                    var name = ReadMetaName(file) ?? code;
                    list.Add(new LanguageOption(code, name));
                }
            }
        }
        catch { /* unreadable folder keeps built-in choices */ }
        return list;
    }

    /// <summary>Returns the localized string for <paramref name="key"/>, falling back to <paramref name="english"/>.</summary>
    public static string T(string key, string english)
    {
        var map = (_scopeDepth > 0 ? ScopedState.Value?.Map : null) ?? _active;
        return map.Count > 0 && map.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value) ? value : english;
    }

    /// <summary>Test helper: activates a language only within the current async flow without racing parallel tests.</summary>
    internal static IDisposable Scoped(string? choice, string? externalDirectory = null)
    {
        var normalizedChoice = string.IsNullOrWhiteSpace(choice) ? Auto : choice.Trim();
        var resolved = Resolve(normalizedChoice);
        var map = LoadPack(resolved, externalDirectory ?? DefaultExternalDirectory);
        var prior = ScopedState.Value;
        Interlocked.Increment(ref _scopeDepth);
        ScopedState.Value = new ScopeState(normalizedChoice, resolved, map);
        return new ScopeRestore(prior);
    }

    private sealed class ScopeRestore(ScopeState? prior) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            ScopedState.Value = prior;
            Interlocked.Decrement(ref _scopeDepth);
        }
    }

    /// <summary>Formats a localized template using InvariantCulture so digits always stay Latin 0-9.</summary>
    public static string F(string key, string english, params object?[] args) =>
        string.Format(CultureInfo.InvariantCulture, T(key, english), args);

    /// <summary>
    /// Formats a persisted English SRUM history status string (<c>srum_state</c>) for display without changing what the
    /// service writes to SQLite.
    /// </summary>
    public static string HistoryStatus(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Equals("pending", StringComparison.OrdinalIgnoreCase))
            return T("service.srum.pending", "pending");
        if (raw.Equals("Importing Windows history...", StringComparison.OrdinalIgnoreCase))
            return T("service.srum.importing", "Importing Windows history...");
        if (raw.Equals("Imported: Windows had no earlier history", StringComparison.OrdinalIgnoreCase))
            return T("service.srum.empty", "Imported: Windows had no earlier history");
        if (SrumImportedRegex().Match(raw) is { Success: true } m)
            return F("service.srum.imported", "Imported: {0} apps, history from {1}", m.Groups[1].Value, m.Groups[2].Value);
        if (raw.StartsWith("Failed: ", StringComparison.OrdinalIgnoreCase))
            return F("service.srum.failed", "Failed: {0}", raw["Failed: ".Length..]);
        return raw;
    }

    internal static IReadOnlyDictionary<string, string> LoadEmbedded(string code)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        using var stream = typeof(Strings).Assembly.GetManifestResourceStream($"lang-{code}.json");
        if (stream is null) return map;
        ReadInto(stream, map);
        return map;
    }

    private static FrozenDictionary<string, string> LoadPack(string code, string externalDirectory)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var stream = typeof(Strings).Assembly.GetManifestResourceStream($"lang-{code}.json"))
        {
            if (stream is not null) ReadInto(stream, map);
        }
        try
        {
            var external = Path.Combine(externalDirectory, $"{code}.json");
            if (File.Exists(external))
            {
                using var file = File.OpenRead(external);
                ReadInto(file, map);
            }
        }
        catch { /* ignore malformed or inaccessible external pack */ }
        return map.Count == 0 ? FrozenDictionary<string, string>.Empty : map.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static void ReadInto(Stream stream, Dictionary<string, string> target)
    {
        using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (prop.Name.StartsWith('_')) continue;
            if (prop.Value.ValueKind == JsonValueKind.String)
                target[prop.Name] = prop.Value.GetString() ?? "";
        }
    }

    private static string? ReadMetaName(string file)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.TryGetProperty("_meta", out var meta) && meta.ValueKind == JsonValueKind.Object
                && meta.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                return name.GetString()?.Trim();
        }
        catch { }
        return null;
    }

    [GeneratedRegex(@"^Imported:\s*(\d+)\s+apps,\s*history from\s+(\S+)$", RegexOptions.IgnoreCase)]
    private static partial Regex SrumImportedRegex();
}
