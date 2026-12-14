using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MediaDownloader;

internal enum AudioNaming { ArtistTitle, TitleArtist, TitleOnly, SourceTitle }

internal sealed record AudioMetadata(string Artist,string Title,string SourceTitle,string? Album)
{
    internal string? AlbumArtist {get;init;}
    internal string? Date {get;init;}
    internal string? Isrc {get;init;}
    internal const string PrintTemplate="{\"id\":%(id)j,\"title\":%(title)j,\"track\":%(track)j,\"artist\":%(artist)j,\"artists\":%(artists)j,\"creator\":%(creator)j,\"channel\":%(channel)j,\"uploader\":%(uploader)j,\"album\":%(album)j,\"duration\":%(duration)j}";
    private static string? Field(JsonElement data,string name)
    {
        if(data.ValueKind!=JsonValueKind.Object)return null;
        var s=QueueProgress.Str(data,name);
        return string.IsNullOrWhiteSpace(s)||s=="null"||s=="—"?null:s.Trim();
    }
    private static string? Artists(JsonElement data)
    {
        if(data.ValueKind!=JsonValueKind.Object||!data.TryGetProperty("artists",out var values)||values.ValueKind!=JsonValueKind.Array)return null;
        string result=string.Join(", ",values.EnumerateArray().Where(v=>v.ValueKind==JsonValueKind.String)
            .Select(v=>v.GetString()?.Trim()).Where(v=>!string.IsNullOrWhiteSpace(v)));
        return result.Length==0?null:result;
    }
    // Only remove labels describing the video presentation, not musical versions.
    // Preserve remix, live, acoustic, instrumental, sped-up and remaster qualifiers.
    private const string PresentationLabel=@"(?:(?:official\s+)?(?:music\s+video|audio|video|lyric\s+video|lyrics\s+video|visualizer|visualiser)|official\s+lyrics|lyrics|resm[iİıî]\s+(?:klip|video|ses))";
    internal static string CleanWebTitle(string title)
    {
        string clean=title.Trim();
        for(int i=0;i<4;i++)
        {
            string next=Regex.Replace(clean,@"\s*(?:\(\s*"+PresentationLabel+@"\s*\)|\[\s*"+PresentationLabel+@"\s*\]|\s+[-–—|]\s+"+PresentationLabel+@")\s*$","",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant).Trim();
            if(next.Length==0||next==clean)break;
            clean=next;
        }
        return clean;
    }
    internal static AudioMetadata FromWeb(JsonElement data,string fallbackTitle,string? fallbackChannel=null)
    {
        string raw=Field(data,"title")??fallbackTitle;
        string? artist=Field(data,"artist")??Artists(data)??Field(data,"creator");
        string? title=Field(data,"track");
        // Conventional "Artist - Title" is a better fallback than a label/uploader.
        var split=Regex.Split(raw,@"\s+[-–—]\s+",RegexOptions.None,TimeSpan.FromMilliseconds(100));
        if(artist==null && split.Length>=2 && split[0].Trim().Length>0 && split[1].Trim().Length>0)
        {
            artist=split[0].Trim();
            title??=string.Join(" - ",split.Skip(1)).Trim();
        }
        artist??=Field(data,"channel")??Field(data,"uploader")??fallbackChannel;
        if(!string.IsNullOrWhiteSpace(artist))
            artist=Regex.Replace(artist.Trim(),@"\s+-\s+Topic$","",RegexOptions.IgnoreCase);
        artist=string.IsNullOrWhiteSpace(artist)||artist=="—"?"Bilinmeyen sanatçı":artist;
        title??=raw;
        // Strip a repeated, independently known artist prefix, including the common
        // colon-separated video heading. Do not guess an artist from an arbitrary title.
        title=StripArtistPrefix(title,artist,Field(data,"track")==null||title==raw);
        return new AudioMetadata(artist,CleanWebTitle(string.IsNullOrWhiteSpace(title)?raw:title),raw,Field(data,"album"));
    }
    internal static string StripArtistPrefix(string title,string artist,bool allowSpace)
    {
        if(string.IsNullOrWhiteSpace(artist)||artist=="Bilinmeyen sanatçı")return title;
        string separator=allowSpace?@"(?:\s*[:：]\s*|\s+[-–—]\s+|\s+)":@"(?:\s*[:：]\s*|\s+[-–—]\s+)";
        var match=Regex.Match(title.Trim(),@"^"+Regex.Escape(artist)+separator+@"(?<title>.+)$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        return match.Success&&!string.IsNullOrWhiteSpace(match.Groups["title"].Value)?
            match.Groups["title"].Value.Trim():title;
    }
    internal static AudioMetadata FromSpotify(JsonElement data,string fallback)
    {
        string title=Field(data,"name")??fallback;
        string artist=Artists(data)??Field(data,"artist")??"Bilinmeyen sanatçı";
        return new AudioMetadata(artist,title,artist+" - "+title,Field(data,"album_name")){AlbumArtist=Field(data,"album_artist")};
    }
    internal string FileName(AudioNaming naming,string extension)
    {
        string stem=naming switch {AudioNaming.TitleArtist=>Title+" - "+Artist,AudioNaming.TitleOnly=>Title,
            AudioNaming.SourceTitle=>SourceTitle,_=>Artist+" - "+Title};
        var invalid=Path.GetInvalidFileNameChars();
        stem=new string(stem.Select(c=>invalid.Contains(c)||char.IsControl(c)?'_':c).ToArray()).Trim(' ','.');
        if(stem.Length>160){stem=stem[..160];if(char.IsHighSurrogate(stem[^1]))stem=stem[..^1];stem=stem.TrimEnd(' ','.');}
        if(string.IsNullOrWhiteSpace(stem))stem="Parça";
        if(Regex.IsMatch(stem,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)",RegexOptions.IgnoreCase))stem="_"+stem;
        return stem+extension;
    }
    internal static string? YoutubeId(string url)
    {
        if(!Engine.IsYoutubeVideo(url))return null;
        var u=new Uri(url);
        if(u.Host=="youtu.be"||u.AbsolutePath.StartsWith("/shorts/",StringComparison.Ordinal))
            return u.AbsolutePath.TrimEnd('/').Split('/').Last();
        var m=Regex.Match(u.Query,@"(?:\?|&)v=([A-Za-z0-9_-]{11})(?:&|$)");
        return m.Success?m.Groups[1].Value:null;
    }
    internal static string? CoverUrl(string url,JsonElement downloaded)
    {
        string? id=YoutubeId(url);
        // A missing print event is not a different ID. The single-video URL
        // still identifies the selected thumbnail; reject explicit mismatches.
        string? reported=Field(downloaded,"id");
        return id!=null && (reported==null||reported==id)?"https://i.ytimg.com/vi/"+id+"/hqdefault.jpg":null;
    }
    internal static IReadOnlyList<string> CoverCandidates(string url,JsonElement downloaded)
    {
        string? high=CoverUrl(url,downloaded);
        if(high==null)return Array.Empty<string>();
        return new[]{high.Replace("/hqdefault.jpg","/mqdefault.jpg"),high,high.Replace("/hqdefault.jpg","/default.jpg")};
    }
    internal static bool HasAttachedPicture(string probeJson)
    {
        using var doc=JsonDocument.Parse(probeJson);
        return doc.RootElement.TryGetProperty("streams",out var streams)&&streams.ValueKind==JsonValueKind.Array&&
            streams.EnumerateArray().Any(s=>Field(s,"codec_type")=="video"&&s.TryGetProperty("disposition",out var d)&&
                d.TryGetProperty("attached_pic",out var v)&&v.ValueKind==JsonValueKind.Number&&v.GetInt32()==1);
    }
    internal List<string> TagArgs(string input,string output,string? cover)
    {
        var args=new List<string>{"-hide_banner","-nostdin","-v","error","-n","-i",input};
        if(cover!=null)args.AddRange(new[]{"-i",cover});
        // Discard all inherited picture streams and tags. Only this track's artwork is mapped.
        args.AddRange(new[]{"-map","0:a:0","-map_metadata","-1","-map_chapters","-1","-c:a","copy"});
        if(cover!=null)args.AddRange(new[]{"-map","1:v:0","-c:v","mjpeg","-disposition:v:0","attached_pic",
            "-metadata:s:v:0","title=Album cover","-metadata:s:v:0","comment=Cover (Front)"});
        args.AddRange(new[]{"-metadata","title="+Title,"-metadata","artist="+Artist});
        if(!string.IsNullOrWhiteSpace(Album))args.AddRange(new[]{"-metadata","album="+Album});
        if(!string.IsNullOrWhiteSpace(AlbumArtist))args.AddRange(new[]{"-metadata","album_artist="+AlbumArtist});
        if(Date!=null)args.AddRange(new[]{"-metadata","date="+Date});
        if(Isrc!=null)args.AddRange(new[]{"-metadata","ISRC="+Isrc});
        if(Path.GetExtension(output).Equals(".mp3",StringComparison.OrdinalIgnoreCase))
            args.AddRange(new[]{"-id3v2_version","3"});
        args.Add(output);return args;
    }
}
