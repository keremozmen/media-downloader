using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MediaDownloader;

internal enum MetadataSource { MusicBrainzOnly, MusicBrainzThenYoutube, YoutubeOnly, SpotdlOnly, SpotdlThenMusicBrainz }
internal sealed record CatalogMatch(AudioMetadata Tags,IReadOnlyList<string> Covers);

internal static class MusicBrainzMetadata
{
    private static readonly HttpClient Http=new(){Timeout=TimeSpan.FromSeconds(15)};
    private static readonly SemaphoreSlim Gate=new(1,1);
    private static DateTime nextRequest=DateTime.MinValue;
    static MusicBrainzMetadata()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("MediaDownloader/1.7.1 (+https://github.com/keremozmen/media-downloader)");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }
    private static string? S(JsonElement e,string key)=>e.ValueKind==JsonValueKind.Object?QueueProgress.Str(e,key):null;
    private static IEnumerable<JsonElement> Items(JsonElement e,string key)=>
        e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(key,out var a)&&a.ValueKind==JsonValueKind.Array?a.EnumerateArray().Where(x=>x.ValueKind==JsonValueKind.Object):Enumerable.Empty<JsonElement>();
    private static string Norm(string value)=>Regex.Replace(value.Normalize(NormalizationForm.FormKC).ToUpperInvariant(),@"[^\p{L}\p{N}]+"," ").Trim();
    private static string Quote(string value)=>"\""+value.Replace("\\","\\\\").Replace("\"","\\\"")+"\"";
    private static string Credit(JsonElement e)
    {
        var b=new StringBuilder();
        foreach(var a in Items(e,"artist-credit"))
        {
            string? name=S(a,"name");
            if(name==null&&a.TryGetProperty("artist",out var artist))name=S(artist,"name");
            b.Append(name);b.Append(S(a,"joinphrase"));
        }
        return b.ToString().Trim();
    }
    private static bool LengthMatches(JsonElement recording,double? seconds)
    {
        if(!seconds.HasValue)return true;
        return long.TryParse(S(recording,"length"),NumberStyles.Integer,CultureInfo.InvariantCulture,out long ms)&&
            ms>0&&Math.Abs(ms/1000.0-seconds.Value)<=5;
    }
    internal static CatalogMatch? Select(string json,AudioMetadata original,double? seconds)
    {
        using var doc=JsonDocument.Parse(json);
        // Do not silently assign a cover to a different remix, artist or recording.
        var matches=Items(doc.RootElement,"recordings")
            .Where(r=>S(r,"title") is string title&&Norm(title)==Norm(original.Title)&&Norm(Credit(r))==Norm(original.Artist)&&
                LengthMatches(r,seconds)&&Guid.TryParse(S(r,"id"),out _))
            .GroupBy(r=>S(r,"id"),StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).ToArray();
        if(matches.Length!=1)return null;
        var recording=matches[0];
        var releases=Items(recording,"releases").Where(r=>Guid.TryParse(S(r,"id"),out _)&&S(r,"title")!=null&&
            string.Equals(S(r,"status"),"Official",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(!string.IsNullOrWhiteSpace(original.Album))
            releases=releases.Where(r=>Norm(S(r,"title")!)==Norm(original.Album)).ToArray();
        // Multiple distinct album titles are ambiguous unless the source supplied the album.
        var groups=releases.GroupBy(r=>Norm(S(r,"title")!)).ToArray();
        var selected=groups.Length==1?groups[0].OrderBy(r=>S(r,"date")??"9999",StringComparer.Ordinal).Take(2).ToArray():Array.Empty<JsonElement>();
        string? album=selected.Length>0?S(selected[0],"title"):original.Album;
        string? date=selected.Length>0?S(selected[0],"date"):null;
        string? isrc=null;
        if(recording.TryGetProperty("isrcs",out var codes)&&codes.ValueKind==JsonValueKind.Array)
        {
            var valid=codes.EnumerateArray().Where(x=>x.ValueKind==JsonValueKind.String)
                .Select(x=>x.GetString()!).Where(x=>Regex.IsMatch(x,@"^[A-Z]{2}[A-Z0-9]{3}[0-9]{7}$")).Distinct().ToArray();
            if(valid.Length==1)isrc=valid[0];
        }
        var tags=original with { Artist=Credit(recording),Title=S(recording,"title")!,Album=album,Date=date,Isrc=isrc };
        var covers=selected.Select(r=>"https://coverartarchive.org/release/"+Guid.Parse(S(r,"id")!).ToString("D")+"/front-500").ToArray();
        return new CatalogMatch(tags,covers);
    }
    internal static async Task<CatalogMatch?> LookupAsync(AudioMetadata tags,double? seconds,Action<string> log,CancellationToken token)
    {
        if(string.IsNullOrWhiteSpace(tags.Artist)||tags.Artist=="Bilinmeyen sanatçı"||
            string.IsNullOrWhiteSpace(tags.Title)||tags.Artist.Length>250||tags.Title.Length>250)return null;
        await Gate.WaitAsync(token);
        try
        {
            string query="recording:"+Quote(tags.Title)+" AND artist:"+Quote(tags.Artist);
            string endpoint="https://musicbrainz.org/ws/2/recording/?query="+Uri.EscapeDataString(query)+"&fmt=json&limit=25";
            for(int attempt=0;attempt<2;attempt++)
            {
                var wait=nextRequest-DateTime.UtcNow;
                if(wait>TimeSpan.FromSeconds(10)){log("MusicBrainz bekleme sınırı etkin; katalog isteği atlandı.");return null;}
                if(wait>TimeSpan.Zero)await Task.Delay(wait,token);
                nextRequest=DateTime.UtcNow.AddMilliseconds(1100);
                using var response=await Http.GetAsync(endpoint,token);
                if((int)response.StatusCode is 429 or 503)
                {
                    var retry=response.Headers.RetryAfter;
                    var delay=retry?.Delta??(retry?.Date is DateTimeOffset date?date-DateTimeOffset.UtcNow:TimeSpan.FromSeconds(5));
                    if(delay<TimeSpan.FromSeconds(5))delay=TimeSpan.FromSeconds(5);
                    // Respect service backoff across subsequent tracks; never shorten Retry-After.
                    nextRequest=DateTime.UtcNow+delay;
                    log("MusicBrainz HTTP "+(int)response.StatusCode+"; servis geçici olarak kullanılamıyor.");
                    if(attempt==0&&delay<=TimeSpan.FromSeconds(10))continue;
                    return null;
                }
                response.EnsureSuccessStatusCode();
                string json=await response.Content.ReadAsStringAsync(token);
                var match=Select(json,tags,seconds);
                if(match==null)log("MusicBrainz: katalogda kesin kayıt eşleşmesi yok.");
                else if(match.Covers.Count==0)log("MusicBrainz: kesin albüm kapağı seçilemedi.");
                return match;
            }
            return null;
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch(Exception ex){log("MusicBrainz erişilemedi: "+ex.Message);return null;}
        finally{Gate.Release();}
    }
}
