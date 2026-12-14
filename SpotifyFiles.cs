using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MediaDownloader;

internal sealed class SpotifyFiles:IDisposable
{
    private static readonly Regex Prefix=new(@"^\[([A-Za-z0-9]{22})\] (.+)$",RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Extensions=new(StringComparer.OrdinalIgnoreCase){".mp3",".m4a",".opus",".flac",".wav"};
    private readonly string folder,index;
    private readonly Dictionary<string,string> entries;
    private readonly Dictionary<string,string> originals=new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<string> log;
    internal string Stage {get;}
    [DllImport("kernel32.dll",EntryPoint="CreateHardLinkW",CharSet=CharSet.Unicode,SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newName,string existingName,IntPtr reserved);
    internal static string? CleanName(string name)
    {
        var m=Prefix.Match(name);
        return m.Success&&Extensions.Contains(Path.GetExtension(name))?m.Groups[2].Value:null;
    }
    private static bool IsName(string s)=>!string.IsNullOrWhiteSpace(s)&&s==Path.GetFileName(s)&&s is not ("." or "..");
    private static string IndexPath(string folder,string root)
    {
        string key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).ToUpperInvariant())));
        return Path.Combine(root,"file-index",key+".json");
    }
    private static Dictionary<string,string> Load(string index)
    {
        if(!File.Exists(index))return new(StringComparer.OrdinalIgnoreCase);
        var raw=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(index))??new();
        return new(raw.Where(x=>IsName(x.Key)&&CleanName(x.Key)!=null&&IsName(x.Value)&&Extensions.Contains(Path.GetExtension(x.Value))),StringComparer.OrdinalIgnoreCase);
    }
    private static void Save(string index,Dictionary<string,string> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(index)!);
        string tmp=index+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(tmp,JsonSerializer.Serialize(entries));File.Move(tmp,index,true);}
        finally{try{File.Delete(tmp);}catch{}}
    }
    private static string Promote(string source,string originalName,string folder,string index,Dictionary<string,string> entries,string? preferredName=null)
    {
        string clean=preferredName??CleanName(originalName)??throw new IOException("Parça kimliği bulunamadı.");
        if(!IsName(clean))throw new IOException("Geçersiz dosya adı.");
        string dest=Path.Combine(folder,clean),stem=Path.GetFileNameWithoutExtension(clean),ext=Path.GetExtension(clean);
        int n=2;
        while(File.Exists(dest)||Directory.Exists(dest))dest=Path.Combine(folder,stem+" ("+(n++)+")"+ext);
        entries.TryGetValue(originalName,out string? previous);
        entries[originalName]=Path.GetFileName(dest);
        try{Save(index,entries);File.Move(source,dest);}
        catch
        {
            if(previous==null)entries.Remove(originalName);else entries[originalName]=previous;
            try{Save(index,entries);}catch{}
            throw;
        }
        return dest;
    }
    // Explicit cleanup of existing prefixed files; no audio conversion or deletion.
    internal static int CleanExisting(string folder,string? root=null)
    {
        folder=Path.GetFullPath(folder);
        string index=IndexPath(folder,root??Engine.Root);
        var entries=Load(index);
        int count=0;
        foreach(string path in Directory.EnumerateFiles(folder).ToArray())
        {
            string name=Path.GetFileName(path);
            if(CleanName(name)==null)continue;
            // If the previous migration was interrupted, preserve both copies.
            Promote(path,name,folder,index,entries);count++;
        }
        return count;
    }
    internal SpotifyFiles(string folder,string extension,Action<string> log,string? root=null)
    {
        this.folder=Path.GetFullPath(folder);this.log=log;
        Directory.CreateDirectory(this.folder);
        index=IndexPath(this.folder,root??Engine.Root);entries=Load(index);
        Stage=Path.Combine(this.folder,".media-downloader-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Stage);
        try
        {
            try{File.SetAttributes(Stage,File.GetAttributes(Stage)|FileAttributes.Hidden);}catch{}
            void Alias(string name,string source)
            {
                if(originals.ContainsKey(name))return;
                if(!File.Exists(source)||new FileInfo(source).Length==0)return;
                string dest=Path.Combine(Stage,name);
                if(!CreateHardLink(dest,source,IntPtr.Zero))File.Copy(source,dest);
                originals.Add(name,source);
            }
            foreach(var entry in entries)
                if(Path.GetExtension(entry.Key).Equals(extension,StringComparison.OrdinalIgnoreCase))
                    Alias(entry.Key,Path.Combine(this.folder,entry.Value));
            foreach(string path in Directory.EnumerateFiles(this.folder))
            {
                string name=Path.GetFileName(path);
                if(CleanName(name)!=null&&Path.GetExtension(name).Equals(extension,StringComparison.OrdinalIgnoreCase))
                    Alias(name,path);
            }
        }
        catch{Dispose();throw;}
    }
    internal void PublishVerified(string id,string extension,string? preferredName=null)
    {
        var matches=Directory.EnumerateFiles(Stage).Where(p=>Path.GetFileName(p).StartsWith("["+id+"] ",StringComparison.Ordinal)
            &&Path.GetExtension(p).Equals(extension,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(matches.Length!=1)throw new IOException("Doğrulanan dosya tekil olarak bulunamadı.");
        string staged=matches[0],name=Path.GetFileName(staged);
        if(originals.TryGetValue(name,out string? original)&&File.Exists(original))
        {
            // Previously indexed files already have a clean public name.
            if(CleanName(Path.GetFileName(original))!=null)
            {
                string dest=Promote(original,name,folder,index,entries);
                log("Dosya adı temizlendi: "+Path.GetFileName(dest));
            }
            File.Delete(staged);originals.Remove(name);
        }
        else
        {
            string dest=Promote(staged,name,folder,index,entries,preferredName);
            log("Dosya kaydedildi: "+Path.GetFileName(dest));
        }
    }
    public void Dispose()
    {
        if(!Directory.Exists(Stage))return;
        foreach(var pair in originals)
        {
            try
            {
                // Only remove a staging alias when the source still exists.
                if(File.Exists(pair.Value))File.Delete(Path.Combine(Stage,pair.Key));
            }
            catch{}
        }
        try
        {
            if(!Directory.EnumerateFileSystemEntries(Stage).Any())Directory.Delete(Stage);
            else
            {
                // Preserve unverified/unfinished files, rather than silently deleting them.
                try{File.SetAttributes(Stage,File.GetAttributes(Stage)&~FileAttributes.Hidden);}catch{}
                log("Doğrulanmamış çalışma dosyaları korundu: "+Stage);
            }
        }
        catch{}
    }
}
