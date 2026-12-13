using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Boxy;

// Structured yt-dlp events are JSON (including escaped titles); spotDL
// provides stage logs rather than byte-level percentage in simple TUI.
internal sealed class QueueProgress
{
    internal const string YtItemTemplate = "{\"title\":%(title)j,\"playlist\":%(playlist_title)j,\"index\":%(playlist_index)j,\"total\":%(playlist_count)j,\"id\":%(id)j}";
    internal const string YtProgressTemplate = "{\"title\":%(info.title)j,\"playlist\":%(info.playlist_title)j,\"index\":%(info.playlist_index)j,\"total\":%(info.playlist_count)j,\"id\":%(info.id)j,\"percent\":%(progress._percent_str)j,\"bytes\":%(progress.downloaded_bytes)j,\"size\":%(progress.total_bytes,progress.total_bytes_estimate)j,\"speed\":%(progress._speed_str)j,\"eta\":%(progress._eta_str)j}";
    private readonly Job job;
    private readonly HashSet<string> done = new();
    private string current = "";
    private bool spotify;
    internal QueueProgress(Job job) { this.job=job; spotify=Engine.IsSpotify(job.Url); }
    internal static string? Str(JsonElement root,string key)
    {
        if (!root.TryGetProperty(key,out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        string? s=v.ValueKind==JsonValueKind.String ? v.GetString() : v.ToString();
        return string.IsNullOrWhiteSpace(s) || s=="NA" ? null : s;
    }
    private static int Number(JsonElement root,string key) => int.TryParse(Str(root,key),NumberStyles.Integer,CultureInfo.InvariantCulture,out int n) ? n : 0;
    private static double Bytes(JsonElement root,string key) => double.TryParse(Str(root,key),NumberStyles.Float,CultureInfo.InvariantCulture,out double n) ? n : 0;
    private static string Size(double n) => n>=1024*1024 ? $"{n/1024/1024:0.0} MB" : $"{n/1024:0.0} KB";
    private void Item(JsonElement data)
    {
        string id=(Str(data,"index")??"")+"|"+(Str(data,"id")??Str(data,"title")??"");
        if (current!=id) { current=id; job.Progress=0; job.Indeterminate=true; job.TransferText="İndirme hazırlanıyor…"; }
        string title=Str(data,"title")??"Bilinmeyen medya";
        string? playlist=Str(data,"playlist");
        job.CollectionTitle=playlist??title;
        int total=Number(data,"total"), index=Number(data,"index");
        if (total>0) job.Total=total;
        else if (playlist==null) job.Total=1;
        job.CurrentTitle=(index>0 && job.Total>1 ? $"{index}/{job.Total} · " : "")+title;
        job.Status="İndiriliyor";
    }
    internal bool Accept(string line)
    {
        if (!line.StartsWith("BOXY_",StringComparison.Ordinal))
        {
            if (spotify) SpotStage(line);
            return false;
        }
        int sep=line.IndexOf(' ');
        if (sep<0) return false;
        try
        {
            using var doc=JsonDocument.Parse(line[(sep+1)..]);
            var data=doc.RootElement;
            switch (line[..sep])
            {
                case "BOXY_ITEM": Item(data); break;
                case "BOXY_PROGRESS":
                    Item(data);
                    string? percent=Str(data,"percent");
                    var match=Regex.Match(percent??"",@"\d+(?:\.\d+)?");
                    if (match.Success && double.TryParse(match.Value,NumberStyles.Float,CultureInfo.InvariantCulture,out double p))
                    { job.Progress=p; job.Indeterminate=false; }
                    double bytes=Bytes(data,"bytes"), size=Bytes(data,"size");
                    var speed=Str(data,"speed"); var eta=Str(data,"eta");
                    job.TransferText=(size>0 ? Size(bytes)+" / "+Size(size) : bytes>0 ? Size(bytes) : "İndiriliyor")+
                        (speed!=null ? " · "+speed : "")+(eta!=null ? " · kalan "+eta : "");
                    if (job.Progress>=100) { job.TransferText="Akış tamamlandı / işleniyor"; }
                    break;
                case "BOXY_DONE":
                    Item(data);
                    if (done.Add(current)) job.Completed++;
                    job.Progress=100; job.Indeterminate=false; job.TransferText="Dosya hazır"; break;
                case "BOXY_SP_LIST":
                    job.CollectionTitle=Str(data,"title")??"Spotify listesi"; job.Total=Number(data,"total"); break;
                case "BOXY_SP_ITEM":
                    job.CurrentTitle=$"{Number(data,"index")}/{job.Total} · {Str(data,"title")}";
                    job.Status="İndiriliyor"; job.Progress=0; job.Estimated=true; job.Indeterminate=false; job.TransferText="Parça hazırlanıyor…"; break;
                case "BOXY_SP_DONE":
                    job.Completed++; job.Estimated=false; job.Progress=100; job.Indeterminate=false; job.TransferText="Dosya hazır"; break;
                case "BOXY_SP_FAIL":
                    job.Failed++; job.Indeterminate=false; job.TransferText="Parça indirilemedi"; break;
                default: return false;
            }
            return true;
        }
        catch (JsonException) { return false; }
    }
    private void SpotStage(string line)
    {
        if (job.Total<=0) return;
        string lower=line.ToLowerInvariant();
        // These are processing milestones, not a measurement of network bytes.
        if (lower.Contains(": searching for song")) Stage(25,"Kaynak aranıyor");
        else if (lower.Contains(": getting audio meta")) Stage(40,"Ses bilgileri alınıyor");
        else if (lower.Contains(": downloading")) Stage(55,"Ses indiriliyor");
        else if (lower.Contains(": converting")) Stage(75,"Format dönüştürülüyor");
        else if (lower.Contains(": embedding metadata")) Stage(95,"Etiketler / kapak ekleniyor");
    }
    private void Stage(double p,string label) { job.Progress=p; job.Indeterminate=false; job.Estimated=true; job.TransferText=label+" · aşama tahmini"; }
}
