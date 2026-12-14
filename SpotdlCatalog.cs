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
    internal static JsonElement? Select(string json,AudioMetadata tags,double seconds)
    {
        if(!double.IsFinite(seconds)||seconds<=0)return null;
        using var doc=JsonDocument.Parse(json);
        if(doc.RootElement.ValueKind!=JsonValueKind.Array)return null;
        var matches=doc.RootElement.EnumerateArray().Where(t=>
        {
            if(t.ValueKind!=JsonValueKind.Object)return false;
            string? url=QueueProgress.Str(t,"url");
            if(url==null||!Engine.IsSpotifyTrack(url))return false;
            var candidate=AudioMetadata.FromSpotify(t,"");
            if(Norm(candidate.Artist)!=Norm(tags.Artist)||Norm(candidate.Title)!=Norm(AudioMetadata.CleanWebTitle(tags.Title)))return false;
            if(!string.IsNullOrWhiteSpace(tags.Album)&&!string.IsNullOrWhiteSpace(candidate.Album)&&
                Norm(candidate.Album)!=Norm(tags.Album))return false;
            return double.TryParse(QueueProgress.Str(t,"duration"),NumberStyles.Float,CultureInfo.InvariantCulture,out double length)
                &&double.IsFinite(length)&&length>0&&Math.Abs(length-seconds)<=5;
        }).GroupBy(t=>Engine.SpotifyId(QueueProgress.Str(t,"url")),StringComparer.Ordinal).Select(g=>g.First()).ToArray();
        return matches.Length==1?matches[0].Clone():null;
    }
    internal static AudioMetadata Apply(AudioMetadata original,JsonElement track)
    {
        var found=AudioMetadata.FromSpotify(track,original.Title);
        return original with {Artist=found.Artist,Title=found.Title,Album=found.Album??original.Album,
            Date=QueueProgress.Str(track,"date")??QueueProgress.Str(track,"year"),
            Isrc=QueueProgress.Str(track,"isrc")};
    }
}
