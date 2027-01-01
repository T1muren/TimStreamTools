using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TimStreamTools.Services;

internal sealed class ObsPortableFiles(string config)
{
    private static readonly StringComparer CI = StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> Assets = new(
        ".lua .py .ps1 .vbs .js .mjs .css .html .htm .svg .png .jpg .jpeg .bmp .gif .webp .avif .mp4 .mov .mkv .webm .avi .flv .m4v .mp3 .wav .aac .flac .ogg .opus .m4a .txt .srt .vtt .woff .woff2 .ttf .otf .cube .effect .shader".Split(' '), CI);
    private static readonly HashSet<string> Code = new(".lua .py .ps1 .vbs .js .mjs .css .html .htm".Split(' '), CI);
    private static readonly Regex Literal = new("""(?<=\[\[|[("'`])(?<path>[^"'`\r\n<>]{1,512})(?=\]\]|["'`)])""", RegexOptions.Compiled);
    public readonly string Folder = "TST-Media-" + Guid.NewGuid().ToString("N");
    public readonly HashSet<string> Files = new(CI);
    public readonly Dictionary<string,string> VstHashes = new(CI);
    private readonly Dictionary<string,string> vstEntries = new(CI);
    public readonly HashSet<string> Missing = new(CI);
    private readonly string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(config));
    private static bool Under(string file, string dir) => file.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase);
    public string Relative(string file) => vstEntries.TryGetValue(file,out var entry) ? entry : Files.Contains(file)
        ? Path.Combine(Folder, file[0].ToString(), file[3..]) : Path.GetRelativePath(root, file);

    // OBS VST 2 stores one plugin_path and an independent chunk per filter instance.
    private static IEnumerable<JsonObject> VstSettings(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            if ((obj["id"]?.ToString() == "vst_filter" || obj["versioned_id"]?.ToString() == "vst_filter")
                && obj["settings"] is JsonObject settings && settings["plugin_path"] is JsonValue)
                yield return settings;
            foreach (var child in obj)
                foreach (var item in VstSettings(child.Value)) yield return item;
        }
        else if (node is JsonArray array)
            foreach (var child in array)
                foreach (var item in VstSettings(child)) yield return item;
    }

    private static string VstRelative(string src, string configPath, string hash) =>
        Under(src,configPath) ? Path.GetRelativePath(configPath,src)
            : Path.Combine("TST-VST",hash,Path.GetFileName(src));

    private void CollectVst(JsonNode? scene,string output)
    {
        foreach (var settings in VstSettings(scene))
        {
            var raw = settings["plugin_path"]!.ToString();
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var src = Local(raw);
            if (src == null || !CI.Equals(Path.GetExtension(src),".dll") || !File.Exists(src)
                || File.GetAttributes(src).HasFlag(FileAttributes.ReparsePoint))
            { Missing.Add("VST: " + raw); continue; }
            if (CI.Equals(src,output)) throw new IOException("ZIP совпадает с файлом VST.");
            if (!VstHashes.TryGetValue(src,out var hash))
            {
                using var stream=File.OpenRead(src);
                hash=ObsPluginBackup.Hash(stream);
                VstHashes.Add(src,hash);
                var rel=VstRelative(src,root,hash);
                if (!Under(src,root) && !vstEntries.Values.Contains(rel,CI))
                {
                    var prior=Path.Combine(root,rel);
                    if (!File.Exists(prior)) vstEntries.Add(src,rel);
                    else
                    {
                        using var copy=File.OpenRead(prior);
                        if (ObsPluginBackup.Hash(copy)!=hash) throw new IOException("Повреждена сохранённая копия VST: "+prior);
                    }
                }
                // MD5 is the preset compatibility key used by OBS, not the integrity check.
                stream.Position=0;
                vstPresetKeys[src]=Convert.ToHexString(System.Security.Cryptography.MD5.HashData(stream));
            }
            var expected=settings["chunk_hash"]?.ToString();
            if (!string.IsNullOrEmpty(expected) && !CI.Equals(expected,vstPresetKeys[src]))
                Missing.Add("VST: настройки сохранены для другой версии — " + src);
        }
    }
    private readonly Dictionary<string,string> vstPresetKeys = new(CI);
    public IEnumerable<string> ExternalVst => vstEntries.Keys;

    internal static Dictionary<string,string> VerifyVst(JsonElement manifest,string stage,string target,CancellationToken token,string? vstRoot,ObsPluginBackup.Changes changes,out int separate)
    {
        separate=0;
        var map=new Dictionary<string,string>(CI);
        if (!manifest.TryGetProperty("vstHashes",out var hashes)) return map;
        var sourceRoot=manifest.TryGetProperty("steinbergRoot",out var tree) ? Local(tree.GetString()??"") : null;
        var old=Path.TrimEndingDirectorySeparator(Local(manifest.GetProperty("originalConfig").GetString() ?? "") ??
            throw new InvalidDataException("Нет исходной папки OBS."));
        foreach(var pair in hashes.EnumerateObject())
        {
            token.ThrowIfCancellationRequested();
            var src=Local(pair.Name);
            var hash=pair.Value.GetString() ?? "";
            if (src==null || !CI.Equals(Path.GetExtension(src),".dll") || !Regex.IsMatch(hash,@"\A[A-F0-9]{64}\z"))
                throw new InvalidDataException("Некорректная запись VST.");
            if(vstRoot!=null && sourceRoot!=null && Under(src,sourceRoot))
            {
                var key=Path.GetRelativePath(sourceRoot,src).Replace('\\','/');
                ObsPluginBackup.Validate(key,true);
                var treeHashes=manifest.GetProperty("steinbergHashes");
                if (!treeHashes.EnumerateObject().Any(p=>CI.Equals(p.Name,key) && p.Value.GetString()==hash))
                    throw new InvalidDataException("Не найден VST в дереве Steinberg: "+key);
                map.Add(src,Path.Combine(vstRoot,key.Replace('/','\\')));
                continue;
            }
            separate++;
            var relative=VstRelative(src,old,hash);
            var staged=Path.GetFullPath(Path.Combine(stage,relative));
            if (!Under(staged,stage) || !File.Exists(staged)) throw new InvalidDataException("В архиве нет VST: "+Path.GetFileName(src));
            using(var input=File.OpenRead(staged))
                if (ObsPluginBackup.Hash(input)!=hash) throw new InvalidDataException("Повреждён VST: "+Path.GetFileName(src));
            var dest=Path.Combine(target,relative);
            // v4 stored individual DLLs, but retained the original absolute path.
            const string marker=@"\Steinberg\VstPlugins\";
            var start=src.IndexOf(marker,StringComparison.OrdinalIgnoreCase);
            if(vstRoot!=null && sourceRoot==null && start>=0)
            {
                var key=src[(start+marker.Length)..];
                ObsPluginBackup.Validate(key.Replace('\\','/'),true);
                dest=Path.Combine(vstRoot,key);
                var parent=Path.GetDirectoryName(dest)!;
                ObsPluginBackup.CheckParents(parent);
                if(File.Exists(dest))
                {
                    using var existing=File.OpenRead(dest);
                    if(ObsPluginBackup.Hash(existing)!=hash) throw new IOException("Другая версия VST: "+dest);
                }
                else
                {
                    changes.CreateFolder(parent);
                    var tmp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
                    File.Copy(staged,tmp);
                    try { changes.Install(tmp,dest,false); }
                    finally { if(File.Exists(tmp)) File.Delete(tmp); }
                }
                map.Add(src,dest);
                continue;
            }
            if (!Under(src,old) && !Under(src,target) && File.Exists(src))
            {
                try
                {
                    using var installed=File.OpenRead(src);
                    if(ObsPluginBackup.Hash(installed)==hash) dest=src;
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { /* use verified copy */ }
            }
            map.Add(src,dest);
        }
        return map;
    }

    private static string? Local(string value)
    {
        if (value.StartsWith("file:///", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(value, UriKind.Absolute, out var uri) && !uri.IsUnc)
            value = uri.LocalPath;
        if (value.Length < 3 || !char.IsAsciiLetter(value[0]) || value[1] != ':' || value[2] is not ('/' or '\\')
            || value[2..].Contains(':') || value.Contains('\0')) return null;
        return Path.GetFullPath(value);
    }

    private static bool Walk(JsonNode? node, Func<string,string> rewrite)
    {
        bool changed = false;
        if (node is JsonObject or JsonArray)
            foreach (var child in (node is JsonObject obj ? obj.Select(p => p.Value) : node.AsArray()).ToArray())
                changed |= Walk(child, rewrite);
        else if (node is JsonValue v && v.TryGetValue<string>(out var text))
        {
            var result = rewrite(text);
            if (result != text) { v.ReplaceWith(result); changed = true; }
        }
        return changed;
    }

    public void Scan(string[] configFiles, string[] extras, string output, CancellationToken token,bool includeVst=true)
    {
        if (Under(output, root)) throw new IOException("Выберите ZIP вне папки OBS.");
        var queue = new Queue<string>();
        var seen = new HashSet<string>(CI);
        var credits = new HashSet<string>(CI);
        void Add(string path, bool explicitFile = false)
        {
            if (Under(path, root) || (!explicitFile && !Assets.Contains(Path.GetExtension(path)))) return;
            if (CI.Equals(output,path) || CI.Equals(output + ".tmp",path)) throw new IOException("ZIP совпадает с исходным файлом.");
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            { Missing.Add(path); return; }
            Files.Add(path);
            var parent = Path.GetDirectoryName(path)!;
            if (!explicitFile && (CI.Equals(Path.GetFileName(path),"credits.html") ||
                CI.Equals(Path.GetFileName(path),"Start-StreamCreditsCollector.ps1") ||
                CI.Equals(Path.GetFileName(path),"StreamCredits.ps1")) &&
                File.Exists(Path.Combine(parent,"credits-config.json")) &&
                File.Exists(Path.Combine(parent,"StreamCredits.ps1")) && credits.Add(parent))
            {
                foreach (var item in Directory.EnumerateFiles(parent,"*",new EnumerationOptions {
                    RecurseSubdirectories=true, IgnoreInaccessible=false, AttributesToSkip=FileAttributes.ReparsePoint }))
                {
                    token.ThrowIfCancellationRequested();
                    if (Path.GetExtension(item).ToLowerInvariant() is ".log" or ".pid" or ".tmp" or ".lock" or ".bak") continue;
                    Add(item,true);
                }
            }
            if (!explicitFile && Code.Contains(Path.GetExtension(path)) && !seen.Contains(path)) queue.Enqueue(path);
        }
        foreach (var dir in extras)
        {
            var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
            if (Local(folder) == null || folder.Length <= 3 || Under(output, folder) || Under(root, folder)
                || CI.Equals(root,folder) || Under(folder,root) || File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Выберите отдельную папку вне OBS и сохраните ZIP за её пределами: " + folder);
            foreach (var file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions {
                RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                token.ThrowIfCancellationRequested();
                Add(file, true);
            }
        }
        foreach (var file in configFiles)
        {
            token.ThrowIfCancellationRequested();
            if (CI.Equals(Path.GetDirectoryName(file), Path.Combine(root,"basic","scenes")) && CI.Equals(Path.GetExtension(file),".json"))
            {
                var scene = JsonNode.Parse(File.ReadAllText(file));
                if(includeVst) CollectVst(scene,output);
                Walk(scene, s => { if (Local(s) is string path) Add(path); return s; });
            }
            if (Under(file, Path.Combine(root,"scripts")) && Code.Contains(Path.GetExtension(file))) queue.Enqueue(file);
        }
        Files.ExceptWith(VstHashes.Keys);
        while (queue.TryDequeue(out var file))
        {
            token.ThrowIfCancellationRequested();
            if (!seen.Add(file)) continue;
            if (new FileInfo(file).Length > 8_388_608) { Missing.Add("Не проверены зависимости: " + file); continue; }
            foreach (Match match in Literal.Matches(File.ReadAllText(file)))
            {
                var value = Local(match.Value) ?? match.Value.Split('?', '#')[0];
                var dataFile = Path.GetExtension(value).ToLowerInvariant() is ".json" or ".ini" or ".toml" or ".yaml" or ".yml" or ".cfg";
                if (!Assets.Contains(Path.GetExtension(value)) && !dataFile) continue;
                if (Local(value) is string absolute)
                {
                    if (!dataFile || (Under(absolute,Path.GetDirectoryName(file)!) && File.Exists(absolute))) Add(absolute,dataFile);
                }
                else if (!Path.IsPathRooted(value) && value.IndexOfAny(Path.GetInvalidPathChars()) < 0
                    && value.IndexOfAny([':', '*', '|', '$', '{', '}']) < 0)
                {
                    var dir = Path.GetDirectoryName(file)!;
                    var candidate = Path.GetFullPath(value, dir);
                    if (Under(candidate, dir) && !Under(file,root) && File.Exists(candidate)) Add(candidate,dataFile);
                }
            }
        }
    }

    public static int Relink(JsonElement manifest, string stage, string target, CancellationToken token,string? vstRoot,ObsPluginBackup.Changes changes,bool includeVst)
    {
        if (!manifest.TryGetProperty("originalConfig", out var original)) return 0;
        var old = Local(original.GetString() ?? "") ?? throw new InvalidDataException("Некорректная папка OBS.");
        var folder = manifest.GetProperty("mediaFolder").GetString() ?? "";
        if (!Regex.IsMatch(folder, @"^TST-Media-[a-f0-9]{32}\z")) throw new InvalidDataException("Неверный каталог ресурсов.");
        var media = Path.Combine(stage,folder);
        int separate=0;
        var vst = includeVst ? VerifyVst(manifest,stage,target,token,vstRoot,changes,out separate) : new Dictionary<string,string>(CI);
        if (manifest.GetProperty("externalFiles").GetInt32() !=
            (Directory.Exists(media) ? Directory.EnumerateFiles(media,"*",SearchOption.AllDirectories).Count() : 0))
            throw new InvalidDataException("В архиве не хватает файлов оформления.");
        string Rewrite(string value)
        {
            var src = Local(value);
            if (src == null) return value;
            string relative;
            if (Under(src,old)) relative = Path.GetRelativePath(old,src);
            else
            {
                relative = Path.Combine(folder,src[0].ToString(),src[3..]);
                var bundled = Path.Combine(stage, relative);
                if (File.Exists(src) && !File.Exists(Path.Combine(Path.GetDirectoryName(bundled)!,"credits-config.json"))
                    && Path.GetExtension(src).ToLowerInvariant() is not (".py" or ".lua")) return value;
            }
            if (!File.Exists(Path.Combine(stage,relative))) return value;
            var dest = Path.Combine(target,relative);
            if (value.StartsWith("file:///",StringComparison.OrdinalIgnoreCase))
            {
                var uri = new Uri(value);
                return new Uri(dest).AbsoluteUri + uri.Query + uri.Fragment;
            }
            return value.Contains('/') ? dest.Replace('\\','/') : dest;
        }
        var scenes = Path.Combine(stage,"basic","scenes");
        if (Directory.Exists(scenes))
        foreach (var file in Directory.EnumerateFiles(scenes,"*.json"))
        {
            token.ThrowIfCancellationRequested();
            var scene = JsonNode.Parse(File.ReadAllText(file));
            var changed=false;
            foreach (var settings in VstSettings(scene).ToArray())
            {
                var originalPath = settings["plugin_path"]!.ToString();
                if (Local(originalPath) is not string src || !vst.TryGetValue(src,out var dst)) continue;
                var mapped=dst.Replace('\\','/');
                if (mapped == originalPath) continue;
                settings["plugin_path"]=mapped;
                changed=true;
            }
            if (Walk(scene, Rewrite) || changed) File.WriteAllText(file,scene!.ToJsonString(new JsonSerializerOptions { WriteIndented=true }));
        }
        foreach (var dir in Directory.EnumerateDirectories(stage,"TST-Media-*").Append(Path.Combine(stage,"scripts")))
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir,"*",SearchOption.AllDirectories))
            {
                token.ThrowIfCancellationRequested();
                if (!Code.Contains(Path.GetExtension(file)) || new FileInfo(file).Length > 8_388_608) continue;
                if (CI.Equals(old,target) && !CI.Equals(dir,media) && !CI.Equals(dir,Path.Combine(stage,"scripts"))) continue;
                using var reader = new StreamReader(file, new UTF8Encoding(false,true),true);
                string before;
                try { before = reader.ReadToEnd(); } catch (DecoderFallbackException) { continue; }
                var encoding = reader.CurrentEncoding;
                reader.Close();
                var after = Literal.Replace(before, m => {
                    var mapped = Rewrite(m.Value);
                    if (mapped == m.Value) return mapped;
                    return mapped.Replace('\\','/');
                });
                if (after != before) File.WriteAllText(file,after,
                    CI.Equals(Path.GetExtension(file),".ps1") && encoding.CodePage==65001 ? new UTF8Encoding(true) : encoding);
            }
        }
        return separate;
    }
}
