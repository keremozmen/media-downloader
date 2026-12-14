using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MediaDownloader;

internal static class Engine
{
    internal static readonly string Root = ResolveRoot();
    private static string ResolveRoot()
    {
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string current=Path.Combine(local,"MediaDownloader");
        string legacy=Path.Combine(local,"BoxyMediaDownloader");
        return !Directory.Exists(current) && Directory.Exists(legacy) ? legacy : current;
    }
    private static readonly string Tools = Path.Combine(Root, "tools");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(20) };
    static Engine() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("MediaDownloader/1.8.4");
    internal static bool IsSpotify(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) &&
        (u.Host.Equals("open.spotify.com", StringComparison.OrdinalIgnoreCase) || u.Host.Equals("spotify.link", StringComparison.OrdinalIgnoreCase));
    internal static bool IsVideo(string format) => format is "MP4" or "MKV" or "WEBM" or "MOV" or "AVI" or "MPG";
    internal static void Validate(Job job)
    {
        if (!Uri.TryCreate(job.Url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || string.IsNullOrEmpty(u.Host) || u.UserInfo.Length != 0)
            throw new ArgumentException("Geçerli HTTP(S) bağlantısı gir: " + job.Url);
        if (IsSpotify(job.Url) && IsVideo(job.Format)) throw new ArgumentException("Spotify bağlantısı yalnızca ses formatlarını destekler.");
        if (string.IsNullOrWhiteSpace(job.Folder)) throw new ArgumentException("Kayıt klasörünü seç.");
        job.Video?.Validate(job.Format,job.Quality);
        if(job.CookieFile!=null)ValidateCookieFile(job.CookieFile);
        if(job.ManualSource!=null && (!IsSpotifyTrack(job.Url)||!IsYoutubeVideo(job.ManualSource)))
            throw new ArgumentException("Manuel eşleştirme için tek Spotify parçası ve geçerli YouTube video bağlantısı gerekir.");
    }
    internal static (string Exe, List<string> Args) Command(Job job)
    {
        Validate(job);
        string f = job.Format.ToLowerInvariant(), q = job.Quality;
        if (IsSpotify(job.Url))
        {
            string bitrate = q == "En iyi" || f is "wav" or "flac" ? "auto" : q.Replace(" kbps", "k");
            return (Path.Combine(Tools,"spotdl.exe"), new() {"download",job.Url,"--format",f,"--ffmpeg",Path.Combine(Tools,"ffmpeg.exe"),"--output","{artists} - {title}.{output-ext}","--overwrite","skip","--simple-tui","--print-errors","--bitrate",bitrate});
        }
        var a = new List<string> {"--ignore-config","--newline","--no-colors","--windows-filenames","--no-overwrites","--ffmpeg-location",Tools,
            "--js-runtimes","deno:"+Path.Combine(Tools,"deno.exe"),"--paths",job.Folder,"-o",IsVideo(job.Format)?"%(title).180B [%(id)s].%(ext)s":"%(title).180B.%(ext)s",
            "--no-simulate","--no-quiet","--progress","--output-na-placeholder","null",
            "--print","before_dl:BOXY_ITEM "+QueueProgress.YtItemTemplate,
            "--print","after_move:BOXY_FILE %(filepath)j",
            "--progress-template","download:BOXY_PROGRESS "+QueueProgress.YtProgressTemplate,
            job.Playlist ? "--yes-playlist" : "--no-playlist"};
        if (IsVideo(job.Format))
        {
            string cap = q == "En iyi" ? "" : "[height<=" + q.TrimEnd('p') + "]";
            a.AddRange(new[] {"-f","bv*"+cap+"+ba/b"+cap,"--merge-output-format",f,"--recode-video",f});
        }
        else
        {
            a.AddRange(new[] {"-f","bestaudio/best","-x","--audio-format",f,
                "--print","before_dl:BOXY_AUDIO_META "+AudioMetadata.PrintTemplate});
            if (f is not ("wav" or "flac")) a.AddRange(new[] {"--audio-quality", q == "En iyi" ? "0" : q.Replace(" kbps","K")});
        }
        if(job.CookieFile!=null && IsYoutubeVideo(job.Url)){a.Add("--cookies");a.Add(job.CookieFile);}
        a.Add("--"); a.Add(job.Url);
        return (Path.Combine(Tools,"yt-dlp.exe"),a);
    }
    internal static async Task RunAsync(Job job, Action<string> log, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (IsSpotify(job.Url)) { await RunSpotifyAsync(job,log,token); return; }
        await RunWebAsync(job,log,token);
    }
    private static async Task RunProcessAsync(string exe, IEnumerable<string> args, string folder, Action<string> log, CancellationToken token, TimeSpan? timeout=null,bool idleTimeout=false)
    {
        token.ThrowIfCancellationRequested();
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        if(timeout.HasValue) deadline.CancelAfter(timeout.Value);
        Directory.CreateDirectory(folder);
        var info = new ProcessStartInfo(exe) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true, WorkingDirectory=folder, StandardOutputEncoding=System.Text.Encoding.UTF8, StandardErrorEncoding=System.Text.Encoding.UTF8 };
        info.Environment["PATH"] = Tools + ";" + info.Environment["PATH"];
        info.Environment["PYTHONUTF8"] = "1";
        info.Environment["PYTHONIOENCODING"] = "utf-8:backslashreplace";
        info.Environment["TERM"] = "dumb";
        info.Environment["TTY_COMPATIBLE"] = "0";
        info.Environment["TTY_INTERACTIVE"] = "0";
        info.Environment.Remove("FORCE_COLOR");
        info.Environment["COLUMNS"] = "500";
        info.Environment["NO_COLOR"] = "1";
        foreach (string arg in args) info.ArgumentList.Add(arg);
        using var process = new Process { StartInfo=info };
        void Receive(string? line)
        {
            if(line==null)return;
            if(idleTimeout && timeout.HasValue && !string.IsNullOrWhiteSpace(line))
                deadline.CancelAfter(timeout.Value);
            log(line);
        }
        process.OutputDataReceived += (_,e) => Receive(e.Data);
        process.ErrorDataReceived += (_,e) => Receive(e.Data);
        if (!process.Start()) throw new IOException("Motor başlatılamadı.");
        process.BeginOutputReadLine(); process.BeginErrorReadLine();
        using var registration = deadline.Token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch { } });
        await process.WaitForExitAsync();
        await Task.Run(process.WaitForExit);
        token.ThrowIfCancellationRequested();
        if(deadline.IsCancellationRequested)throw new TimeoutException($"{Path.GetFileName(exe)} {(idleTimeout?"çıktı vermeden bekleme":"işlem")} süre sınırını aştı ({timeout!.Value.TotalSeconds:0} sn).");
        if (process.ExitCode != 0) throw new IOException($"Motor hata kodu: {process.ExitCode}");
    }
    private record MediaItem(string Title,string Url,JsonElement? SpotifyData = null);
    private static void Emit(Action<string> log,string kind,object data) => log("BOXY_BATCH_"+kind+" "+JsonSerializer.Serialize(data));
    private static async Task BatchAsync(string title,IReadOnlyList<MediaItem> items,Action<string> log,CancellationToken token,Func<MediaItem,Task> download)
    {
        if(items.Count==0) throw new IOException("Listede erişilebilir öğe bulunamadı.");
        Emit(log,"LIST",new {title,total=items.Count});
        for(int i=0;i<items.Count;i++)
        {
            var item=items[i];
            try
            {
                token.ThrowIfCancellationRequested();
                Emit(log,"ITEM",new {title=item.Title,index=i+1});
                await download(item);
                Emit(log,"DONE",new {});
            }
            catch(OperationCanceledException)
            {
                for(int k=i;k<items.Count;k++)
                    Emit(log,"FAIL",new {title=items[k].Title,url=items[k].Url,reason=k==i?"Kullanıcı durdurdu; dosya doğrulanamadı.":"Durduruldu; henüz denenmedi."});
                throw;
            }
            catch(Exception ex)
            {
                Emit(log,"FAIL",new {title=item.Title,url=item.Url,reason=ex.Message});
                log("İNDİRİLEMEDİ: "+item.Title+" | "+ex.Message);
            }
        }
    }
    private static string? ErrorReason(string line)
    {
        string clean=System.Text.RegularExpressions.Regex.Replace(line,@"\x1B\[[0-?]*[ -/]*[@-~]","").Trim();
        if(clean.Contains("HTTP Error 403",StringComparison.OrdinalIgnoreCase)) return "HTTP 403: Kaynak erişimi reddedildi.";
        if(clean.Contains("No results found",StringComparison.OrdinalIgnoreCase)) return "Uygun ses kaynağı bulunamadı: "+clean;
        if(clean.Contains("AudioProviderError",StringComparison.OrdinalIgnoreCase) || clean.Contains("LookupError",StringComparison.OrdinalIgnoreCase) || clean.StartsWith("ERROR:",StringComparison.OrdinalIgnoreCase))
            return clean.Length>700 ? clean[..700] : clean;
        return null;
    }
    internal static async Task<IReadOnlyList<SongSearchResult>> SearchSongsAsync(string query,Action<string> status,CancellationToken token)
    {
        query=query.Trim();
        if(query.Length is <2 or >200 || query.Any(char.IsControl))
            throw new ArgumentException("2–200 karakter arasında bir sanatçı veya şarkı adı gir.");
        status("Arama motoru kontrol ediliyor…");
        await InstallAsync(false,status,token,searchOnly:true);
        status("YouTube sonuçları alınıyor…");
        string? json=null,error=null;
        object gate=new();
        try
        {
            await RunProcessAsync(Path.Combine(Tools,"yt-dlp.exe"),new[]{"--ignore-config","--no-colors","--flat-playlist",
                "--skip-download","--dump-single-json","--socket-timeout","15","--retries","1",
                "--js-runtimes","deno:"+Path.Combine(Tools,"deno.exe"),"--","ytsearch15:"+query},Tools,line=>{
                    lock(gate)
                    {
                        if(line.TrimStart().StartsWith("{",StringComparison.Ordinal))json=line;
                        else if(ErrorReason(line) is string reason)error=reason;
                    }
                },token,TimeSpan.FromSeconds(55));
        }
        catch(OperationCanceledException){throw;}
        catch(Exception ex){throw new IOException(error??"Arama tamamlanamadı: "+ex.Message);}
        if(json==null)throw new IOException(error??"Arama sonucu alınamadı.");
        return SongSearchResult.Parse(json);
    }
    private static async Task RunWebAsync(Job job,Action<string> log,CancellationToken token)
    {
        string exe=Path.Combine(Tools,"yt-dlp.exe");
        string? json=null, metaError=null;
        try
        {
            await RunProcessAsync(exe,new[]{"--ignore-config","--no-colors","--flat-playlist","--skip-download","--dump-single-json","--ignore-errors","--js-runtimes","deno:"+Path.Combine(Tools,"deno.exe"),job.Playlist?"--yes-playlist":"--no-playlist","--",job.Url},job.Folder,line=>{
                if(line.TrimStart().StartsWith("{")) json=line;
                else { metaError=ErrorReason(line)??metaError; log(line); }
            },token);
        }
        catch(OperationCanceledException){throw;}
        catch(Exception ex){ if(json==null) throw new IOException(metaError??ex.Message); }
        if(json==null) throw new IOException(metaError??"Medya bilgileri alınamadı; öğeler tanımlanamıyor.");
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        string title=QueueProgress.Str(root,"title")??job.Url;
        var items=new List<MediaItem>();
        if(root.TryGetProperty("entries",out var entries) && entries.ValueKind==JsonValueKind.Array)
        {
            int n=0;
            foreach(var entry in entries.EnumerateArray())
            {
                n++;
                if(entry.ValueKind!=JsonValueKind.Object) { items.Add(new MediaItem($"Bilinmeyen öğe #{n}","")); continue; }
                string name=QueueProgress.Str(entry,"title")??$"Bilinmeyen öğe #{n}";
                string url=QueueProgress.Str(entry,"webpage_url")??QueueProgress.Str(entry,"url")??"";
                string? id=QueueProgress.Str(entry,"id");
                string? key=QueueProgress.Str(entry,"ie_key");
                if(!Uri.TryCreate(url,UriKind.Absolute,out _) && key?.StartsWith("Youtube",StringComparison.OrdinalIgnoreCase)==true && !string.IsNullOrEmpty(id))
                    url="https://www.youtube.com/watch?v="+Uri.EscapeDataString(id);
                items.Add(new MediaItem(name,url));
            }
            // If the extractor reports additional inaccessible entries, retain explicit placeholders.
            if(int.TryParse(QueueProgress.Str(root,"playlist_count"),out int count) && count>items.Count && count<=100000)
                for(int n2=items.Count+1;n2<=count;n2++) items.Add(new MediaItem($"Kaynak tarafından adı bildirilmeyen öğe #{n2}",""));
        }
        else items.Add(new MediaItem(title,job.Url));
        await BatchAsync(title,items,log,token,async item=>{
            if(!Uri.TryCreate(item.Url,UriKind.Absolute,out var uri) || uri.Scheme is not ("http" or "https"))
                throw new IOException("Kaynak bu öğenin geçerli bağlantısını bildirmedi.");
            if (job.Video!=null) { await RunEncodedVideoAsync(job,item.Url,log,token); return; }
            if(!IsVideo(job.Format))
            {
                await DownloadNamedAudioAsync(job,item.Url,log,token);
                return;
            }
            var single=new Job(item.Url,job.Format,job.Quality,job.Folder,false){CookieFile=job.CookieFile};
            await DownloadWebFileAsync(single,log,token,false);
        });
    }
    private static async Task DownloadNamedAudioAsync(Job job,string url,Action<string> log,CancellationToken token)
    {
        string stage=Path.Combine(job.Folder,".media-audio-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            var single=new Job(url,job.Format,job.Quality,stage,false){CookieFile=job.CookieFile};
            JsonElement metadata=default;
            string source=await DownloadWebFileAsync(single,log,token,false,value=>metadata=value);
            if(!string.Equals(Path.GetDirectoryName(source),Path.GetFullPath(stage),StringComparison.OrdinalIgnoreCase))
                throw new IOException("Motor beklenmeyen bir dosya konumu bildirdi.");
            if(!await ProbeAudioAsync(source,log,token))throw new IOException("Ses dosyası doğrulanamadı.");
            var hint=job.SearchMetadata?.Url==url?job.SearchMetadata:null;
            var tags=AudioMetadata.FromWeb(metadata,hint?.Title??Path.GetFileNameWithoutExtension(source),hint?.Channel);
            string extension=Path.GetExtension(source);
            bool supportsCover=job.Format is "MP3" or "M4A" or "FLAC";
            string? cover=null;
            bool useSpotdl=job.Metadata is MetadataSource.SpotdlOnly or MetadataSource.SpotdlThenMusicBrainz;
            ArtworkIdentity? identity=null;
            if(supportsCover||useSpotdl)identity=await ReadArtworkIdentityAsync(source,tags,token);
            if(useSpotdl)
            {
                var found=await LookupSpotdlCatalogAsync(job,tags,identity?.Seconds??0,stage,log,token);
                if(found is CatalogChoice choice)
                {
                    var track=choice.Track;
                    if(!choice.CoverOnly)
                    {
                        tags=SpotdlCatalog.Apply(tags,track);
                        log("spotDL: Spotify parçası eşleşti.");
                    }
                    else
                    {
                        tags=SpotdlCatalog.ApplyRemasterAlbum(tags,track);
                        log("spotDL: uyumlu remaster adayı; kapak ve albüm bilgileri kullanılacak, kayıt sürümüne özgü etiketler korunacak.");
                    }
                    if(supportsCover)
                    {
                        cover=await TryCoverAsync(track,stage,log,token);
                        if(cover!=null)log("spotDL: albüm kapağı alındı.");
                        else log("spotDL: eşleşen parçanın kapak görseli alınamadı.");
                    }
                }
            }
            if(supportsCover&&cover==null&&identity!=null)
            {
                string? cached=LocalArtwork.Find(identity);
                if(cached!=null)
                {
                    cover=Path.Combine(stage,"local-cover-"+Guid.NewGuid().ToString("N")+".jpg");
                    File.Copy(cached,cover);
                    log("Yerel albüm kapağı eşleşti.");
                }
            }
            if((job.Metadata is MetadataSource.MusicBrainzOnly or MetadataSource.MusicBrainzThenYoutube or MetadataSource.SpotdlThenMusicBrainz)&&cover==null)
            {
                double? seconds=metadata.ValueKind==JsonValueKind.Object&&
                    double.TryParse(QueueProgress.Str(metadata,"duration"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double duration)&&
                    double.IsFinite(duration)&&duration>0?duration:null;
                log("MusicBrainz: "+tags.Artist+" - "+tags.Title);
                var match=await MusicBrainzMetadata.LookupAsync(tags,seconds,log,token);
                if(match!=null)
                {
                    tags=match.Tags;
                    log("MusicBrainz: kayıt eşleşti.");
                    if(supportsCover)cover=await TryWebCoverAsync(match.Covers,stage,log,token);
                }
                else log("Katalog etiketi alınamadı; kaynak etiketleri korunuyor.");
            }
            if(supportsCover&&cover==null&&(job.Metadata is MetadataSource.MusicBrainzThenYoutube or MetadataSource.YoutubeOnly))
                cover=await TryWebCoverAsync(AudioMetadata.CoverCandidates(url,metadata),stage,log,token);
            if(supportsCover&&cover==null)log("Albüm kapağı bulunamadı; ses dosyası kapaksız kaydedilecek.");
            string tagged=Path.Combine(stage,"tagged-"+Guid.NewGuid().ToString("N")+extension);
            try
            {
                await RunProcessAsync(Path.Combine(Tools,"ffmpeg.exe"),tags.TagArgs(source,tagged,cover),stage,
                    line=>log("[Etiket] "+line),token,TimeSpan.FromMinutes(1));
                if(cover!=null)
                {
                    if(!await ProbeCoverAsync(tagged,log,token))
                        throw new IOException("Dosyada gömülü kapak doğrulanamadı.");
                    log("Kapak doğrulandı.");
                }
            }
            catch(OperationCanceledException){throw;}
            catch(Exception) when(cover!=null)
            {
                log("Bu parçanın kapağı gömülemedi; başka bir kapak kullanılmadan etiketleniyor.");
                File.Delete(tagged);
                await RunProcessAsync(Path.Combine(Tools,"ffmpeg.exe"),tags.TagArgs(source,tagged,null),stage,
                    line=>log("[Etiket] "+line),token,TimeSpan.FromMinutes(1));
            }
            if(!await ProbeAudioAsync(tagged,log,token))throw new IOException("Etiketlenen ses dosyası doğrulanamadı.");
            string dest=WebAudioNames.MoveUnique(tagged,job.Folder,tags.FileName(job.Naming,extension));
            File.Delete(source);
            if(cover!=null)File.Delete(cover);
            log("Dosya kaydedildi: "+Path.GetFileName(dest));
        }
        finally
        {
            try
            {
                if(!Directory.EnumerateFileSystemEntries(stage).Any())Directory.Delete(stage);
                else log("Tamamlanmamış çalışma dosyaları korundu: "+stage);
            }
            catch{}
        }
    }
    private static string? SearchCatalogQuery(Job job)
    {
        var hint=job.SearchMetadata;
        return hint!=null&&hint.Url==job.Url&&!job.Playlist&&!IsVideo(job.Format)&&
            (job.Metadata is MetadataSource.SpotdlOnly or MetadataSource.SpotdlThenMusicBrainz)?
            SpotdlCatalog.Query(AudioMetadata.FromWeb(default,hint.Title,hint.Channel)):null;
    }
    internal static bool CanPrefetchSearchCatalog(Job job)=>SearchCatalogQuery(job)!=null;
    internal static Task<string?> BeginSearchCatalogBatch(Job[] jobs,Action<string> log,CancellationToken token)
    {
        var requests=jobs.Take(5).Select(j=>(Job:j,Query:SearchCatalogQuery(j))).Where(p=>p.Query!=null).ToArray();
        string[] queries=requests.Select(p=>p.Query!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(queries.Length==0)return Task.FromResult<string?>(null);
        // Run one metadata-only spotDL process while the first authorized audio transfer runs.
        // The results are session-scoped and revalidated against each actual audio file.
        var task=FetchBatchCatalogAsync(queries,log,token);
        foreach(var pair in requests)pair.Job.PrefetchedCatalog=new CatalogPrefetch(pair.Query!,task,queries.Length);
        return task;
    }
    private static async Task<string?> FetchBatchCatalogAsync(string[] queries,Action<string> log,CancellationToken token)
    {
        string stage=Path.Combine(Root,"catalog-batch-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(stage);
            log("spotDL: "+queries.Length+" metadata sorgusu birlikte hazırlanıyor.");
            return await FetchSpotdlCatalogAsync(queries,stage,log,token);
        }
        finally{try{if(Directory.Exists(stage))Directory.Delete(stage,true);}catch{}}
    }
    private static async Task<string?> FetchSpotdlCatalogAsync(string[] queries,string stage,Action<string> log,CancellationToken token)
    {
        string save=Path.Combine(stage,"catalog-"+Guid.NewGuid().ToString("N")+".spotdl");
        try
        {
            await RunProcessAsync(Path.Combine(Tools,"spotdl.exe"),SpotdlCatalog.SaveArgs(queries,save,Path.Combine(Tools,"ffmpeg.exe")),
                stage,_=>{},token,TimeSpan.FromSeconds(queries.Length==1?45:Math.Min(180,45+25*(queries.Length-1))));
            if(!File.Exists(save)||new FileInfo(save).Length>4_000_000){log("spotDL: katalog sonucu alınamadı.");return null;}
            return await File.ReadAllTextAsync(save,token);
        }
        catch(OperationCanceledException){throw;}
        catch(Exception ex){log("spotDL metadata alınamadı: "+ex.Message);return null;}
        finally{try{File.Delete(save);}catch{}}
    }
    private static async Task<CatalogChoice?> LookupSpotdlCatalogAsync(Job job,AudioMetadata tags,double seconds,string stage,Action<string> log,CancellationToken token)
    {
        string? query=SpotdlCatalog.Query(tags);
        if(!double.IsFinite(seconds)||seconds<=0){log("spotDL: ses dosyasının süresi doğrulanamadı.");return null;}
        if(query==null){log("spotDL: sanatçı veya başlık güvenli bir katalog sorgusuna dönüştürülemedi.");return null;}
        try
        {
            var prefetched=job.PrefetchedCatalog;
            if(prefetched!=null)
            {
                string? batch=await prefetched.Result;
                if(batch!=null)
                {
                    var match=SpotdlCatalog.Choose(batch,tags,seconds,log);
                    if(match!=null){log("spotDL: önceden hazırlanan metadata kullanıldı.");return match;}
                }
                // Avoid immediately repeating an unavailable service or an identical single query.
                if(string.Equals(prefetched.Query,query,StringComparison.OrdinalIgnoreCase)&&
                    (batch==null||prefetched.QueryCount==1))
                {log("spotDL: kesin eşleşme bulunamadı.");return null;}
            }
            log("spotDL metadata: "+query);
            string? json=await FetchSpotdlCatalogAsync(new[]{query},stage,log,token);
            var exact=json==null?null:SpotdlCatalog.Choose(json,tags,seconds,log);
            if(exact==null)log("spotDL: sanatçı, şarkı, albüm ve süre ile kesin eşleşme bulunamadı.");
            return exact;
        }
        catch(OperationCanceledException){throw;}
        catch(Exception ex){log("spotDL metadata alınamadı: "+ex.Message);return null;}
    }
    private static async Task<ArtworkIdentity> ReadArtworkIdentityAsync(string path,AudioMetadata? known,CancellationToken token)
    {
        string json="";
        await RunProcessAsync(Path.Combine(Tools,"ffprobe.exe"),new[]{"-v","error","-show_entries","format=duration:format_tags=artist,title,album","-of","json",path},
            Path.GetDirectoryName(path)!,line=>json+=line,token,TimeSpan.FromSeconds(20));
        using var doc=JsonDocument.Parse(json);
        var format=doc.RootElement.GetProperty("format");
        double.TryParse(QueueProgress.Str(format,"duration"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double seconds);
        string? ReadTag(string name)
        {
            if(!format.TryGetProperty("tags",out var tags)||tags.ValueKind!=JsonValueKind.Object)return null;
            foreach(var pair in tags.EnumerateObject())
                if(pair.Name.Equals(name,StringComparison.OrdinalIgnoreCase)&&pair.Value.ValueKind==JsonValueKind.String)
                    return pair.Value.GetString();
            return null;
        }
        return new ArtworkIdentity(known?.Artist??ReadTag("artist")??"",known?.Title??ReadTag("title")??"",
            known?.Album??ReadTag("album"),seconds);
    }
    internal static async Task RepairCoverAsync(string audio,string image,Action<string> log,CancellationToken token)
    {
        audio=Path.GetFullPath(audio);image=Path.GetFullPath(image);
        string ext=Path.GetExtension(audio).ToLowerInvariant();
        if(ext is not (".mp3" or ".m4a" or ".flac")||!File.Exists(audio))throw new IOException("MP3, M4A veya FLAC dosyası seç.");
        if(!File.Exists(image)||new FileInfo(image).Length>25_000_000)throw new IOException("En fazla 25 MB boyutunda bir görsel seç.");
        await InstallAsync(false,log,token);
        string folder=Path.GetDirectoryName(audio)!;
        string stage=Path.Combine(folder,".cover-repair-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            var identity=await ReadArtworkIdentityAsync(audio,null,token);
            string cover=Path.Combine(stage,"cover.jpg"), output=Path.Combine(stage,"tagged"+ext);
            // Convert the chosen artwork to a single bounded JPEG and preserve the audio stream.
            await RunProcessAsync(Path.Combine(Tools,"ffmpeg.exe"),new[]{"-hide_banner","-nostdin","-v","error","-n","-i",image,
                "-map","0:v:0","-frames:v","1","-vf","scale=1200:1200:force_original_aspect_ratio=decrease",
                "-c:v","mjpeg","-update","1",cover},stage,log,token,TimeSpan.FromSeconds(30));
            var args=new List<string>{"-hide_banner","-nostdin","-v","error","-n","-i",audio,"-i",cover,
                "-map","0:a:0","-map","1:v:0","-c:a","copy","-c:v","mjpeg","-disposition:v:0","attached_pic",
                "-map_metadata","0","-map_chapters","0","-metadata:s:v:0","title=Album cover","-metadata:s:v:0","comment=Cover (Front)"};
            if(ext==".mp3")args.AddRange(new[]{"-id3v2_version","3"});
            args.Add(output);
            await RunProcessAsync(Path.Combine(Tools,"ffmpeg.exe"),args,stage,log,token,TimeSpan.FromMinutes(2));
            if(!await ProbeAudioAsync(output,log,token)||!await ProbeCoverAsync(output,log,token))
                throw new IOException("Ses veya kapak doğrulanamadı; orijinal dosyaya dokunulmadı.");
            token.ThrowIfCancellationRequested();
            string backup=audio+".cover-backup-"+Guid.NewGuid().ToString("N")+".bak";
            File.Replace(output,audio,backup);
            log("Kapak doğrulandı ve mevcut dosyaya eklendi. Orijinal yedek: "+Path.GetFileName(backup));
            if(identity.Valid)
            {
                try{LocalArtwork.Remember(identity,cover);log("Kapak, eşleşen gelecekteki dosyalar için yerelde saklandı.");}
                catch(Exception ex){log("Kapak kaydedildi ancak yerel arşive eklenemedi: "+ex.Message);}
            }
        }
        finally{try{Directory.Delete(stage,true);}catch{}}
    }
    private static async Task<bool> ProbeCoverAsync(string path,Action<string> log,CancellationToken token)
    {
        string json="";
        await RunProcessAsync(Path.Combine(Tools,"ffprobe.exe"),new[]{"-v","error","-show_entries","stream=codec_type:stream_disposition=attached_pic","-of","json",path},
            Path.GetDirectoryName(path)!,line=>json+=line,token,TimeSpan.FromSeconds(20));
        return AudioMetadata.HasAttachedPicture(json);
    }
    private static async Task<string?> TryWebCoverAsync(IReadOnlyList<string> candidates,string stage,Action<string> log,CancellationToken token)
    {
        foreach(string url in candidates)
        {
            string? result=await TryWebCoverCandidateAsync(url,stage,token);
            if(result!=null){log("Eşleşen kapak görseli alındı.");return result;}
        }
        if(candidates.Count>0)log("Bu parçanın kapağı alınamadı; kapaksız kaydedilecek.");
        return null;
    }
    private static async Task<string?> TryWebCoverCandidateAsync(string url,string stage,CancellationToken token)
    {
        try
        {
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(15));
            using var response=await Http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,limit.Token);
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength is > 4_000_000)return null;
            using var stream=await response.Content.ReadAsStreamAsync(limit.Token);
            using var image=new MemoryStream();
            byte[] buffer=new byte[32768];int n;
            while((n=await stream.ReadAsync(buffer.AsMemory(),limit.Token))>0)
            {
                if(image.Length+n>4_000_000)return null;
                image.Write(buffer,0,n);
            }
            byte[] bytes=image.ToArray();
            if(bytes.Length<12)return null;
            bool jpeg=bytes[0]==0xff&&bytes[1]==0xd8&&bytes[2]==0xff;
            bool png=bytes[0]==0x89&&bytes[1]==0x50&&bytes[2]==0x4e&&bytes[3]==0x47;
            bool webp=System.Text.Encoding.ASCII.GetString(bytes,0,4)=="RIFF"&&System.Text.Encoding.ASCII.GetString(bytes,8,4)=="WEBP";
            if(!jpeg&&!png&&!webp)return null;
            string path=Path.Combine(stage,"cover-"+Guid.NewGuid().ToString("N")+(jpeg?".jpg":png?".png":".webp"));
            await File.WriteAllBytesAsync(path,bytes,limit.Token);return path;
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch(Exception){return null;}
    }
    private static async Task<string> DownloadWebFileAsync(Job single,Action<string> log,CancellationToken token,bool intermediate,Action<JsonElement>? onMetadata=null)
    {
            string exe=Path.Combine(Tools,"yt-dlp.exe");
            var (_,args)=Command(single);
            if(intermediate)
            {
                // Avoid a lossy intermediate encode; only merge source streams.
                int recode=args.IndexOf("--recode-video");
                if(recode>=0)args.RemoveRange(recode,2);
                int selector=args.IndexOf("-f");
                if(selector>=0 && single.Quality!="En iyi")args[selector+1]+="/bv*+ba/b";
            }
            string? path=null, reason=null;
            try
            {
                await RunProcessAsync(exe,args,single.Folder,line=>{
                    if(line.StartsWith("BOXY_AUDIO_META ",StringComparison.Ordinal))
                    {
                        if(onMetadata!=null)
                            try{using var meta=JsonDocument.Parse(line["BOXY_AUDIO_META ".Length..]);onMetadata(meta.RootElement.Clone());}
                            catch(JsonException){}
                        return;
                    }
                    if(line.StartsWith("BOXY_FILE ",StringComparison.Ordinal))
                    { try { path=JsonSerializer.Deserialize<string>(line[10..]); } catch(JsonException){} return; }
                    reason=ErrorReason(line)??reason;
                    log(line);
                },token);
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex){throw new IOException(reason??ex.Message);}
            if(path==null || !File.Exists(Path.GetFullPath(path,single.Folder)) || new FileInfo(Path.GetFullPath(path,single.Folder)).Length==0)
                throw new IOException(reason??"İndirme motoru tamamlanmış dosyayı doğrulamadı.");
            return Path.GetFullPath(path,single.Folder);
    }
    private static async Task RunEncodedVideoAsync(Job job,string url,Action<string> log,CancellationToken token)
    {
        var settings=job.Video!;
        string stage=Path.Combine(job.Folder,".boxy-video-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            string input=await DownloadWebFileAsync(new Job(url,"MKV",job.Quality,stage,false){CookieFile=job.CookieFile},log,token,true);
            string ext="."+job.Format.ToLowerInvariant();
            string output=Path.Combine(stage,"encoded"+ext);
            string ffprobe=Path.Combine(Tools,"ffprobe.exe");
            double duration=0;
            await RunProcessAsync(ffprobe,new[]{"-v","error","-show_entries","format=duration","-of","default=noprint_wrappers=1:nokey=1",input},stage,line=>{
                if(double.TryParse(line,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double d)&&d>0)duration=d;
            },token);
            log("BOXY_ENCODE "+JsonSerializer.Serialize(new {percent=(double?)null}));
            log("FFmpeg: "+settings.Codec+" / "+settings.Fps+" FPS / "+settings.AudioCodec);
            var args=settings.BuildArgs(input,output,job.Format,job.Quality);
            var recent=new Queue<string>();
            try
            {
                await RunProcessAsync(Path.Combine(Tools,"ffmpeg.exe"),args,stage,line=>{
                    if(line.StartsWith("out_time_us=",StringComparison.Ordinal) && duration>0 &&
                        long.TryParse(line[12..],out long us))
                        log("BOXY_ENCODE "+JsonSerializer.Serialize(new {percent=Math.Clamp(us/1000000d/duration*100,0,99)}));
                    else if(!line.Contains('=') || line.Contains("error",StringComparison.OrdinalIgnoreCase))
                    { lock(recent){ recent.Enqueue(line); if(recent.Count>8)recent.Dequeue(); } log(line); }
                },token);
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex){throw new IOException("Video kodlama başarısız: "+ex.Message+" "+string.Join(" | ",recent));}
            if(!File.Exists(output)||new FileInfo(output).Length==0)throw new IOException("FFmpeg çıktı dosyası oluşturmadı.");
            string? probeJson=null;
            await RunProcessAsync(ffprobe,new[]{"-v","error","-show_streams","-of","json",output},stage,
                line=>{probeJson+=line+"\n";},token);
            using(var probe=JsonDocument.Parse(probeJson??"{}"))settings.Verify(probe.RootElement,job.Quality);
            token.ThrowIfCancellationRequested();
            string stem=Path.GetFileNameWithoutExtension(input);
            string dest=Path.Combine(job.Folder,stem+ext);
            if(File.Exists(dest))
            {
                int i=2;
                do {dest=Path.Combine(job.Folder,$"{stem} ({i++}){ext}");}while(File.Exists(dest));
            }
            File.Move(output,dest);
            log("Video doğrulandı: "+dest);
        }
        finally{try{Directory.Delete(stage,true);}catch{}}
    }
    internal const string SafeSpotLogFormat="%(message)a";
    internal const int SpotifyWorkers=6;
    internal static List<string> FastSpotifyArgs(Job job,string save,string errors,string archive)
    {
        var (_,args)=Command(job);
        if(job.ManualSource!=null)args[1]=job.ManualSource+"|"+job.Url;
        args[args.IndexOf("--output")+1]="[{track-id}] {artists} - {title}.{output-ext}";
        args.AddRange(new[]{"--threads",SpotifyWorkers.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--audio","youtube-music","youtube","--log-level","INFO","--log-format",SafeSpotLogFormat,"--save-file",save,
            "--save-errors",errors,"--archive",archive,"--lyrics"});
        if(job.CookieFile!=null){args.Add("--cookie-file");args.Add(job.CookieFile);}
        return args;
    }
    internal static string DecodeSpotLog(string line)
    {
        string s=line.Trim();
        if(s.Length>=2 && (s[0]=='\'' || s[0]=='"') && s[^1]==s[0]) s=s[1..^1];
        return System.Text.RegularExpressions.Regex.Replace(s,@"\\(?:U([0-9a-fA-F]{8})|u([0-9a-fA-F]{4})|x([0-9a-fA-F]{2})|([\\'""]))",m=>{
            for(int i=1;i<=3;i++)
                if(m.Groups[i].Success && int.TryParse(m.Groups[i].Value,System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture,out int code))
                {
                    if(code>=0 && code<=0x10ffff && !(code>=0xd800 && code<=0xdfff))return char.ConvertFromUtf32(code);
                    return m.Value;
                }
            return m.Groups[4].Success?m.Groups[4].Value:m.Value;
        });
    }
    internal static string? SpotifyId(string? value)
    {
        if(string.IsNullOrWhiteSpace(value))return null;
        if(Uri.TryCreate(value,UriKind.Absolute,out var u) && u.Host.Equals("open.spotify.com",StringComparison.OrdinalIgnoreCase))
            value=u.AbsolutePath.TrimEnd('/').Split('/').Last();
        return System.Text.RegularExpressions.Regex.IsMatch(value,@"^[A-Za-z0-9]{22}$")?value:null;
    }
    internal static bool IsSpotifyTrack(string url) =>
        Uri.TryCreate(url,UriKind.Absolute,out var u) && u.Scheme=="https" &&
        u.Host.Equals("open.spotify.com",StringComparison.OrdinalIgnoreCase) &&
        u.AbsolutePath.StartsWith("/track/",StringComparison.Ordinal) && SpotifyId(url)!=null;
    internal static bool IsAuthenticationError(string? reason)
    {
        if(string.IsNullOrEmpty(reason))return false;
        string normalized=reason.Replace('’','\'');
        return normalized.Contains("sign in to confirm",StringComparison.OrdinalIgnoreCase) &&
            normalized.Contains("bot",StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("YouTube oturum doğrulaması",StringComparison.OrdinalIgnoreCase);
    }
    internal static void ValidateCookieFile(string path)
    {
        if(!File.Exists(path))throw new ArgumentException("Oturum dosyası bulunamadı.");
        try
        {
            using var reader=new StreamReader(path);
            string? header=reader.ReadLine();
            if(header is not ("# Netscape HTTP Cookie File" or "# HTTP Cookie File"))
                throw new ArgumentException("Netscape biçiminde geçerli bir oturum dosyası seç.");
        }
        catch(IOException){throw new ArgumentException("Oturum dosyası okunamadı.");}
        catch(UnauthorizedAccessException){throw new ArgumentException("Oturum dosyası okunamadı.");}
    }
    internal static bool IsYoutubeVideo(string url)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var u)||u.Scheme!="https"||u.UserInfo.Length!=0||url.Contains('|'))return false;
        if(u.Host.Equals("youtu.be",StringComparison.OrdinalIgnoreCase))
            return System.Text.RegularExpressions.Regex.IsMatch(u.AbsolutePath,@"^/[A-Za-z0-9_-]{11}/?$");
        if(u.Host is not ("youtube.com" or "www.youtube.com" or "music.youtube.com" or "m.youtube.com"))return false;
        return u.AbsolutePath=="/watch" && System.Text.RegularExpressions.Regex.IsMatch(u.Query,@"(?:\?|&)v=[A-Za-z0-9_-]{11}(?:&|$)")
            || System.Text.RegularExpressions.Regex.IsMatch(u.AbsolutePath,@"^/shorts/[A-Za-z0-9_-]{11}/?$");
    }
    internal static string? ExtractYoutubeUrl(string reason)
    {
        var m=System.Text.RegularExpressions.Regex.Match(reason,@"https://(?:music\.|www\.)?youtube\.com/watch\?v=[A-Za-z0-9_-]{11}(?![A-Za-z0-9_-])|https://youtu\.be/[A-Za-z0-9_-]{11}(?![A-Za-z0-9_-])");
        if(m.Success && IsYoutubeVideo(m.Value))return m.Value;
        // yt-dlp errors often report only the already matched video ID.
        // Accept only an ID explicitly identified by the YouTube extractor.
        var id=System.Text.RegularExpressions.Regex.Match(reason,@"\[youtube\]\s+([A-Za-z0-9_-]{11})\s*:",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return id.Success?"https://www.youtube.com/watch?v="+id.Groups[1].Value:null;
    }
    private sealed record RetryTrack(string Id,string Title,string Url,JsonElement Track,string Reason);
    internal static List<string> RetrySpotifyArgs(Job job,string input,string save,string errors,string archive,int round)
    {
        var args=FastSpotifyArgs(job,save,errors,archive);
        args[1]=input;
        args[args.IndexOf("--threads")+1]=round==1?"2":"1";
        int audio=args.IndexOf("--audio");
        // First retry uses the previous source if known; second searches afresh with YouTube first.
        if(round>=2){args[audio+1]="youtube";args[audio+2]="youtube-music";}
        args.InsertRange(args.IndexOf("--lyrics"),new[]{"--yt-dlp-args","--retries 2 --fragment-retries 2 --socket-timeout 20"});
        return args;
    }
    internal static string RetryMetadata(JsonElement track,string? source)
    {
        var node=System.Text.Json.Nodes.JsonNode.Parse(track.GetRawText())!.AsObject();
        node["download_url"]=source==null?null:System.Text.Json.Nodes.JsonValue.Create(source);
        return node.ToJsonString();
    }
    private static async Task<bool> ProbeAudioAsync(string path,Action<string> log,CancellationToken token)
    {
        try
        {
            if(!File.Exists(path)||new FileInfo(path).Length==0)return false;
            bool audio=false;
            await RunProcessAsync(Path.Combine(Tools,"ffprobe.exe"),new[]{"-v","error","-select_streams","a:0","-show_entries","stream=codec_type","-of","default=noprint_wrappers=1:nokey=1",path},
                Path.GetDirectoryName(path)!,line=>{if(line.Trim()=="audio")audio=true;},token,TimeSpan.FromSeconds(20));
            return audio;
        }
        catch(OperationCanceledException){throw;}
        catch(Exception ex){log("Ses doğrulama: "+ex.Message);return false;}
    }

    // Keep the fast spotDL path. A known, matched source can be processed by
    // the independent executable if spotDL's embedded downloader fails.
    internal static bool CanUseIndependentSource(string reason) =>
        !IsAuthenticationError(reason) &&
        !reason.Contains("HTTP 403",StringComparison.OrdinalIgnoreCase) &&
        !reason.Contains("HTTP Error 403",StringComparison.OrdinalIgnoreCase) &&
        (reason.Contains("YT-DLP download error",StringComparison.OrdinalIgnoreCase) ||
         reason.Contains("Requested format is not available",StringComparison.OrdinalIgnoreCase));
    internal static List<string> IndependentAudioArgs(Job job,string source,string stage)
    {
        if(!IsYoutubeVideo(source) || IsVideo(job.Format))
            throw new ArgumentException("Geçerli eşleşen ses kaynağı gerekli.");
        string f=job.Format.ToLowerInvariant();
        var args=new List<string>{"--ignore-config","--no-colors","--newline","--no-playlist",
            "--no-overwrites","--ffmpeg-location",Tools,"--js-runtimes","deno:"+Path.Combine(Tools,"deno.exe"),
            "--retries","1","--fragment-retries","1","--socket-timeout","20",
            "-f","bestaudio/best","-x","--audio-format",f,"-o",Path.Combine(stage,"source.%(ext)s")};
        if(f is not ("wav" or "flac"))args.AddRange(new[]{"--audio-quality",job.Quality=="En iyi"?"0":job.Quality.Replace(" kbps","K")});
        if(job.CookieFile!=null){ValidateCookieFile(job.CookieFile);args.AddRange(new[]{"--cookies",job.CookieFile});}
        args.AddRange(new[]{"--",source});
        return args;
    }
    private static string ArtistText(JsonElement track)
    {
        if(track.TryGetProperty("artists",out var artists) && artists.ValueKind==JsonValueKind.Array)
        {
            string joined=string.Join(", ",artists.EnumerateArray().Where(v=>v.ValueKind==JsonValueKind.String)
                .Select(v=>v.GetString()).Where(v=>!string.IsNullOrWhiteSpace(v)));
            if(joined.Length>0)return joined;
        }
        return QueueProgress.Str(track,"artist")??"Bilinmeyen sanatçı";
    }
    private static string SafeTrackStem(RetryTrack item)
    {
        string name=ArtistText(item.Track)+" - "+(QueueProgress.Str(item.Track,"name")??item.Title);
        var invalid=Path.GetInvalidFileNameChars();
        name=new string(name.Select(c=>invalid.Contains(c)||char.IsControl(c)?'_':c).ToArray()).Trim(' ','.');
        if(name.Length>140){name=name[..140];if(char.IsHighSurrogate(name[^1]))name=name[..^1];name=name.TrimEnd(' ','.');}
        return "["+item.Id+"] "+(name.Length==0?"Parça":name);
    }
    internal static List<string> IndependentTagArgs(JsonElement track,string input,string output,string? cover)
    {
        var args=new List<string>{"-hide_banner","-nostdin","-v","error","-n","-i",input};
        if(cover!=null)args.AddRange(new[]{"-i",cover});
        args.AddRange(new[]{"-map","0:a:0","-c:a","copy","-map_metadata","-1"});
        if(cover!=null)args.AddRange(new[]{"-map","1:v:0","-c:v","mjpeg","-disposition:v:0","attached_pic",
            "-metadata:s:v:0","title=Album cover","-metadata:s:v:0","comment=Cover (Front)"});
        void Add(string key,string? value){if(!string.IsNullOrWhiteSpace(value))args.AddRange(new[]{"-metadata",key+"="+value});}
        string? Count(string a,string b)
        {
            string? n=QueueProgress.Str(track,a),total=QueueProgress.Str(track,b);
            return string.IsNullOrWhiteSpace(n)?null:string.IsNullOrWhiteSpace(total)?n:n+"/"+total;
        }
        Add("title",QueueProgress.Str(track,"name"));Add("artist",ArtistText(track));
        Add("album",QueueProgress.Str(track,"album_name"));Add("album_artist",QueueProgress.Str(track,"album_artist"));
        Add("date",QueueProgress.Str(track,"date")??QueueProgress.Str(track,"year"));
        Add("track",Count("track_number","tracks_count"));Add("disc",Count("disc_number","disc_count"));
        Add("ISRC",QueueProgress.Str(track,"isrc"));Add("publisher",QueueProgress.Str(track,"publisher"));
        Add("copyright",QueueProgress.Str(track,"copyright_text"));
        if(track.TryGetProperty("genres",out var genres) && genres.ValueKind==JsonValueKind.Array)
            Add("genre",string.Join(", ",genres.EnumerateArray().Where(v=>v.ValueKind==JsonValueKind.String).Select(v=>v.GetString())));
        // Preserve lyrics already present in metadata; do not start a new lyrics search here.
        Add("lyrics",QueueProgress.Str(track,"lyrics"));
        if(Path.GetExtension(output).Equals(".mp3",StringComparison.OrdinalIgnoreCase))
            args.AddRange(new[]{"-id3v2_version","3"});
        args.Add(output);return args;
    }
    private static async Task<string?> TryCoverAsync(JsonElement track,string stage,Action<string> log,CancellationToken token)
    {
        string? url=QueueProgress.Str(track,"cover_url");
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.UserInfo.Length!=0||
            uri.Host is not ("i.scdn.co" or "image-cdn-ak.spotifycdn.com" or "image-cdn-fa.spotifycdn.com"))return null;
        try
        {
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(15));
            using var response=await Http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,limit.Token);
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength is > 8_000_000)return null;
            using var stream=await response.Content.ReadAsStreamAsync(limit.Token);
            using var image=new MemoryStream();byte[] buffer=new byte[32768];int n;
            while((n=await stream.ReadAsync(buffer.AsMemory(),limit.Token))>0)
            {
                if(image.Length+n>8_000_000)return null;
                image.Write(buffer,0,n);
            }
            if(image.Length==0)return null;
            string cover=Path.Combine(stage,"cover.jpg");
            await File.WriteAllBytesAsync(cover,image.ToArray(),limit.Token);
            return cover;
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch(Exception){log("Kapak alınamadı; ses ve diğer etiketler korunacak.");return null;}
    }
    private static async Task IndependentSpotifyFallbackAsync(Job job,string temp,Dictionary<string,RetryTrack> pending,
        HashSet<string> recovered,Dictionary<string,string> reasons,HashSet<string> attempted,int total,int alreadyVerified,
        Action<string> log,CancellationToken token)
    {
        foreach(var item in pending.Values.ToArray())
        {
            token.ThrowIfCancellationRequested();
            if(attempted.Contains(item.Id)||!CanUseIndependentSource(reasons[item.Id]))continue;
            string? source=new[]{job.ManualSource,ExtractYoutubeUrl(item.Reason),QueueProgress.Str(item.Track,"download_url"),
                ExtractYoutubeUrl(reasons[item.Id])}.FirstOrDefault(s=>s!=null&&IsYoutubeVideo(s));
            if(source==null){log("Bağımsız motor: doğrulanabilir eşleşme yok · "+item.Title);continue;}
            attempted.Add(item.Id);
            string stage=Path.Combine(temp,"direct-"+item.Id);
            Directory.CreateDirectory(stage);
            string ext="."+job.Format.ToLowerInvariant(),input=Path.Combine(stage,"source"+ext),tagged=Path.Combine(stage,"tagged"+ext);
            string? lastError=null;
            log("Bağımsız yt-dlp: "+item.Title);
            log("BOXY_SP_RETRY "+JsonSerializer.Serialize(new {round=1,total,verified=alreadyVerified+recovered.Count,remaining=pending.Count,current="Bağımsız motor: "+item.Title}));
            try
            {
                await RunProcessAsync(Path.Combine(Tools,"yt-dlp.exe"),IndependentAudioArgs(job,source,stage),stage,line=>{
                    if(ErrorReason(line) is string err)lastError=err;
                    log("[Bağımsız] "+line);
                },token,TimeSpan.FromMinutes(3),idleTimeout:true);
                if(!await ProbeAudioAsync(input,log,token))throw new IOException("Bağımsız motor geçerli ses dosyası üretmedi.");
                string? cover=job.Format is "MP3" or "M4A" or "FLAC"?await TryCoverAsync(item.Track,stage,log,token):null;
                try
                {
                    await RunProcessAsync(Path.Combine(Tools,"ffmpeg.exe"),IndependentTagArgs(item.Track,input,tagged,cover),
                        stage,line=>log("[Etiket] "+line),token,TimeSpan.FromMinutes(1));
                }
                catch(OperationCanceledException){throw;}
                catch(Exception) when(cover!=null)
                {
                    log("Kapak gömülemedi; kapaksız etiketleme deneniyor.");
                    File.Delete(tagged);
                    await RunProcessAsync(Path.Combine(Tools,"ffmpeg.exe"),IndependentTagArgs(item.Track,input,tagged,null),
                        stage,line=>log("[Etiket] "+line),token,TimeSpan.FromMinutes(1));
                }
                if(!await ProbeAudioAsync(tagged,log,token))throw new IOException("Etiketli ses dosyası doğrulanamadı.");
                string stem=SafeTrackStem(item),dest=Path.Combine(job.Folder,stem+ext);
                int suffix=2;
                while(File.Exists(dest))dest=Path.Combine(job.Folder,stem+" ("+(suffix++)+")"+ext);
                File.Move(tagged,dest);
                recovered.Add(item.Id);pending.Remove(item.Id);
                log("BAĞIMSIZ MOTOR BAŞARILI: "+item.Title+" · "+dest);
                log("BOXY_SP_RETRY "+JsonSerializer.Serialize(new {round=1,total,verified=alreadyVerified+recovered.Count,remaining=pending.Count,current=item.Title}));
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex)
            {
                string reason=lastError??ex.Message;
                reasons[item.Id]+=" | Bağımsız motor: "+reason;
                log("Bağımsız motor başarısız: "+item.Title+" · "+reason);
                if(IsAuthenticationError(reason)||reason.Contains("HTTP 403",StringComparison.OrdinalIgnoreCase)||reason.Contains("HTTP Error 403",StringComparison.OrdinalIgnoreCase))
                {
                    log("Kaynak erişimi reddedildi; bağımsız motorun kalan denemeleri durduruldu.");
                    foreach(var rest in pending.Values)
                        if(CanUseIndependentSource(reasons[rest.Id]))
                        {
                            attempted.Add(rest.Id);
                            if(rest.Id!=item.Id)reasons[rest.Id]+=" | Bağımsız motor: kaynak erişimi reddedildiği için ek deneme yapılmadı.";
                        }
                    break;
                }
            }
            finally{try{Directory.Delete(stage,true);}catch{}}
        }
    }
    private static async Task RetrySpotifyFailuresAsync(Job job,string temp,Dictionary<string,RetryTrack> pending,
        HashSet<string> recovered,Dictionary<string,string> reasons,int total,int alreadyVerified,Action<string> log,CancellationToken token)
    {
        var independentAttempted=new HashSet<string>(StringComparer.Ordinal);
        await IndependentSpotifyFallbackAsync(job,temp,pending,recovered,reasons,independentAttempted,total,alreadyVerified,log,token);
        for(int round=1;round<=2 && pending.Count>0;round++)
        {
            token.ThrowIfCancellationRequested();
            int delay=round==1?3:10;
            log($"Spotify: {pending.Count} eksik parça; yeniden deneme {round}/2 ({(round==1?2:1)} paralel).");
            log("BOXY_SP_RETRY "+JsonSerializer.Serialize(new {round,total,verified=alreadyVerified+recovered.Count,remaining=pending.Count,current=$"{delay} sn sonra tekrar denenecek"}));
            await Task.Delay(TimeSpan.FromSeconds(delay),token);
            string stage=Path.Combine(temp,"retry-"+round);
            Directory.CreateDirectory(stage);
            string input=Path.Combine(stage,"input.spotdl"),save=Path.Combine(stage,"results.spotdl"),
                errors=Path.Combine(stage,"errors.txt"),archive=Path.Combine(stage,"archive.txt");
            var candidates=pending.Values.Where(t=>!independentAttempted.Contains(t.Id)&&!IsAuthenticationError(reasons[t.Id])).ToArray();
            if(candidates.Length==0){log("Ek güvenli tekrar adayı kalmadı.");break;}
            var payload=candidates.Select(t=>RetryMetadata(t.Track,job.ManualSource??(round==1?ExtractYoutubeUrl(t.Reason):null)));
            await File.WriteAllTextAsync(input,"["+string.Join(",",payload)+"]",token);
            string? lastError=null;
            try
            {
                var args=RetrySpotifyArgs(job,input,save,errors,archive,round);
                await RunProcessAsync(Path.Combine(Tools,"spotdl.exe"),args,stage,line=>{
                    string clean=DecodeSpotLog(line);
                    if(ErrorReason(clean) is string err)lastError=err;
                    if(clean.StartsWith("Downloaded ",StringComparison.Ordinal) || clean.Contains(": Downloading",StringComparison.OrdinalIgnoreCase))
                        log("BOXY_SP_RETRY "+JsonSerializer.Serialize(new {round,total,verified=alreadyVerified+recovered.Count,remaining=candidates.Length,current=clean}));
                    log($"[Tekrar {round}] "+clean);
                },token,TimeSpan.FromMinutes(5),idleTimeout:true);
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex){lastError=ex.Message;log("Tekrar deneme motoru: "+ex.Message);}
            var ids=new HashSet<string>(StringComparer.Ordinal);
            if(File.Exists(archive))
                foreach(var line in await File.ReadAllLinesAsync(archive,token))
                    if(SpotifyId(line.Trim()) is string id)ids.Add(id);
            var errLines=File.Exists(errors)?await File.ReadAllLinesAsync(errors,token):Array.Empty<string>();
            string ext="."+job.Format.ToLowerInvariant();
            foreach(var item in candidates)
            {
                token.ThrowIfCancellationRequested();
                string[] matches=Directory.EnumerateFiles(stage).Where(p=>Path.GetFileName(p).StartsWith("["+item.Id+"] ",StringComparison.Ordinal)
                    && Path.GetExtension(p).Equals(ext,StringComparison.OrdinalIgnoreCase)).ToArray();
                if(ids.Contains(item.Id) && matches.Length==1 && await ProbeAudioAsync(matches[0],log,token))
                {
                    string dest=Path.Combine(job.Folder,Path.GetFileName(matches[0]));
                    // Keep any prior file intact; only promote a verified newly downloaded file.
                    if(File.Exists(dest))
                    {
                        string stem=Path.GetFileNameWithoutExtension(dest);int n=2;
                        do{dest=Path.Combine(job.Folder,$"{stem} ({n++}){ext}");}while(File.Exists(dest));
                    }
                    File.Move(matches[0],dest);
                    recovered.Add(item.Id);pending.Remove(item.Id);
                    log("YENİDEN DENEME BAŞARILI: "+item.Title+" · "+dest);
                    log("BOXY_SP_RETRY "+JsonSerializer.Serialize(new {round,total,verified=alreadyVerified+recovered.Count,remaining=pending.Count,current=item.Title}));
                }
                else
                {
                    string reason=errLines.FirstOrDefault(l=>SpotifyId(ExtractTrackUrl(l))==item.Id)
                        ??lastError??"Başarılı arşiv kaydı veya doğrulanabilir dosya yok.";
                    reasons[item.Id]+=$" | Deneme {round+1}: {reason}";
                }
            }
            await IndependentSpotifyFallbackAsync(job,temp,pending,recovered,reasons,independentAttempted,total,alreadyVerified,log,token);
            // A widespread explicit access challenge is not a transient connection failure.
            if(ids.Count==0 && candidates.Count(t=>IsAuthenticationError(reasons[t.Id]))>=2)
            {
                foreach(var item in pending.Values)
                    if(!IsAuthenticationError(reasons[item.Id]))
                        reasons[item.Id]+=" | YouTube oturum doğrulaması: toplu erişim sorunu nedeniyle ek denemeler durduruldu.";
                log("YouTube oturum doğrulaması istiyor; kalan tekrarlar durduruldu.");
                break;
            }
        }
    }
    private static async Task RunSpotifyAsync(Job job,Action<string> log,CancellationToken token)
    {
        Validate(job);
        using var names=new SpotifyFiles(job.Folder,"."+job.Format.ToLowerInvariant(),log);
        job=new Job(job.Url,job.Format,job.Quality,names.Stage,job.Playlist,job.Video,job.ManualSource){CookieFile=job.CookieFile,Naming=job.Naming};
        string exe=Path.Combine(Tools,"spotdl.exe");
        string temp=Path.Combine(Root,"metadata-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        string save=Path.Combine(temp,"results.spotdl"), errors=Path.Combine(temp,"errors.txt"), archive=Path.Combine(temp,"successful.txt");
        try
        {
            var sw=Stopwatch.StartNew();
            object gate=new();
            int discovered=0,reported=0;
            string title="Spotify listesi", latest="Spotify listesi okunuyor", stage="Liste okunuyor";
            string? lastError=null;
            void Publish()
            {
                // Serialize while holding the state lock; dispatch outside the lock.
                string packet;
                lock(gate)packet="BOXY_SP_FAST "+JsonSerializer.Serialize(new {
                    total=discovered,reported,title,current=latest,stage,seconds=(int)sw.Elapsed.TotalSeconds
                });
                log(packet);
            }
            log($"Spotify hızlı mod: tek işlem, {SpotifyWorkers} paralel parça. Toplu save ön hazırlığı yok.");
            Publish();
            var args=FastSpotifyArgs(job,save,errors,archive);
            var task=RunProcessAsync(exe,args,job.Folder,line=>{
                string clean=DecodeSpotLog(line);
                bool changed=false;
                lock(gate)
                {
                    var found=System.Text.RegularExpressions.Regex.Match(clean,@"^Found\s+(\d+)\s+songs?\s+in\s+(.+?)\s+\([^)]+\)$");
                    if(found.Success && int.TryParse(found.Groups[1].Value,out int count))
                    { discovered=Math.Max(discovered,count); title=found.Groups[2].Value; latest=$"{count} parça bulundu"; changed=true; }
                    var download=System.Text.RegularExpressions.Regex.Match(clean,@"^Downloaded\s+""(.*)""\s*:");
                    var skip=System.Text.RegularExpressions.Regex.Match(clean,@"^Skipping\s+(.+?)\s+\(file already exists\)");
                    if(download.Success || skip.Success)
                    {
                        reported++; latest=(download.Success?download:skip).Groups[1].Value;
                        stage=download.Success?"Motor tamamladı":"Mevcut dosya atlandı"; changed=true;
                    }
                    else
                    {
                        var step=System.Text.RegularExpressions.Regex.Match(clean,@"^(.*):\s*(Searching for song|Getting audio meta|Downloading|Converting|Embedding metadata|Done|Error)\s*$",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        if(step.Success){latest=step.Groups[1].Value; stage=step.Groups[2].Value switch
                            {"Searching for song"=>"Kaynak aranıyor","Getting audio meta"=>"Ses bilgileri","Downloading"=>"İndiriliyor","Converting"=>"Dönüştürülüyor","Embedding metadata"=>"Etiketleniyor","Error"=>"Parça hatası",_=>"İşleniyor"};changed=true;}
                    }
                    if(ErrorReason(clean) is string error)lastError=error;
                }
                if(changed)Publish();
                log(clean);
            },token,TimeSpan.FromMinutes(5),idleTimeout:true);
            Exception? processError=null;
            try
            {
                while(!task.IsCompleted)
                {
                    await Task.WhenAny(task,Task.Delay(TimeSpan.FromSeconds(5)));
                    if(!task.IsCompleted)Publish();
                }
                await task;
            }
            catch(Exception ex){processError=ex;}
            string[] errorLines=File.Exists(errors)?await File.ReadAllLinesAsync(errors):Array.Empty<string>();
            if(!File.Exists(save))
            {
                string reason=processError?.Message??lastError??"SpotDL sonuç listesini yazmadı.";
                Emit(log,"LIST",new {title,total=Math.Max(discovered,1)});
                foreach(string line in errorLines.Where(l=>l.Contains("open.spotify.com/track/")))
                    Emit(log,"FAIL",new {title="Kaynak hata kaydı",url=ExtractTrackUrl(line)??job.Url,reason=line});
                Emit(log,"FAIL",new {title="Sonuç listesi alınamadı",url=job.Url,reason=reason+
                    " Tamamlanmış olabilecek dosyalar çalışma klasöründe korundu; tüm parçaların kimlikleri doğrulanamadı."});
                token.ThrowIfCancellationRequested();
                throw new IOException(reason,processError);
            }
            using var doc=JsonDocument.Parse(await File.ReadAllTextAsync(save));
            if(doc.RootElement.ValueKind!=JsonValueKind.Array)throw new IOException("SpotDL sonuç listesi geçersiz.");
            var tracks=doc.RootElement.EnumerateArray().ToArray();
            if(tracks.Length==0)throw new IOException("SpotDL sonuç listesi boş.");
            title=tracks.Where(t=>t.ValueKind==JsonValueKind.Object).Select(t=>QueueProgress.Str(t,"list_name"))
                .FirstOrDefault(s=>!string.IsNullOrWhiteSpace(s))??title;
            if(tracks.Length==1 && discovered==0 && tracks[0].ValueKind==JsonValueKind.Object)title=TrackName(tracks[0]);
            int total=Math.Max(discovered,tracks.Length);
            Emit(log,"LIST",new {title,total});
            // The archive is written by spotDL only for returned successful paths.
            var successIds=new HashSet<string>(StringComparer.Ordinal);
            if(File.Exists(archive))
                foreach(string line in await File.ReadAllLinesAsync(archive))
                    if(SpotifyId(line.Trim()) is string id)successIds.Add(id);
            string extension="."+job.Format.ToLowerInvariant();
            var files=Directory.EnumerateFiles(job.Folder).Where(p=>Path.GetExtension(p).Equals(extension,StringComparison.OrdinalIgnoreCase))
                .Select(p=>(Path:p,Match:System.Text.RegularExpressions.Regex.Match(Path.GetFileName(p),@"^\[([A-Za-z0-9]{22})\] ")))
                .Where(p=>p.Match.Success).GroupBy(p=>p.Match.Groups[1].Value,StringComparer.Ordinal)
                .ToDictionary(g=>g.Key,g=>g.Select(p=>p.Path).ToArray(),StringComparer.Ordinal);
            log($"Spotify: {tracks.Length} sonuç; {successIds.Count} başarılı kimlik. Dosyalar doğrulanıyor.");
            // Probe each distinct file once; use bounded parallelism rather than 118 serial process launches.
            var verified=new System.Collections.Concurrent.ConcurrentDictionary<string,bool>(StringComparer.Ordinal);
            await Parallel.ForEachAsync(successIds,new ParallelOptions{MaxDegreeOfParallelism=4},async(id,_)=>{
                bool ok=false;
                if(files.TryGetValue(id,out var candidates) && candidates.Length==1)
                {
                    try
                    {
                        string path=candidates[0];
                        if(new FileInfo(path).Length>0)
                        {
                            bool audio=false;
                            await RunProcessAsync(Path.Combine(Tools,"ffprobe.exe"),new[]{"-v","error","-select_streams","a:0","-show_entries","stream=codec_type","-of","default=noprint_wrappers=1:nokey=1",path},job.Folder,
                                line=>{if(line.Trim()=="audio")audio=true;},CancellationToken.None,TimeSpan.FromSeconds(20));
                            ok=audio;
                        }
                    }
                    catch(Exception ex){log("Dosya doğrulama: "+id+" · "+ex.Message);}
                }
                verified[id]=ok;
            });
            // Retry only unresolved IDs, never the full playlist. Retain the original report until final verification.
            var retry=new Dictionary<string,RetryTrack>(StringComparer.Ordinal);
            var retryReasons=new Dictionary<string,string>(StringComparer.Ordinal);
            var recovered=new HashSet<string>(StringComparer.Ordinal);
            int alreadyVerified=0;
            foreach(var track in tracks)
            {
                if(track.ValueKind!=JsonValueKind.Object)continue;
                string? id=SpotifyId(QueueProgress.Str(track,"song_id"))??SpotifyId(QueueProgress.Str(track,"url"));
                if(id==null)continue;
                string? error=errorLines.FirstOrDefault(l=>SpotifyId(ExtractTrackUrl(l))==id);
                if(error==null && verified.TryGetValue(id,out bool ok) && ok){alreadyVerified++;continue;}
                string reason=error??"İlk denemede dosya doğrulanamadı.";
                if(retry.TryAdd(id,new RetryTrack(id,TrackName(track),QueueProgress.Str(track,"url")??"https://open.spotify.com/track/"+id,track,reason)))
                    retryReasons[id]=reason;
            }
            if(!token.IsCancellationRequested && retry.Count>0)
            {
                try{await RetrySpotifyFailuresAsync(job,temp,retry,recovered,retryReasons,total,alreadyVerified,log,token);}
                catch(OperationCanceledException){processError=new OperationCanceledException(token);}
                catch(Exception ex){log("Otomatik tekrar işlemi: "+ex.Message);}
            }
            foreach(string id in verified.Where(p=>p.Value).Select(p=>p.Key).Concat(recovered).Distinct(StringComparer.Ordinal).ToArray())
            {
                try
                {
                    var track=tracks.FirstOrDefault(t=>t.ValueKind==JsonValueKind.Object&&
                        (SpotifyId(QueueProgress.Str(t,"song_id"))??SpotifyId(QueueProgress.Str(t,"url")))==id);
                    string? name=track.ValueKind==JsonValueKind.Object?AudioMetadata.FromSpotify(track,"Parça").FileName(job.Naming,extension):null;
                    // Keep the historical spotDL name for the default pattern and existing aliases.
                    names.PublishVerified(id,extension,job.Naming==AudioNaming.ArtistTitle?null:name);
                }
                catch(Exception ex)
                {
                    recovered.Remove(id);verified[id]=false;
                    retryReasons[id]="Dosya adı/kayıt işlemi: "+ex.Message;
                    log("Dosya hedefe aktarılamadı: "+id+" · "+ex.Message);
                }
            }
            Emit(log,"LIST",new {title,total});
            for(int i=0;i<tracks.Length;i++)
            {
                var track=tracks[i];
                string name=track.ValueKind==JsonValueKind.Object?TrackName(track):$"Bilinmeyen parça #{i+1}";
                string url=track.ValueKind==JsonValueKind.Object?QueueProgress.Str(track,"url")??job.Url:job.Url;
                string? id=track.ValueKind==JsonValueKind.Object?SpotifyId(QueueProgress.Str(track,"song_id"))??SpotifyId(url):null;
                Emit(log,"ITEM",new {title=name,index=i+1});
                var error=errorLines.FirstOrDefault(l=>id!=null && SpotifyId(ExtractTrackUrl(l))==id);
                if(id!=null && (recovered.Contains(id) || (error==null && verified.TryGetValue(id,out bool ok) && ok)))Emit(log,"DONE",new {});
                else
                {
                    string reason=error??(id==null?"Spotify parça kimliğini bildirmedi.":!successIds.Contains(id)?
                        "SpotDL başarılı indirme kaydı oluşturmadı.":"Dosya bulunamadı, birden fazla eşleşme var veya ses akışı doğrulanamadı.");
                    if(id!=null && retryReasons.TryGetValue(id,out var history))reason=history;
                    Emit(log,"FAIL",new {title=name,url,reason});
                    log("İNDİRİLEMEDİ: "+name+" | "+reason);
                }
            }
            for(int i=tracks.Length;i<total;i++)
                Emit(log,"FAIL",new {title=$"Spotify tarafından bildirilmeyen parça #{i+1}",url=job.Url,reason="Kaynak parça kimliğini sonuç listesine eklemedi."});
            token.ThrowIfCancellationRequested();
            if(processError!=null && tracks.Length==0)throw new IOException(processError.Message,processError);
        }
        finally { try { Directory.Delete(temp,true); } catch {} }
    }
    private static string? ExtractTrackUrl(string line)
    {
        var match=System.Text.RegularExpressions.Regex.Match(line,@"https://open\.spotify\.com/track/[A-Za-z0-9]{22}");
        return match.Success?match.Value:null;
    }
    private static string TrackName(JsonElement track)
    {
        string name=QueueProgress.Str(track,"name")??"Bilinmeyen parça";
        string? artist=QueueProgress.Str(track,"artist");
        return string.IsNullOrWhiteSpace(artist)?name:artist+" - "+name;
    }
    private record Dependency(string Repo, string Release, Func<string,bool> Match, string[] Names, bool Zip);
    private static Dependency[] Dependencies => new[]
    {
        new Dependency("yt-dlp/yt-dlp","latest", n=>n=="yt-dlp.exe",new[]{"yt-dlp.exe"},false),
        new Dependency("spotDL/spotify-downloader","latest",n=>n.StartsWith("spotdl-",StringComparison.OrdinalIgnoreCase) && n.EndsWith("-win32.exe",StringComparison.OrdinalIgnoreCase),new[]{"spotdl.exe"},false),
        new Dependency("denoland/deno","latest",n=>n=="deno-x86_64-pc-windows-msvc.zip",new[]{"deno.exe"},true),
        new Dependency("yt-dlp/FFmpeg-Builds","tags/latest",n=>n=="ffmpeg-master-latest-win64-gpl.zip",new[]{"ffmpeg.exe","ffprobe.exe"},true)
    };
    internal static async Task InstallAsync(bool update, Action<string> log, CancellationToken token,bool searchOnly=false)
    {
        Directory.CreateDirectory(Tools);
        foreach (var dep in Dependencies)
        {
            if(searchOnly && !dep.Names.Contains("yt-dlp.exe") && !dep.Names.Contains("deno.exe"))continue;
            token.ThrowIfCancellationRequested();
            if (!update && dep.Names.All(n=>File.Exists(Path.Combine(Tools,n)) && new FileInfo(Path.Combine(Tools,n)).Length>0)) continue;
            log("Kuruluyor / güncelleniyor: "+dep.Repo);
            using var response = await Http.GetAsync("https://api.github.com/repos/"+dep.Repo+"/releases/"+dep.Release,token);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            var asset = document.RootElement.GetProperty("assets").EnumerateArray().FirstOrDefault(a=>dep.Match(a.GetProperty("name").GetString()??""));
            if (asset.ValueKind == JsonValueKind.Undefined) throw new IOException(dep.Repo+": Windows paketi bulunamadı.");
            string url = asset.GetProperty("browser_download_url").GetString()!;
            string? digest = asset.TryGetProperty("digest",out var d) && d.ValueKind==JsonValueKind.String ? d.GetString() : null;
            string temp = Path.Combine(Tools,Guid.NewGuid().ToString("N")+".part");
            var staged = new List<(string Temp,string Dest)>();
            try
            {
                using var download = await Http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);
                download.EnsureSuccessStatusCode();
                await using (var output = File.Create(temp))
                await using (var input = await download.Content.ReadAsStreamAsync(token))
                    await input.CopyToAsync(output,token);
                if (digest?.StartsWith("sha256:")==true)
                {
                    await using var stream=File.OpenRead(temp);
                    string hash=Convert.ToHexString(await SHA256.HashDataAsync(stream,token));
                    if (!hash.Equals(digest[7..],StringComparison.OrdinalIgnoreCase)) throw new IOException("SHA-256 uyuşmuyor: "+dep.Repo);
                }
                else log("Not: yayıncı bu paket için SHA-256 sağlamadı.");
                if (dep.Zip)
                {
                    using var zip=ZipFile.OpenRead(temp);
                    foreach (string name in dep.Names)
                    {
                        var entry=zip.Entries.FirstOrDefault(e=>Path.GetFileName(e.FullName)==name) ?? throw new IOException("Arşiv eksik: "+name);
                        string part=Path.Combine(Tools,Guid.NewGuid().ToString("N")+".part");
                        staged.Add((part,Path.Combine(Tools,name)));
                        await using var source=entry.Open();
                        await using var dest=File.Create(part);
                        await source.CopyToAsync(dest,token);
                    }
                }
                else staged.Add((temp,Path.Combine(Tools,dep.Names[0])));
                token.ThrowIfCancellationRequested();
                foreach (var pair in staged) File.Move(pair.Temp,pair.Dest,true);
                log("Hazır: "+dep.Repo);
            }
            finally
            {
                foreach (var pair in staged) if (File.Exists(pair.Temp)) File.Delete(pair.Temp);
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
