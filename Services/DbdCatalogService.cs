using System.IO;
using System.Net.Http;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TimStreamTools.Models;

namespace TimStreamTools.Services;

public sealed class DbdCatalogService
{
    private const string WikiBase = "https://deadbydaylight.wiki.gg/wiki/";
    private const string RussianPerkNamesUrl = "https://raw.githubusercontent.com/flexeykinDev/dbd-perk-randomizer/main/data/translations.ru.json";
    private const string RussianCharacterNamesUrl = "https://raw.githubusercontent.com/flexeykinDev/dbd-perk-randomizer/main/data/character-translations.ru.json";
    private readonly string _dataFolder;
    private readonly string _catalogPath;
    private readonly string _iconFolder;
    private readonly object _gate = new();
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private readonly SemaphoreSlim _downloadGate = new(6, 6);
    private DbdCatalog _catalog;
    private Task? _updateTask;

    public DbdCatalogService()
    {
        _dataFolder = AppDataPaths.DataDirectory;
        _catalogPath = Path.Combine(_dataFolder, "dbd-catalog.json");
        _iconFolder = Path.Combine(_dataFolder, "dbd-icons");
        Directory.CreateDirectory(_dataFolder);
        Directory.CreateDirectory(_iconFolder);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("TimStreamTools/1.0 (+local OBS widget)");
        _catalog = LoadCatalog();
        if (!File.Exists(_catalogPath) && _catalog.Killers.Count > 0)
        {
            try { File.WriteAllText(_catalogPath, JsonSerializer.Serialize(_catalog, JsonOptions)); } catch { }
        }
    }

    public DbdCatalog Current
    {
        get
        {
            lock (_gate)
            {
                return new DbdCatalog
                {
                    Version = _catalog.Version,
                    UpdatedAt = _catalog.UpdatedAt,
                    Killers = [.. _catalog.Killers], Survivors = [.. _catalog.Survivors],
                    KillerPerks = [.. _catalog.KillerPerks], SurvivorPerks = [.. _catalog.SurvivorPerks]
                };
            }
        }
    }

    public void StartAutoUpdate()
    {
        if (_updateTask is not null) return;
        _updateTask = Task.Run(async () =>
        {
            while (true)
            {
                if (!File.Exists(_catalogPath) || DateTime.UtcNow - File.GetLastWriteTimeUtc(_catalogPath) >= TimeSpan.FromHours(24))
                    await UpdateAsync();
                await Task.Delay(TimeSpan.FromHours(1));
            }
        });
    }

    public async Task<bool> UpdateAsync()
    {
        try
        {
            var characters = await _http.GetStringAsync(WikiBase + "Module:Datatable?action=raw");
            var loadout = await _http.GetStringAsync(WikiBase + "Module:Datatable/Loadout?action=raw");
            var icons = await _http.GetStringAsync(WikiBase + "Module:Datatable/Icons?action=raw");
            var portraits = await _http.GetStringAsync("https://deadbydaylight.wiki.gg/api.php?action=query&prop=images&imlimit=max&format=json&titles=Dwight%20Fairfield");
            var catalog = Parse(characters, loadout, icons, portraits);
            await ApplyOnlineRussianNamesAsync(catalog);
            if (catalog.Killers.Count < 40 || catalog.Survivors.Count < 50 || catalog.KillerPerks.Count < 140 || catalog.SurvivorPerks.Count < 165)
                throw new InvalidDataException("DBD Wiki вернула неполный каталог.");
            var temporary = _catalogPath + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(catalog, JsonOptions));
            File.Move(temporary, _catalogPath, true);
            lock (_gate) _catalog = catalog;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<(byte[] Data, string ContentType)?> GetIconAsync(string file)
    {
        if (string.IsNullOrWhiteSpace(file) || file.Length > 180 || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        var allowed = Current.Killers.Concat(Current.Survivors).Concat(Current.KillerPerks).Concat(Current.SurvivorPerks)
            .Any(x => x.IconFile.Equals(file, StringComparison.OrdinalIgnoreCase));
        if (!allowed) return null;
        var extension = Path.GetExtension(file).ToLowerInvariant();
        if (extension is not (".png" or ".jpg" or ".jpeg" or ".webp")) extension = ".img";
        var cache = Path.Combine(_iconFolder, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(file))) + extension);
        if (File.Exists(cache)) return (await File.ReadAllBytesAsync(cache), ContentType(extension));
        await _downloadGate.WaitAsync();
        try
        {
            if (File.Exists(cache)) return (await File.ReadAllBytesAsync(cache), ContentType(extension));
            foreach (var uri in IconUris(file))
            {
                var attempts = uri.Contains("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ? 1 : 4;
                for (var attempt = 1; attempt <= attempts; attempt++)
                {
                    try
                    {
                        var bytes = await _http.GetByteArrayAsync(uri);
                        if (bytes.Length is < 64 or > 2_500_000) break;
                        await File.WriteAllBytesAsync(cache, bytes);
                        return (bytes, ContentType(extension));
                    }
                    catch when (attempt < attempts) { await Task.Delay(800 * attempt); }
                    catch { break; }
                }
            }
            return null;
        }
        catch { return null; }
        finally { _downloadGate.Release(); }
    }

    private IEnumerable<string> IconUris(string file)
    {
        var portrait = Regex.Match(Path.GetFileNameWithoutExtension(file), "^(?<role>[KS])\\d{2}\\s+(?<name>.+)\\s+Portrait$", RegexOptions.IgnoreCase);
        if (portrait.Success)
        {
            var role = portrait.Groups["role"].Value.Equals("K", StringComparison.OrdinalIgnoreCase) ? "killer" : "survivor";
            var portraitName = portrait.Groups["name"].Value;
            if (role == "killer" && portraitName.StartsWith("The", StringComparison.OrdinalIgnoreCase)) portraitName = portraitName[3..];
            var portraitSlug = Regex.Replace(portraitName, "[^A-Za-z0-9]", "").ToLowerInvariant();
            if (portraitSlug.Length > 0) yield return $"https://raw.githubusercontent.com/Zawgalicious/DBDImages/main/images/characters/{role}/{portraitSlug}.png";
        }
        var stem = Path.GetFileNameWithoutExtension(file);
        var perkName = Regex.Match(stem, "Perks[ _]*(?<name>.+)$", RegexOptions.IgnoreCase).Groups["name"].Value;
        if (perkName.Length > 0)
        {
            var catalog = Current;
            var role = catalog.KillerPerks.Any(x => x.IconFile.Equals(file, StringComparison.OrdinalIgnoreCase)) ? "killer"
                : catalog.SurvivorPerks.Any(x => x.IconFile.Equals(file, StringComparison.OrdinalIgnoreCase)) ? "survivor" : "";
            if (role.Length > 0)
            {
                var slug = Regex.Replace(perkName, "[^A-Za-z0-9]", "").ToLowerInvariant();
                if (slug.Length > 0) yield return $"https://raw.githubusercontent.com/Zawgalicious/DBDImages/main/images/perks/{role}/{slug}.png";
            }
        }
        yield return WikiBase + "Special:Redirect/file/" + Uri.EscapeDataString(file);
    }

    private DbdCatalog LoadCatalog()
    {
        foreach (var path in new[] { _catalogPath, Path.Combine(AppContext.BaseDirectory, "Assets", "dbd-catalog.json") })
        {
            try
            {
                if (!File.Exists(path)) continue;
                var loaded = JsonSerializer.Deserialize<DbdCatalog>(File.ReadAllText(path), JsonOptions);
                if (loaded is not null && loaded.Killers.Count > 0 && loaded.Survivors.Count > 0)
                {
                    ApplyBundledRussianNames(loaded);
                    return loaded;
                }
            }
            catch { }
        }
        return new DbdCatalog();
    }

    private static void ApplyBundledRussianNames(DbdCatalog catalog)
    {
        var bundledPath = Path.Combine(AppContext.BaseDirectory, "Assets", "dbd-catalog.json");
        try
        {
            if (!File.Exists(bundledPath)) return;
            var bundled = JsonSerializer.Deserialize<DbdCatalog>(File.ReadAllText(bundledPath), JsonOptions);
            if (bundled is null) return;
            catalog.Killers = ApplyNamesByIcon(catalog.Killers, bundled.Killers);
            catalog.Survivors = ApplyNamesByIcon(catalog.Survivors, bundled.Survivors);
            catalog.KillerPerks = ApplyNamesByIcon(catalog.KillerPerks, bundled.KillerPerks);
            catalog.SurvivorPerks = ApplyNamesByIcon(catalog.SurvivorPerks, bundled.SurvivorPerks);
        }
        catch { }
    }

    private async Task ApplyOnlineRussianNamesAsync(DbdCatalog catalog)
    {
        try
        {
            var perkJson = await _http.GetStringAsync(RussianPerkNamesUrl);
            var perkNames = JsonSerializer.Deserialize<Dictionary<string, string>>(perkJson, JsonOptions);
            if (perkNames is not null)
            {
                catalog.KillerPerks = ApplyPerkNames(catalog.KillerPerks, perkNames);
                catalog.SurvivorPerks = ApplyPerkNames(catalog.SurvivorPerks, perkNames);
            }
        }
        catch { }

        try
        {
            var characterJson = await _http.GetStringAsync(RussianCharacterNamesUrl);
            var characterNames = JsonSerializer.Deserialize<Dictionary<string, string>>(characterJson, JsonOptions);
            if (characterNames is not null)
            {
                catalog.Killers = ApplyCharacterNames(catalog.Killers, characterNames);
                catalog.Survivors = ApplyCharacterNames(catalog.Survivors, characterNames);
            }
        }
        catch { }

        ApplyBundledRussianNames(catalog);
    }

    private static List<DbdCatalogEntry> ApplyNamesByIcon(List<DbdCatalogEntry> source, List<DbdCatalogEntry> localized)
    {
        var names = localized.Where(x => !string.IsNullOrWhiteSpace(x.IconFile))
            .GroupBy(x => x.IconFile, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First().Name, StringComparer.OrdinalIgnoreCase);
        return source.Select(x => names.TryGetValue(x.IconFile, out var name) ? x with { Name = name } : x).ToList();
    }

    private static List<DbdCatalogEntry> ApplyPerkNames(List<DbdCatalogEntry> source, Dictionary<string, string> names) =>
        source.Select(x => names.TryGetValue(Slugify(x.Name), out var name) ? x with { Name = name } : x).ToList();

    private static List<DbdCatalogEntry> ApplyCharacterNames(List<DbdCatalogEntry> source, Dictionary<string, string> names) =>
        source.Select(x =>
        {
            if (names.TryGetValue(x.Name, out var exact)) return x with { Name = exact };
            var match = names.Keys.OrderByDescending(key => key.Length).FirstOrDefault(key =>
                Regex.IsMatch(x.Name, $"(?<![A-Za-z]){Regex.Escape(key)}(?![A-Za-z])", RegexOptions.IgnoreCase));
            return match is not null ? x with { Name = names[match] } : x;
        }).ToList();

    private static string Slugify(string value)
    {
        var normalized = value.Replace("&", " and ", StringComparison.Ordinal).Normalize(NormalizationForm.FormD);
        var plain = new StringBuilder(normalized.Length);
        foreach (var character in normalized)
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark) plain.Append(character);
        return Regex.Replace(plain.ToString().ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
    }

    private static DbdCatalog Parse(string characters, string loadout, string icons, string portraitJson)
    {
        var iconMap = ParseIcons(icons);
        var portraitMap = ParsePortraits(portraitJson);
        var survivors = ParseCharacters(Between(characters, "survivors = {", "p.survivors = survivors"), iconMap, portraitMap, "S");
        var killers = ParseCharacters(Between(characters, "killers = {", "p.killers = killers"), iconMap, portraitMap, "K");
        var perks = Between(loadout, "p.perks = {", "p.perksCount").Split('\n');
        var killerPerks = new List<DbdCatalogEntry>();
        var survivorPerks = new List<DbdCatalogEntry>();
        foreach (var line in perks)
        {
            var name = Regex.Match(line, "^\\s*\\[\"(?<name>.+?)\"\\]\\s*=").Groups["name"].Value;
            var role = Regex.Match(line, "charType\\s*=\\s*'(?<role>[KS])'").Groups["role"].Value;
            if (name.Length == 0 || role.Length == 0 || line.Contains("unused = true", StringComparison.Ordinal)) continue;
            var entry = new DbdCatalogEntry(Unescape(name), ResolveIcon(iconMap, Unescape(name)) ?? "");
            (role == "K" ? killerPerks : survivorPerks).Add(entry);
        }
        return new DbdCatalog
        {
            Version = "wiki-" + DateTime.UtcNow.ToString("yyyy-MM-dd"), UpdatedAt = DateTimeOffset.UtcNow,
            Killers = killers, Survivors = survivors,
            KillerPerks = killerPerks.DistinctBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            SurvivorPerks = survivorPerks.DistinctBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    private static List<DbdCatalogEntry> ParseCharacters(string section, Dictionary<string, string> icons, Dictionary<string, string> portraits, string rolePrefix)
    {
        var result = new List<DbdCatalogEntry>();
        foreach (var line in section.Split('\n'))
        {
            var idMatch = Regex.Match(line, "^\\s*\\{id\\s*=\\s*(?<id>\\d+)");
            if (!idMatch.Success || !int.TryParse(idMatch.Groups["id"].Value, out var id)) continue;
            var fields = Regex.Matches(line, "(?<key>name|shortName|dbdName|moniker)\\s*=\\s*(?:\"(?<dq>(?:[^\"\\\\]|\\\\.)*)\"|'(?<sq>(?:[^'\\\\]|\\\\.)*)')")
                .Select(m => (Key: m.Groups["key"].Value, Value: Unescape(m.Groups["dq"].Success ? m.Groups["dq"].Value : m.Groups["sq"].Value))).ToList();
            var name = fields.FirstOrDefault(x => x.Key == "name").Value;
            if (string.IsNullOrWhiteSpace(name)) continue;
            var display = name;
            var candidates = fields.Select(x => x.Value).Append(display).Distinct(StringComparer.OrdinalIgnoreCase);
            var icon = portraits.TryGetValue(rolePrefix + id.ToString("00"), out var portrait)
                ? portrait
                : candidates.Select(x => ResolveIcon(icons, x)).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "";
            result.Add(new DbdCatalogEntry(display, icon));
        }
        return result;
    }

    private static Dictionary<string, string> ParsePortraits(string json)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("query", out var query) || !query.TryGetProperty("pages", out var pages)) return result;
        foreach (var page in pages.EnumerateObject())
        {
            if (!page.Value.TryGetProperty("images", out var images) || images.ValueKind != JsonValueKind.Array) continue;
            foreach (var image in images.EnumerateArray())
            {
                if (!image.TryGetProperty("title", out var titleNode)) continue;
                var file = (titleNode.GetString() ?? "").Replace("File:", "", StringComparison.OrdinalIgnoreCase);
                var match = Regex.Match(file, "^(?<key>[KS]\\d{2})\\s+.+\\sPortrait\\.png$", RegexOptions.IgnoreCase);
                if (match.Success) result[match.Groups["key"].Value.ToUpperInvariant()] = file;
            }
        }
        return result;
    }

    private static Dictionary<string, string> ParseIcons(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in Regex.Matches(text, "(?m)^\\s*\\[\"(?<name>(?:[^\"\\\\]|\\\\.)+)\"\\]\\s*=\\s*(?:\\{iconFile\\s*=\\s*\"(?<file>[^\"]+)\"[^}]*\\}|\"(?<alias>[^\"]+)\")"))
        {
            var value = match.Groups["file"].Success ? "file:" + match.Groups["file"].Value : "alias:" + match.Groups["alias"].Value;
            result[Unescape(match.Groups["name"].Value)] = value;
        }
        return result;
    }

    private static string? ResolveIcon(Dictionary<string, string> icons, string key)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (seen.Add(key) && icons.TryGetValue(key, out var value))
        {
            if (value.StartsWith("file:", StringComparison.Ordinal)) return value[5..];
            if (!value.StartsWith("alias:", StringComparison.Ordinal)) return null;
            key = value[6..];
        }
        return null;
    }

    private static string Between(string text, string start, string end)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal);
        if (from < 0) return "";
        from += start.Length;
        var to = text.IndexOf(end, from, StringComparison.Ordinal);
        return to < 0 ? text[from..] : text[from..to];
    }

    private static string Unescape(string value) => value.Replace("\\\"", "\"").Replace("\\'", "'");
    private static string ContentType(string extension) => extension switch { ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp", _ => "application/octet-stream" };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true, PropertyNameCaseInsensitive = true };
}
