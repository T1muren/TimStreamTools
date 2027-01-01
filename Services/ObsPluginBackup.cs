using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TimStreamTools.Services;

// Only OBS's package directory is writable. No absolute destinations from the ZIP.
internal sealed class ObsPluginBackup(string root, string? install, int major)
{
    internal const string Prefix = "obs-packages/";
    internal const string VstPrefix = "steinberg-vst/";
    internal static Dictionary<string,string> CollectVstTree(string? directory,List<string>? emptyFolders=null)
    {
        var files=new Dictionary<string,string>(CI);
        if(directory==null || !Directory.Exists(directory)) return files;
        CheckParents(directory);
        void Visit(string dir)
        {
            RejectLink(dir);
            foreach(var file in Directory.EnumerateFiles(dir))
            {
                RejectLink(file);
                var key=Path.GetRelativePath(directory,file).Replace('\\','/');
                Validate(key,true);
                files.Add(key,file);
            }
            var children=Directory.GetDirectories(dir);
            if(emptyFolders!=null && children.Length==0 && dir!=directory && !Directory.EnumerateFiles(dir).Any())
                emptyFolders.Add(Path.GetRelativePath(directory,dir).Replace('\\','/'));
            foreach(var child in children) Visit(child);
        }
        Visit(directory);
        return files;
    }

    internal static void CheckParents(string directory)
    {
        for(var dir=new DirectoryInfo(directory);dir!=null;dir=dir.Parent)
            if(dir.Exists || dir.LinkTarget!=null) RejectLink(dir.FullName);
    }
    static readonly StringComparer CI = StringComparer.OrdinalIgnoreCase;
    static readonly HashSet<string> Core = new(("aja-output-ui aja coreaudio-encoder decklink-captions decklink-output-ui decklink frontend-tools image-source nv-filters obs-browser obs-ffmpeg obs-filters obs-nvenc obs-outputs obs-qsv11 obs-text obs-transitions obs-vst obs-webrtc obs-websocket obs-x264 rtmp-services text-freetype2 vlc-video win-capture win-dshow win-wasapi chrome_elf libcef libEGL libGLESv2 advanced-scene-switcher-lib").Split(' '),CI);
    internal int Major => major;
    internal string Root => root;
    internal Dictionary<string,string> Collect()
    {
        var files = new Dictionary<string,string>(CI);
        var packages = new HashSet<string>(CI);
        void Tree(string dir, string prefix)
        {
            if (!Directory.Exists(dir)) return;
            RejectLink(dir);
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                RejectLink(f);
                if (!f.EndsWith(".tmp",StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".lock",StringComparison.OrdinalIgnoreCase))
                    files.Add(prefix+"/"+Path.GetFileName(f),f);
            }
            foreach (var sub in Directory.EnumerateDirectories(dir)) Tree(sub,prefix+"/"+Path.GetFileName(sub));
        }
        void Packages(string dir,bool flat)
        {
            if (!Directory.Exists(dir)) return;
            RejectLink(dir);
            foreach(var sub in Directory.EnumerateDirectories(dir))
            {
                RejectLink(sub);
                var name=Path.GetFileName(sub);
                if (Core.Contains(name) || packages.Contains(name)) continue;
                var bin=flat ? sub : Path.Combine(sub,"bin","64bit");
                if (!Directory.Exists(bin) || !Directory.EnumerateFiles(bin,"*.dll").Any()) continue;
                Tree(sub,name);
                packages.Add(name);
            }
        }
        if(major>=33) Packages(root,true);
        if(install!=null)
        {
            var legacy=Path.Combine(install,"obs-plugins","64bit");
            if(Directory.Exists(legacy))
            foreach(var dll in Directory.EnumerateFiles(legacy,"*.dll"))
            {
                var name=Path.GetFileNameWithoutExtension(dll);
                if(Core.Contains(name) || !packages.Add(name)) continue;
                RejectLink(dll);
                var bin=major>=33 ? name : name+"/bin/64bit";
                files.Add(bin+"/"+Path.GetFileName(dll),dll);
                Tree(Path.Combine(install,"data","obs-plugins",name),name+"/data");
                Tree(Path.Combine(legacy,name+"-plugins"),bin+"/"+name+"-plugins");
                var lib=Path.Combine(legacy,name+"-lib.dll");
                if(File.Exists(lib)){ RejectLink(lib); files.Add(bin+"/"+Path.GetFileName(lib),lib); }
            }
            Packages(Path.Combine(install,"data","plugins"),false);
        }
        Packages(root,false);
        foreach(var key in files.Keys) Validate(key);
        return files;
    }

    static void RejectLink(string path)
    {
        if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Ссылка в папке плагинов: "+path);
    }

    internal static void Validate(string key, bool vst=false)
    {
        var parts=key.Split('/');
        if((!vst && (parts.Length<2 || Core.Contains(parts[0]))) || parts.Any(p=>p.Length==0 || p.EndsWith('.') ||
            p.EndsWith(' ') || p.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
            Regex.IsMatch(p,@"^(COM\d|LPT\d|CON|AUX|PRN|NUL)(\.|$)",RegexOptions.IgnoreCase)))
            throw new InvalidDataException("Недопустимый путь плагина: "+key);
    }

    internal static string Hash(Stream input) => Convert.ToHexString(SHA256.HashData(input));

    internal sealed class Changes : IDisposable
    {
        readonly List<(string File,string? Old)> undo = [];
        readonly List<string> createdDirectories = [];
        internal void CreateFolder(string path)
        {
            if(Directory.Exists(path)) return;
            var absent=new Stack<string>();
            for(var d=new DirectoryInfo(path);d!=null && !d.Exists;d=d.Parent) absent.Push(d.FullName);
            foreach(var folder in absent)
            {
                Directory.CreateDirectory(folder);
                createdDirectories.Add(folder);
            }
        }
        bool committed;
        internal void Install(string temp,string path,bool replace=true)
        {
            string? old=null;
            if(replace && File.Exists(path))
            {
                old=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                File.Replace(temp,path,old);
            }
            else File.Move(temp,path);
            undo.Add((path,old));
        }
        internal void Commit() => committed=true;
        public void Dispose()
        {
            List<string> errors=[];
            foreach(var (file,old) in undo.AsEnumerable().Reverse())
            {
                try
                {
                    if(committed) { if(old!=null) File.Delete(old); }
                    else if(old!=null) File.Move(old,file,true);
                    else File.Delete(file);
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException)
                { if(!committed) errors.Add(old??file); }
            }
            if(!committed)
                foreach(var dir in createdDirectories.AsEnumerable().Reverse())
                    try { Directory.Delete(dir,false); } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
            if(errors.Count>0) throw new IOException("Не удалось откатить файлы плагинов: "+string.Join(", ",errors));
        }
    }

    internal void Restore(ZipArchive zip,JsonElement info,Changes changes,CancellationToken token,bool vst=false)
    {
        var prefix=vst ? VstPrefix : Prefix;
        var entries=zip.Entries.Where(e=>e.FullName.StartsWith(prefix,StringComparison.Ordinal)).ToArray();
        var hashes=info.TryGetProperty(vst ? "steinbergHashes" : "pluginHashes",out var hashesNode)
            ? hashesNode.Deserialize<Dictionary<string,string>>() : null;
        if(entries.Length!=(hashes?.Count??0)) throw new InvalidDataException("Неполный набор плагинов.");
        if(vst && info.TryGetProperty("emptyVstFolders",out var folders))
            foreach(var folder in folders.EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                var key=folder.GetString() ?? "";
                Validate(key,true);
                var dest=Path.Combine(root,key.Replace('/','\\'));
                CheckParents(dest);
                changes.CreateFolder(dest);
            }
        if(entries.Length==0) return;
        if(!vst && (major<=0 || info.GetProperty("obsMajor").GetInt32()!=major))
            throw new InvalidDataException("Для восстановления плагинов установите OBS той же основной версии, что в архиве: "+info.GetProperty("obsMajor").GetInt32()+".");
        var seen=new HashSet<string>(CI);
        var plan=new List<(ZipArchiveEntry Entry,string Path,string Hash)>();
        foreach(var e in entries)
        {
            token.ThrowIfCancellationRequested();
            var key=e.FullName[prefix.Length..];
            Validate(key,vst);
            if(!seen.Add(key) || !hashes!.TryGetValue(key,out var hash)) throw new InvalidDataException("Повтор или неизвестный файл плагина.");
            using(var stream=e.Open()) if(Hash(stream)!=hash) throw new InvalidDataException("Повреждён файл плагина: "+key);
            var path=Path.Combine(root,key.Replace('/','\\'));
            CheckParents(Path.GetDirectoryName(path)!);
            if(File.Exists(path))
            {
                RejectLink(path);
                using var current=File.OpenRead(path);
                if(Hash(current)==hash) continue;
                if(vst) throw new IOException("В папке VST уже есть другой файл. Переместите его и повторите импорт: "+path);
            }
            plan.Add((e,path,hash));
        }
        foreach(var (entry,path,hash) in plan)
        {
            token.ThrowIfCancellationRequested();
            changes.CreateFolder(Path.GetDirectoryName(path)!);
            var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                entry.ExtractToFile(tmp,false);
                using(var check=File.OpenRead(tmp)) if(Hash(check)!=hash) throw new IOException("Ошибка записи: "+path);
                changes.Install(tmp,path,replace:!vst);
            }
            finally { if(File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}
