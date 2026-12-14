using System;
using System.Collections.Generic;
using System.Globalization;
using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MediaDownloader;

// Search metadata is untrusted: build links only from valid YouTube IDs,
// never execute arbitrary URLs supplied in search results.
internal sealed record SongSearchResult(string Id,string Title,string Channel,string Duration):INotifyPropertyChanged
{
    private bool isChecked;
    public bool IsChecked
    {
        get=>isChecked;
        set{if(value==isChecked)return;isChecked=value;PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(IsChecked)));}
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    public string ThumbnailUrl => "https://i.ytimg.com/vi/"+Id+"/mqdefault.jpg";
    public string Url => "https://www.youtube.com/watch?v="+Id;
    internal static IReadOnlyList<SongSearchResult> Parse(string json)
    {
        using var doc=JsonDocument.Parse(json);
        var list=new List<SongSearchResult>();
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("entries",out var entries) ||
            entries.ValueKind!=JsonValueKind.Array)throw new JsonException("Geçersiz arama sonucu.");
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var entry in entries.EnumerateArray())
        {
            if(entry.ValueKind!=JsonValueKind.Object)continue;
            string? id=QueueProgress.Str(entry,"id"),title=QueueProgress.Str(entry,"title");
            if(id==null||title==null||!Regex.IsMatch(id,@"^[A-Za-z0-9_-]{11}$"))continue;
            string? key=QueueProgress.Str(entry,"ie_key");
            if(key!=null && !key.Equals("Youtube",StringComparison.OrdinalIgnoreCase))continue;
            if(QueueProgress.Str(entry,"live_status") is "is_live" or "is_upcoming")continue;
            if(!seen.Add(id))continue;
            string duration="—";
            if(double.TryParse(QueueProgress.Str(entry,"duration"),NumberStyles.Float,CultureInfo.InvariantCulture,out double seconds)
                && double.IsFinite(seconds)&&seconds>=0&&seconds<=86400*30)
            {
                var t=TimeSpan.FromSeconds(seconds);
                duration=t.TotalHours>=1?$"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}":$"{t.Minutes}:{t.Seconds:00}";
            }
            list.Add(new SongSearchResult(id,title,QueueProgress.Str(entry,"channel")??QueueProgress.Str(entry,"uploader")??"—",duration));
            if(list.Count==15)break;
        }
        return list;
    }
}
