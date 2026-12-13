using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace MediaDownloader;

public sealed record VideoSettings(string Codec,string Fps,string Bitrate,string Profile,string Level,string Pixel,
    string AudioCodec,string AudioBitrate,string SampleRate,string Channels)
{
    public static string[] VideoCodecs(string format) => format switch
    {
        "WEBM" => new[]{"VP9","VP8","AV1"},
        "AVI" => new[]{"MPEG-4 / Xvid","MPEG-2","H.264 / AVC"},
        "MPG" => new[]{"MPEG-2"},
        "MKV" => new[]{"H.264 / AVC","H.265 / HEVC","MPEG-4 / Xvid","MPEG-2","VP9","AV1"},
        _ => new[]{"H.264 / AVC","H.265 / HEVC","MPEG-4 / Xvid","AV1"}
    };
    public static string[] AudioCodecs(string format) => format switch
    {
        "WEBM" => new[]{"Opus","Vorbis"},
        "AVI" => new[]{"MP3","AC-3","PCM"},
        "MPG" => new[]{"MP2","AC-3"},
        "MKV" => new[]{"AAC-LC","MP3","AC-3","Opus","FLAC","PCM"},
        "MOV" => new[]{"AAC-LC","PCM","MP3","AC-3"},
        _ => new[]{"AAC-LC","MP3","AC-3"}
    };
    private string VEncoder => Codec switch
    {
        "H.264 / AVC"=>"libx264", "H.265 / HEVC"=>"libx265","MPEG-4 / Xvid"=>"mpeg4","MPEG-2"=>"mpeg2video",
        "VP9"=>"libvpx-vp9","VP8"=>"libvpx","AV1"=>"libaom-av1",_=>throw new ArgumentException("Video codec geçersiz.")
    };
    private string AEncoder => AudioCodec switch
    {
        "AAC-LC"=>"aac","MP3"=>"libmp3lame","AC-3"=>"ac3","MP2"=>"mp2","Opus"=>"libopus","Vorbis"=>"libvorbis",
        "PCM"=>"pcm_s16le","FLAC"=>"flac",_=>throw new ArgumentException("Ses codec geçersiz.")
    };
    private (int Width,int Height) Bounds(string quality)
    {
        int h=int.Parse(quality.TrimEnd('p'),CultureInfo.InvariantCulture);
        int w=h switch {144=>256,240=>426,360=>640,480=>854,576=>1024,720=>1280,1080=>1920,1440=>2560,2160=>3840,4320=>7680,_=>throw new ArgumentException("Çözünürlük geçersiz.")};
        if(Codec=="MPEG-2" && h<=576 || Codec=="MPEG-4 / Xvid" && h<=480)w=Math.Min(w,720);
        return(w,h);
    }
    private string FpsArg=>Fps switch{"23.976"=>"24000/1001","29.97"=>"30000/1001","59.94"=>"60000/1001",_=>Fps};
    public void Validate(string format,string quality)
    {
        if(!VideoCodecs(format).Contains(Codec)||!AudioCodecs(format).Contains(AudioCodec))
            throw new ArgumentException("Seçilen codec ve dosya formatı uyumsuz.");
        if(Pixel=="10-bit 4:2:0" && Codec is not ("H.265 / HEVC" or "VP9" or "AV1"))
            throw new ArgumentException("Bu codec için 10-bit seçilemez.");
        if(Codec=="MPEG-2" && Fps=="Kaynak")
            throw new ArgumentException("MPEG-2 için sabit FPS seç (ör. 25 veya 30).");
        if(AudioCodec=="Opus" && SampleRate is not ("Otomatik" or "48000"))
            throw new ArgumentException("Opus için 48000 Hz veya Otomatik seç.");
        if(AudioCodec=="AC-3" && SampleRate=="32000" && Channels=="Kaynak")
            throw new ArgumentException("AC-3 için stereo veya mono seç.");
        if(Codec=="H.264 / AVC" && Level!="Otomatik")
        {
            if(quality=="En iyi" || Fps=="Kaynak")throw new ArgumentException("H.264 seviyesi seçildiğinde sabit FPS ve maksimum çözünürlük de seçilmeli.");
            var (w,h)=Bounds(quality);
            double fps=double.Parse(Fps,CultureInfo.InvariantCulture);
            var (frame,rate)=Level switch
            {
                "3.0"=>(1620,40500),"3.1"=>(3600,108000),"3.2"=>(5120,216000),"4.0" or "4.1"=>(8192,245760),
                "4.2"=>(8704,522240),"5.0"=>(22080,589824),"5.1"=>(36864,983040),"5.2"=>(36864,2073600),_=>(0,0)
            };
            int blocks=((w+15)/16)*((h+15)/16);
            if(blocks>frame||blocks*fps>rate+0.01)throw new ArgumentException("Seçilen H.264 seviyesi, çözünürlük ve FPS için yetersiz.");
            if(Bitrate!="Otomatik")
            {
                int max=Level switch{"3.0"=>10000,"3.1"=>14000,"3.2" or "4.0"=>20000,"4.1" or "4.2"=>50000,"5.0"=>135000,_=>240000};
                if(int.Parse(Bitrate,CultureInfo.InvariantCulture)>max)throw new ArgumentException("Video bitrate seçilen H.264 seviyesini aşıyor.");
            }
        }
    }
    public List<string> BuildArgs(string input,string output,string format,string quality)
    {
        Validate(format,quality);
        var args=new List<string>{"-hide_banner","-nostdin","-y","-loglevel","warning","-nostats","-progress","pipe:1","-i",input,
            "-map","0:v:0","-map","0:a:0?","-sn","-dn","-c:v",VEncoder,"-pix_fmt",Pixel=="10-bit 4:2:0"?"yuv420p10le":"yuv420p"};
        if(quality!="En iyi")
        {
            var (w,h)=Bounds(quality);
            args.AddRange(new[]{"-vf",$"scale=w='min(iw,{w})':h='min(ih,{h})':force_original_aspect_ratio=decrease:force_divisible_by=2:reset_sar=1"});
        }
        else args.AddRange(new[]{"-vf","scale=trunc(iw/2)*2:trunc(ih/2)*2"});
        if(Fps!="Kaynak")args.AddRange(new[]{"-r",FpsArg,"-fps_mode","cfr"});
        if(Codec is "H.264 / AVC" or "H.265 / HEVC")args.AddRange(new[]{"-preset","medium"});
        if(Codec=="H.264 / AVC")
        {
            if(Profile!="Otomatik")args.AddRange(new[]{"-profile:v",Profile.ToLowerInvariant()});
            if(Level!="Otomatik")args.AddRange(new[]{"-level:v",Level,"-refs","3"});
        }
        if(Codec=="MPEG-4 / Xvid" && format=="AVI")args.AddRange(new[]{"-vtag","XVID","-bf","0"});
        if(Codec=="H.265 / HEVC" && format is ("MP4" or "MOV"))args.AddRange(new[]{"-tag:v","hvc1"});
        if(Codec=="AV1")args.AddRange(new[]{"-cpu-used","6"});
        if(Codec=="VP9")args.AddRange(new[]{"-deadline","good","-cpu-used","4"});
        if(Bitrate=="Otomatik")
        {
            if(Codec is "MPEG-4 / Xvid" or "MPEG-2")args.AddRange(new[]{"-q:v","4"});
            else if(Codec=="VP8")args.AddRange(new[]{"-crf","25","-b:v","2M"});
            else if(Codec is "VP9" or "AV1")args.AddRange(new[]{"-crf","31","-b:v","0"});
            else args.AddRange(new[]{"-crf",Codec=="H.265 / HEVC"?"25":"23"});
        }
        else
        {
            int kb=int.Parse(Bitrate,CultureInfo.InvariantCulture);
            args.AddRange(new[]{"-b:v",kb+"k","-maxrate",kb+"k","-bufsize",(kb*2)+"k"});
        }
        args.AddRange(new[]{"-c:a",AEncoder});
        if(AudioCodec=="AAC-LC")args.AddRange(new[]{"-profile:a","aac_low"});
        if(AudioBitrate!="Otomatik" && AudioCodec is not ("PCM" or "FLAC"))args.AddRange(new[]{"-b:a",AudioBitrate+"k"});
        if(SampleRate!="Otomatik")args.AddRange(new[]{"-ar",SampleRate});
        else if(AudioCodec=="Opus" || format=="MPG")args.AddRange(new[]{"-ar","48000"});
        if(Channels!="Kaynak")args.AddRange(new[]{"-ac",Channels=="Mono (1)"?"1":"2"});
        if(format is "MP4" or "MOV")args.AddRange(new[]{"-movflags","+faststart"});
        if(format=="MPG")args.AddRange(new[]{"-f","vob"});
        args.Add(output);
        return args;
    }
    public void Verify(JsonElement root,string quality)
    {
        var streams=root.GetProperty("streams").EnumerateArray().ToArray();
        var video=streams.FirstOrDefault(s=>QueueProgress.Str(s,"codec_type")=="video");
        if(video.ValueKind!=JsonValueKind.Object)throw new System.IO.IOException("Çıktıda video akışı yok.");
        string expected=Codec switch{"H.264 / AVC"=>"h264","H.265 / HEVC"=>"hevc","MPEG-4 / Xvid"=>"mpeg4","MPEG-2"=>"mpeg2video",_=>Codec.ToLowerInvariant()};
        if(QueueProgress.Str(video,"codec_name")!=expected)throw new System.IO.IOException("Çıktı video codec doğrulanamadı.");
        if(QueueProgress.Str(video,"pix_fmt")!=(Pixel=="10-bit 4:2:0"?"yuv420p10le":"yuv420p"))
            throw new System.IO.IOException("Çıktı piksel formatı doğrulanamadı.");
        if(quality!="En iyi")
        {
            var(w,h)=Bounds(quality);
            if(video.GetProperty("width").GetInt32()>w||video.GetProperty("height").GetInt32()>h)
                throw new System.IO.IOException("Çıktı çözünürlüğü seçilen sınırı aşıyor.");
        }
        if(Fps!="Kaynak")
        {
            string[] parts=(QueueProgress.Str(video,"avg_frame_rate")??"0/1").Split('/');
            if(parts.Length!=2||!double.TryParse(parts[0],CultureInfo.InvariantCulture,out double n)||
                !double.TryParse(parts[1],CultureInfo.InvariantCulture,out double d)||d==0||
                Math.Abs(n/d-double.Parse(Fps,CultureInfo.InvariantCulture))>0.1)
                throw new System.IO.IOException("Çıktı FPS doğrulanamadı.");
        }
        var audio=streams.FirstOrDefault(s=>QueueProgress.Str(s,"codec_type")=="audio");
        if(audio.ValueKind==JsonValueKind.Object)
        {
            string expectedAudio=AudioCodec switch{"AAC-LC"=>"aac","AC-3"=>"ac3","PCM"=>"pcm_s16le",_=>AudioCodec.ToLowerInvariant()};
            if(QueueProgress.Str(audio,"codec_name")!=expectedAudio)throw new System.IO.IOException("Çıktı ses codec doğrulanamadı.");
            if(Channels!="Kaynak" && audio.GetProperty("channels").GetInt32()!=(Channels=="Mono (1)"?1:2))throw new System.IO.IOException("Ses kanal sayısı doğrulanamadı.");
            if(SampleRate!="Otomatik" && QueueProgress.Str(audio,"sample_rate")!=SampleRate)throw new System.IO.IOException("Ses örnekleme hızı doğrulanamadı.");
        }
    }
}
