using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MediaDownloader;

internal static class WebAudioNames
{
    private static readonly Regex LegacySuffix=new(@"^(.+) \[([A-Za-z0-9_-]{11})\](\.(?:mp3|m4a|opus|flac|wav))$",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
    internal static string? CleanName(string name)
    {
        var match=LegacySuffix.Match(name);
        return match.Success?match.Groups[1].Value+match.Groups[3].Value:null;
    }
    internal static string MoveUnique(string source,string folder,string name)
    {
        if(name!=Path.GetFileName(name)||string.IsNullOrWhiteSpace(name)||name is "." or "..")
            throw new IOException("Geçersiz dosya adı.");
        string stem=Path.GetFileNameWithoutExtension(name),ext=Path.GetExtension(name);
        string dest=Path.Combine(folder,name);
        int n=2;
        while(File.Exists(dest)||Directory.Exists(dest))dest=Path.Combine(folder,stem+" ("+(n++)+")"+ext);
        File.Move(source,dest);return dest;
    }
    internal static int CleanExisting(string folder)
    {
        int count=0;
        foreach(string path in Directory.EnumerateFiles(folder).ToArray())
        {
            string? name=CleanName(Path.GetFileName(path));
            if(name==null)continue;
            MoveUnique(path,folder,name);count++;
        }
        return count;
    }
}
