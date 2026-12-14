using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MediaDownloader;

internal sealed record CatalogPrefetch(string Query,Task<string?> Result,int QueryCount);

internal sealed record CatalogChoice(JsonElement Track,bool CoverOnly);

internal static class SpotdlCatalog
{
    private static string Norm(string s)=>Regex.Replace(s.Normalize(NormalizationForm.FormKC).ToUpperInvariant(),@"[^\p{L}\p{N}]+"," ").Trim();
    internal static string? Query(AudioMetadata tags)
    {
        if(string.IsNullOrWhiteSpace(tags.Artist)||tags.Artist=="Bilinmeyen sanatçı"||string.IsNullOrWhiteSpace(tags.Title))return null;
        string q=tags.Artist.Trim()+" - "+AudioMetadata.CleanWebTitle(tags.Title);
        // Do not interpret untrusted media tags as links, options, files or spotDL directives.
        if(q.Length>350||q.StartsWith('-')||q.Any(char.IsControl)||q.Contains('|')||
            q.Contains('/')||q.Contains('\\')||q.Contains(".spotdl",StringComparison.OrdinalIgnoreCase)||
            Regex.IsMatch(q,@"\b(?:https?|file|spotify|ytsearch|ytmusic|soundcloud):",RegexOptions.IgnoreCase))return null;
        // A colon in an ordinary song title is punctuation, not a source directive.
        // Pass only a plain text search query, never arbitrary links or options.
        return Regex.Replace(q.Replace(':',' ').Replace('：',' '),@"\s+"," ").Trim();
    }
    internal static List<string> SaveArgs(string query,string output,string ffmpeg)=>SaveArgs(new[]{query},output,ffmpeg);
    internal static List<string> SaveArgs(IEnumerable<string> queries,string output,string ffmpeg)
    {
        var args=new List<string>{"save"};
        args.AddRange(queries);
        args.AddRange(new[]{"--save-file",output,"--ffmpeg",ffmpeg,"--threads","1","--max-retries","1",
            "--headless","--simple-tui","--lyrics"});
        return args;
    }
    private static string WithoutRemaster(string value)
    {
        // Only a mastering edition, never a live, remix, acoustic, demo or speed variant.
        const string label=@"(?:(?:19|20)\d{2}\s+)?remaster(?:ed)?(?:\s+(?:19|20)\d{2})?";
        return Regex.Replace(value.Trim(),@"\s*(?:\(\s*"+label+@"\s*\)|\[\s*"+label+@"\s*\]|\s+[-–—]\s+"+label+@")\s*$",
            "",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant).Trim();
    }
    private static double Duration(JsonElement track)=>
        double.TryParse(QueueProgress.Str(track,"duration"),NumberStyles.Float,CultureInfo.InvariantCulture,out double d)&&
            double.IsFinite(d)&&d>0?d:0;
    internal static CatalogChoice? Choose(string json,AudioMetadata tags,double seconds,Action<string>? diagnostic=null,bool allowCoverEdition=true)
    {
        if(!double.IsFinite(seconds)||seconds<=0)return null;
        using var doc=JsonDocument.Parse(json);
        if(doc.RootElement.ValueKind!=JsonValueKind.Array){diagnostic?.Invoke("spotDL: katalog çıktısı liste değil.");return null;}
        string title=AudioMetadata.CleanWebTitle(tags.Title);
        var exact=new List<JsonElement>();
        var editions=new List<JsonElement>();
        int count=0;
        foreach(var track in doc.RootElement.EnumerateArray())
        {
            if(track.ValueKind!=JsonValueKind.Object)continue;
            string? url=QueueProgress.Str(track,"url");
            if(url==null||!Engine.IsSpotifyTrack(url))continue;
            var candidate=AudioMetadata.FromSpotify(track,"");
            double length=Duration(track);
            bool artist=Norm(candidate.Artist)==Norm(tags.Artist);
            bool duration=length>0&&Math.Abs(length-seconds)<=5;
            bool name=Norm(candidate.Title)==Norm(title);
            bool album=string.IsNullOrWhiteSpace(tags.Album)||string.IsNullOrWhiteSpace(candidate.Album)||Norm(candidate.Album)==Norm(tags.Album);
            bool baseName=Norm(WithoutRemaster(candidate.Title))==Norm(title);
            bool baseAlbum=album||(!string.IsNullOrWhiteSpace(candidate.Album)&&Norm(WithoutRemaster(candidate.Album))==Norm(tags.Album!));
            // Prefer the exact recording. A uniquely matching remaster may supply
            // cover art and album identity for an unqualified source title; never copy its ISRC/date.
            bool sourceUnqualified=Norm(WithoutRemaster(title))==Norm(title);
            bool edition=(candidate.Title!=WithoutRemaster(candidate.Title)||
                (!string.IsNullOrWhiteSpace(candidate.Album)&&candidate.Album!=WithoutRemaster(candidate.Album)));
            if(artist&&duration&&name&&album)exact.Add(track.Clone());
            else if(allowCoverEdition&&artist&&duration&&sourceUnqualified&&baseName&&baseAlbum&&edition&&
                !string.IsNullOrWhiteSpace(QueueProgress.Str(track,"cover_url")))
                editions.Add(track.Clone());
            if(count++<5)
            {
                var reasons=new List<string>();
                if(!artist)reasons.Add("sanatçı");
                if(!name)reasons.Add("başlık");
                if(!album)reasons.Add("albüm");
                if(!duration)reasons.Add("süre");
                diagnostic?.Invoke($"spotDL aday: {candidate.Artist} - {candidate.Title} | albüm: {candidate.Album??"?"} | süre: {length:0.#} sn / dosya {seconds:0.#} sn | "+
                    (reasons.Count==0?"tam eşleşme":string.Join(", ",reasons)+" farklı"));
            }
        }
        JsonElement[] Unique(List<JsonElement> rows)=>rows.GroupBy(t=>Engine.SpotifyId(QueueProgress.Str(t,"url")),StringComparer.Ordinal).Select(g=>g.First()).ToArray();
        var strict=Unique(exact);
        if(strict.Length==1)return new CatalogChoice(strict[0],false);
        if(strict.Length>1){diagnostic?.Invoke("spotDL: birden fazla tam eşleşme; otomatik seçim yapılmadı.");return null;}
        var compatible=Unique(editions);
        if(compatible.Length==1)return new CatalogChoice(compatible[0],true);
        if(compatible.Length>1)diagnostic?.Invoke("spotDL: birden fazla remaster adayı; otomatik kapak seçilmedi.");
        if(count==0)diagnostic?.Invoke("spotDL: geçerli Spotify parça adayı dönmedi.");
        return null;
    }
    internal static JsonElement? Select(string json,AudioMetadata tags,double seconds)=>Choose(json,tags,seconds,null,false)?.Track;
    internal static AudioMetadata Apply(AudioMetadata original,JsonElement track)
    {
        var found=AudioMetadata.FromSpotify(track,original.Title);
        return original with {Artist=found.Artist,Title=found.Title,Album=found.Album??original.Album,
            AlbumArtist=found.AlbumArtist??original.AlbumArtist,
            Date=QueueProgress.Str(track,"date")??QueueProgress.Str(track,"year"),
            Isrc=QueueProgress.Str(track,"isrc")};
    }
    internal static AudioMetadata ApplyRemasterAlbum(AudioMetadata original,JsonElement track)
    {
        var found=AudioMetadata.FromSpotify(track,original.Title);
        string? album=original.Album;
        if(string.IsNullOrWhiteSpace(album)&&!string.IsNullOrWhiteSpace(found.Album))
        {
            string baseAlbum=WithoutRemaster(found.Album);
            album=string.IsNullOrWhiteSpace(baseAlbum)?found.Album:baseAlbum;
        }
        // Retain known source values, and use only album-level identity from the
        // compatible remaster. Never inherit edition-specific recording IDs or dates.
        return original with {Album=album,AlbumArtist=original.AlbumArtist??found.AlbumArtist};
    }
}
