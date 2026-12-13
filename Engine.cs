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

namespace Boxy;

internal static class Engine
{
    internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BoxyMediaDownloader");
    private static readonly string Tools = Path.Combine(Root, "tools");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(20) };
    static Engine() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("BoxyMediaDownloader/0.3");
    internal static bool IsSpotify(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) &&
        (u.Host.Equals("open.spotify.com", StringComparison.OrdinalIgnoreCase) || u.Host.Equals("spotify.link", StringComparison.OrdinalIgnoreCase));
    internal static bool IsVideo(string format) => format is "MP4" or "MKV" or "WEBM" or "MOV";
    internal static void Validate(Job job)
    {
        if (!Uri.TryCreate(job.Url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || string.IsNullOrEmpty(u.Host) || u.UserInfo.Length != 0)
            throw new ArgumentException("Geçerli HTTP(S) bağlantısı gir: " + job.Url);
        if (IsSpotify(job.Url) && IsVideo(job.Format)) throw new ArgumentException("Spotify bağlantısı yalnızca ses formatlarını destekler.");
        if (string.IsNullOrWhiteSpace(job.Folder)) throw new ArgumentException("Kayıt klasörünü seç.");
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
            "--js-runtimes","deno:"+Path.Combine(Tools,"deno.exe"),"--paths",job.Folder,"-o","%(title).180B [%(id)s].%(ext)s",
            "--no-simulate","--no-quiet","--progress","--output-na-placeholder","null",
            "--print","before_dl:BOXY_ITEM "+QueueProgress.YtItemTemplate,
            "--print","after_move:BOXY_DONE "+QueueProgress.YtItemTemplate,
            "--progress-template","download:BOXY_PROGRESS "+QueueProgress.YtProgressTemplate,
            job.Playlist ? "--yes-playlist" : "--no-playlist"};
        if (IsVideo(job.Format))
        {
            string cap = q == "En iyi" ? "" : "[height<=" + q.TrimEnd('p') + "]";
            a.AddRange(new[] {"-f","bv*"+cap+"+ba/b"+cap,"--merge-output-format",f,"--recode-video",f});
        }
        else
        {
            a.AddRange(new[] {"-f","bestaudio/best","-x","--audio-format",f});
            if (f is not ("wav" or "flac")) a.AddRange(new[] {"--audio-quality", q == "En iyi" ? "0" : q.Replace(" kbps","K")});
        }
        a.Add("--"); a.Add(job.Url);
        return (Path.Combine(Tools,"yt-dlp.exe"),a);
    }
    internal static async Task RunAsync(Job job, Action<string> log, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (IsSpotify(job.Url)) { await RunSpotifyAsync(job,log,token); return; }
        var (exe,args) = Command(job);
        await RunProcessAsync(exe,args,job.Folder,log,token);
    }
    private static async Task RunProcessAsync(string exe, IEnumerable<string> args, string folder, Action<string> log, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(folder);
        var info = new ProcessStartInfo(exe) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true, WorkingDirectory=folder, StandardOutputEncoding=System.Text.Encoding.UTF8, StandardErrorEncoding=System.Text.Encoding.UTF8 };
        info.Environment["PATH"] = Tools + ";" + info.Environment["PATH"];
        info.Environment["PYTHONUTF8"] = "1";
        info.Environment["PYTHONIOENCODING"] = "utf-8";
        info.Environment["COLUMNS"] = "500";
        info.Environment["NO_COLOR"] = "1";
        foreach (string arg in args) info.ArgumentList.Add(arg);
        using var process = new Process { StartInfo=info };
        process.OutputDataReceived += (_,e) => { if(e.Data != null) log(e.Data); };
        process.ErrorDataReceived += (_,e) => { if(e.Data != null) log(e.Data); };
        if (!process.Start()) throw new IOException("Motor başlatılamadı.");
        process.BeginOutputReadLine(); process.BeginErrorReadLine();
        using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch { } });
        await process.WaitForExitAsync();
        await Task.Run(process.WaitForExit);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0) throw new IOException($"Motor hata kodu: {process.ExitCode}");
    }
    private static async Task RunSpotifyAsync(Job job, Action<string> log, CancellationToken token)
    {
        Validate(job);
        string exe = Path.Combine(Tools, "spotdl.exe");
        string temp = Path.Combine(Root, "metadata-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        string save = Path.Combine(temp,"playlist.spotdl");
        try
        {
            await RunProcessAsync(exe,new[] {"save",job.Url,"--save-file",save,"--simple-tui","--ffmpeg",Path.Combine(Tools,"ffmpeg.exe")},job.Folder,log,token);
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(save,token));
            var tracks = doc.RootElement.EnumerateArray().ToArray();
            if (tracks.Length == 0) throw new IOException("Spotify listesinde erişilebilir parça bulunamadı.");
            string title = tracks.Select(t=>QueueProgress.Str(t,"list_name")).FirstOrDefault(s=>!string.IsNullOrWhiteSpace(s)) ?? "";
            if (string.IsNullOrWhiteSpace(title)) title = tracks.Length == 1 ? TrackName(tracks[0]) : "Spotify listesi";
            log("BOXY_SP_LIST "+JsonSerializer.Serialize(new {title,total=tracks.Length}));
            int errors = 0;
            for (int i=0;i<tracks.Length;i++)
            {
                token.ThrowIfCancellationRequested();
                string trackName=TrackName(tracks[i]);
                log("BOXY_SP_ITEM "+JsonSerializer.Serialize(new {title=trackName,index=i+1}));
                string single=Path.Combine(temp,"track.spotdl");
                await File.WriteAllTextAsync(single,"["+tracks[i].GetRawText()+"]",token);
                var (_,args) = Command(job);
                args[1]=single;
                args.AddRange(new[]{"--threads","1","--log-level","INFO"});
                bool confirmed=false;
                try
                {
                    await RunProcessAsync(exe,args,job.Folder,line=>{
                        if (line.Contains("Downloaded ",StringComparison.OrdinalIgnoreCase) || line.Contains("(file already exists)",StringComparison.OrdinalIgnoreCase)) confirmed=true;
                        log(line);
                    },token);
                    if (!confirmed) throw new IOException("spotDL tamamlanmış dosyayı doğrulamadı.");
                    log("BOXY_SP_DONE {}");
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { errors++; log("BOXY_SP_FAIL {}"); log(trackName+": "+ex.Message); }
            }
            if (errors>0) throw new IOException($"{errors} Spotify parçası indirilemedi.");
        }
        finally { try { Directory.Delete(temp,true); } catch { } }
    }
    private static string TrackName(JsonElement track)
    {
        string name=QueueProgress.Str(track,"name") ?? "Bilinmeyen parça";
        string? artist=QueueProgress.Str(track,"artist");
        return string.IsNullOrWhiteSpace(artist) ? name : artist+" - "+name;
    }
    private record Dependency(string Repo, string Release, Func<string,bool> Match, string[] Names, bool Zip);
    private static Dependency[] Dependencies => new[]
    {
        new Dependency("yt-dlp/yt-dlp","latest", n=>n=="yt-dlp.exe",new[]{"yt-dlp.exe"},false),
        new Dependency("spotDL/spotify-downloader","latest",n=>n.StartsWith("spotdl-",StringComparison.OrdinalIgnoreCase) && n.EndsWith("-win32.exe",StringComparison.OrdinalIgnoreCase),new[]{"spotdl.exe"},false),
        new Dependency("denoland/deno","latest",n=>n=="deno-x86_64-pc-windows-msvc.zip",new[]{"deno.exe"},true),
        new Dependency("yt-dlp/FFmpeg-Builds","tags/latest",n=>n=="ffmpeg-master-latest-win64-gpl.zip",new[]{"ffmpeg.exe","ffprobe.exe"},true)
    };
    internal static async Task InstallAsync(bool update, Action<string> log, CancellationToken token)
    {
        Directory.CreateDirectory(Tools);
        foreach (var dep in Dependencies)
        {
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
