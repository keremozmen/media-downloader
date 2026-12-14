import SwiftUI
import AppKit
import Foundation
import Darwin

enum MediaError: LocalizedError {
    case message(String)
    var errorDescription: String? { switch self { case .message(let text): return text } }
}
enum Kind: String, CaseIterable { case audio = "Ses", video = "Video" }
func L(_ tr:String,_ en:String)->String {UserDefaults.standard.string(forKey:"language")=="en" ? en:tr}
func display(_ v:String)->String {
    let map=["Ses":"Audio","En iyi":"Best","Hazır":"Ready","Bekliyor":"Queued","İşleniyor":"Processing","Tamamlandı":"Completed","Hata":"Error","Eksik":"Incomplete","Durduruldu":"Stopped"]
    return L(v,map[v] ?? v)
}
enum Naming:String,CaseIterable {
    case artistTitle,titleArtist,titleOnly,sourceTitle
    var label:String {switch self {
    case .artistTitle:return L("Sanatçı - Şarkı","Artist - Title")
    case .titleArtist:return L("Şarkı - Sanatçı","Title - Artist")
    case .titleOnly:return L("Yalnızca şarkı adı","Title only")
    case .sourceTitle:return L("Orijinal başlık","Original title")
    }}
}
struct Song:Identifiable {
    let id:String,title:String,channel:String,duration:Double
    var url:String {"https://www.youtube.com/watch?v="+id}
    var thumbnail:URL? {URL(string:"https://i.ytimg.com/vi/"+id+"/mqdefault.jpg")}
}
struct VideoOptions {
    var encode=false,codec="libx264",fps="Source",bitrate="Auto",profile="Auto",level="Auto",pixel="yuv420p",audio="aac",audioBitrate="128",rate="48000",channels="2"
    var arguments:[String] {
        var a=["-c:v",codec,"-pix_fmt",pixel,"-c:a",audio]
        if fps != "Source"{a += ["-r",fps]}
        if bitrate != "Auto"{a += ["-b:v",bitrate+"k"]}
        if codec=="libx264" {
            if profile != "Auto"{a += ["-profile:v",profile]}
            if level != "Auto"{a += ["-level:v",level]}
        }
        if !["pcm_s16le","flac"].contains(audio){a += ["-b:a",audioBitrate+"k"]}
        if rate != "Auto"{a += ["-ar",rate]}
        if channels != "Source"{a += ["-ac",channels]}
        return a
    }
}
struct Job: Identifiable {
    let id = UUID()
    let url: String
    let kind: Kind
    let format: String
    let quality: String
    let folder: String
    let playlist: Bool
    var status = "Bekliyor"
    var detail = ""
    var title=""
    var progress:Double?=nil
    var naming:Naming = .artistTitle
    var hint:Song?=nil
    var video=VideoOptions()
    var spotify: Bool {
        guard let host = URL(string: url)?.host?.lowercased() else { return false }
        return host == "open.spotify.com" || host == "spotify.link"
    }
}
enum Tools {
    static let home = FileManager.default.homeDirectoryForCurrentUser.path
    static let bins = ["/opt/homebrew/bin","/usr/local/bin",home+"/.local/bin","/usr/bin","/bin","/usr/sbin","/sbin"]
    static func locate(_ name: String) -> String? {
        for folder in bins {
            let path = folder + "/" + name
            if FileManager.default.isExecutableFile(atPath: path) { return path }
        }
        return nil
    }
    static var missing: [String] { ["yt-dlp","ffmpeg","ffprobe","deno","spotdl"].filter { locate($0) == nil } }
    static var environment: [String:String] {
        var env = ProcessInfo.processInfo.environment
        env["PATH"] = bins.joined(separator: ":") + ":" + (env["PATH"] ?? "")
        env["PYTHONUTF8"] = "1"; env["NO_COLOR"] = "1"; env["TERM"] = "dumb"
        return env
    }
}
enum Commands {
    static let audio = ["MP3","M4A","OPUS","FLAC","WAV"]
    static let video = ["MP4","MKV","WEBM","MOV","AVI","MPG"]
    static let audioQuality = ["En iyi","320 kbps","256 kbps","192 kbps","128 kbps"]
    static let videoQuality = ["En iyi","4320p","2160p","1440p","1080p","720p","576p","480p","360p","240p","144p"]
    static func validURL(_ text: String) -> Bool {
        guard let url = URL(string: text), let scheme = url.scheme?.lowercased(),
              ["http","https"].contains(scheme), let host = url.host, !host.isEmpty,
              url.user == nil, url.password == nil else { return false }
        return !text.contains("|") && !text.contains("\n")
    }
    static func yt(_ job: Job, ffmpeg: String, deno: String) -> [String] {
        let f = job.format.lowercased()
        var a = ["--ignore-config","--newline","--no-colors","--no-overwrites","--windows-filenames",
                 "--ffmpeg-location",ffmpeg,"--js-runtimes","deno:"+deno,
                 "--paths",job.folder,"-o","%(title).180B.%(ext)s","--no-simulate","--progress",
                 job.playlist ? "--yes-playlist":"--no-playlist"]
        if job.kind == .audio {
            a += ["-f","bestaudio/best","-x","--audio-format",f,"--embed-metadata"]
            if !["wav","flac"].contains(f) { a += ["--audio-quality",job.quality == "En iyi" ? "0":job.quality.replacingOccurrences(of:" kbps",with:"K")] }
        } else {
            let cap = job.quality == "En iyi" ? "" : "[height<="+String(job.quality.dropLast())+"]"
            a += ["-f","bv*"+cap+"+ba/b"+cap,"--merge-output-format",job.video.encode ? "mkv":(["avi","mpg"].contains(f) ? "mkv":f)]
            if !job.video.encode {a += ["--recode-video",f=="mpg" ? "mpeg":f]}
        }
        return a + ["--",job.url]
    }
    static func spotify(_ job: Job, ffmpeg: String, report: URL) -> [String] {
        let format = job.format.lowercased()
        let bitrate = job.quality == "En iyi" || ["wav","flac"].contains(format) ? "auto" : job.quality.replacingOccurrences(of:" kbps",with:"k")
        return ["download",job.url,"--format",format,"--bitrate",bitrate,"--ffmpeg",ffmpeg,
                "--output",spotifyName(job.naming),"--overwrite","skip","--threads","6",
                "--simple-tui","--print-errors","--log-level","INFO","--lyrics",
                "--save-errors",report.appendingPathComponent("errors.txt").path,
                "--save-file",report.appendingPathComponent("results.spotdl").path,
                "--archive",report.appendingPathComponent("archive.txt").path]
    }
    static func spotifyName(_ n:Naming)->String {
        switch n {case .artistTitle,.sourceTitle:return "{artists} - {title}.{output-ext}"
        case .titleArtist:return "{title} - {artists}.{output-ext}"
        case .titleOnly:return "{title}.{output-ext}"}
    }
    static func smoke() throws {
        let j = Job(url:"https://example.com/media",kind:.audio,format:"MP3",quality:"320 kbps",folder:"/tmp/A B",playlist:false)
        let a = yt(j,ffmpeg:"/opt/homebrew/bin/ffmpeg",deno:"/opt/homebrew/bin/deno")
        guard validURL(j.url), !validURL("file:///tmp/test"), !validURL("https://user:pass@example.com"),
              !validURL("https://example.com/a|b"), a.contains("320K"), a.contains("bestaudio/best"),
              a.suffix(2).first == "--", a.last == j.url, a.contains("/tmp/A B") else { throw MediaError.message("audio arguments") }
        let v = Job(url:j.url,kind:.video,format:"MP4",quality:"720p",folder:j.folder,playlist:true)
        guard yt(v,ffmpeg:"ffmpeg",deno:"deno").contains("bv*[height<=720]+ba/b[height<=720]") else { throw MediaError.message("video arguments") }
        let s = Job(url:"https://open.spotify.com/track/example",kind:.audio,format:"MP3",quality:"En iyi",folder:j.folder,playlist:false)
        let args = spotify(s,ffmpeg:"ffmpeg",report:URL(fileURLWithPath:"/tmp/report"))
        guard s.spotify, args.contains("{artists} - {title}.{output-ext}"), args.contains("--save-errors"), args.contains("--archive") else { throw MediaError.message("Spotify arguments") }
    }
}
final class Runner: @unchecked Sendable {
    private let lock = NSLock()
    private var process: Process?
    private var stopped = false
    func cancel() {
        lock.lock(); stopped = true; let p = process; lock.unlock()
        if let p = p, p.isRunning {
            p.interrupt()
            DispatchQueue.global().asyncAfter(deadline:.now()+3) { if p.isRunning { p.terminate() } }
        }
    }
    func run(_ executable: String, _ arguments: [String], folder: String,
             output: @escaping (String)->Void) async throws -> Int32 {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Int32,Error>) in
            DispatchQueue.global(qos:.userInitiated).async {
                let p = Process(), pipe = Pipe()
                p.executableURL = URL(fileURLWithPath:executable); p.arguments = arguments
                p.environment = Tools.environment; p.currentDirectoryURL = URL(fileURLWithPath:folder,isDirectory:true)
                p.standardOutput = pipe; p.standardError = pipe; p.standardInput = FileHandle.nullDevice
                self.lock.lock(); self.process = p
                if self.stopped { self.process = nil; self.lock.unlock(); continuation.resume(throwing:CancellationError()); return }
                do { try p.run(); self.lock.unlock() }
                catch { self.process = nil; self.lock.unlock(); continuation.resume(throwing:error); return }
                var pending = Data()
                while true {
                    let chunk = pipe.fileHandleForReading.availableData
                    if chunk.isEmpty { break }
                    pending.append(chunk)
                    while let i = pending.firstIndex(of:10) {
                        let line = String(decoding:pending[..<i],as:UTF8.self)
                        pending.removeSubrange(...i); output(line)
                    }
                    if pending.count > 65536 { output(String(decoding:pending,as:UTF8.self)); pending.removeAll() }
                }
                if !pending.isEmpty { output(String(decoding:pending,as:UTF8.self)) }
                p.waitUntilExit()
                self.lock.lock(); self.process = nil; let stopped = self.stopped; self.lock.unlock()
                if stopped { continuation.resume(throwing:CancellationError()) }
                else { continuation.resume(returning:p.terminationStatus) }
            }
        }
    }
}
@MainActor final class Model: ObservableObject {
    @Published var jobs: [Job] = []
    @Published var log = ""
    @Published var status = "Hazır"
    @Published var missing = Tools.missing
    @Published var busy = false
    @Published var downloading=false
    @Published var results:[Song]=[]
    @Published var searchVisible=false
    @Published var currentProgress:Double?=nil
    @Published var currentTitle=""
    @Published var folder = UserDefaults.standard.string(forKey:"folder") ?? Tools.home+"/Downloads"
    private var runner: Runner?
    private var stopRequested = false
    func refresh() { missing = Tools.missing }
    func chooseFolder() {
        let panel = NSOpenPanel(); panel.canChooseDirectories = true; panel.canChooseFiles = false
        panel.allowsMultipleSelection = false; panel.canCreateDirectories = true
        panel.directoryURL = URL(fileURLWithPath:folder)
        if panel.runModal() == .OK, let url = panel.url {
            folder = url.path; UserDefaults.standard.set(folder,forKey:"folder")
        }
    }
    func add(_ links:String, kind:Kind, format:String, quality:String, playlist:Bool,naming:Naming = .artistTitle,video:VideoOptions = VideoOptions()) {
        let urls = links.components(separatedBy:.newlines).map{$0.trimmingCharacters(in:.whitespacesAndNewlines)}.filter{!$0.isEmpty}
        guard !urls.isEmpty, urls.allSatisfy(Commands.validURL) else { status = "Her satıra geçerli bir HTTP(S) bağlantısı gir."; return }
        let added = urls.map { url -> Job in
            var j=Job(url:url,kind:kind,format:format,quality:quality,folder:folder,playlist:playlist)
            j.naming=naming;j.video=video;return j
        }
        guard !added.contains(where:{$0.spotify && $0.kind == .video}) else { status = "Spotify yalnızca ses formatlarını destekler."; return }
        jobs += added; UserDefaults.standard.set(folder,forKey:"folder"); status = "Hazır"
    }
    func search(_ query:String) {
        guard !busy,query.trimmingCharacters(in:.whitespacesAndNewlines).count>=2,query.count<=200,
              let yt=Tools.locate("yt-dlp"),let deno=Tools.locate("deno") else {status=L("Arama için motorları kontrol et.","Check engines before searching.");return}
        busy=true;stopRequested=false;results=[];status=L("Aranıyor…","Searching…")
        Task {
            defer{busy=false;runner=nil}
            do {
                let r=Runner();runner=r
                let output=try await Catalog.capture(r,yt,["--ignore-config","--no-colors","--flat-playlist","--skip-download","--dump-single-json","--socket-timeout","15","--retries","1","--js-runtimes","deno:"+deno,"--","ytsearch15:"+query],folder:Tools.home)
                let root=try Catalog.json(output) as? [String:Any] ?? [:]
                var seen=Set<String>()
                results=(root["entries"] as? [[String:Any]] ?? []).compactMap { entry in
                    guard let id=entry["id"] as? String,id.range(of:"^[A-Za-z0-9_-]{11}$",options:.regularExpression) != nil,
                          let title=entry["title"] as? String,seen.insert(id).inserted else{return nil}
                    return Song(id:id,title:title,channel:entry["channel"] as? String ?? entry["uploader"] as? String ?? "",duration:entry["duration"] as? Double ?? 0)
                }
                searchVisible=true;status=results.isEmpty ? L("Sonuç yok.","No results."):"Hazır"
            }catch{status=error.localizedDescription}
        }
    }
    func addSongs(_ selected:Set<String>,format:String,quality:String,naming:Naming) {
        for song in results where selected.contains(song.id) {
            if jobs.contains(where:{$0.url==song.url && $0.format==format && $0.quality==quality && $0.folder==folder && $0.naming==naming}){continue}
            var j=Job(url:song.url,kind:.audio,format:format,quality:quality,folder:folder,playlist:false)
            j.naming=naming;j.hint=song;j.title=song.title;jobs.append(j)
        }
        searchVisible=false;status="Hazır"
    }
    func remove(_ selected:Set<UUID>){if !busy{jobs.removeAll{selected.contains($0.id)}}}
    func append(_ line:String) {
        log += line + "\n"
        if log.count > 200000 { log = String(log.suffix(150000)) }
    }
    func stop() { stopRequested = true; runner?.cancel(); status = "Durduruluyor…" }
    func clearCompleted() { if !busy { jobs.removeAll{$0.status == "Tamamlandı"} } }
    func retry() { if !busy { for i in jobs.indices where ["Hata","Durduruldu","Eksik"].contains(jobs[i].status) {jobs[i].status="Bekliyor";jobs[i].detail=""} } }
    func install() {
        guard !busy else { return }
        guard let brew = Tools.locate("brew") else { status = "Önce brew.sh üzerinden Homebrew kur."; return }
        busy = true; stopRequested = false; status = "Motorlar kuruluyor…"
        Task {
            defer { busy=false;runner=nil;refresh() }
            do {
                let r=Runner(); runner=r
                let code=try await r.run(brew,["install","yt-dlp","ffmpeg","deno","pipx"],folder:Tools.home) { line in
                    DispatchQueue.main.async { self.append(line) }
                }
                guard code==0 else { throw MediaError.message("Homebrew kurulumu başarısız: \(code)") }
                if !stopRequested && Tools.locate("spotdl")==nil {
                    guard let pipx=Tools.locate("pipx") else {throw MediaError.message("pipx bulunamadı.")}
                    let r2=Runner(); runner=r2
                    let c=try await r2.run(pipx,["install","spotdl"],folder:Tools.home) { line in DispatchQueue.main.async {self.append(line)} }
                    guard c==0 else {throw MediaError.message("spotDL kurulamadı: \(c)")}
                }
                status=Tools.missing.isEmpty ? "Motorlar hazır." : "Eksik motor: "+Tools.missing.joined(separator:", ")
            } catch {status=stopRequested ? "Kurulum durduruldu." : error.localizedDescription}
        }
    }
    func start() {
        guard !busy else { return }
        let ids=jobs.filter{$0.status=="Bekliyor"}.map(\.id)
        guard !ids.isEmpty else {status="Bekleyen öğe yok.";return}
        busy=true;downloading=true;stopRequested=false
        Task {
            defer {busy=false;downloading=false;runner=nil;currentTitle="";currentProgress=nil;refresh()}
            for id in ids {
                if stopRequested {break}
                guard let i=jobs.firstIndex(where:{$0.id==id}) else {continue}
                let job=jobs[i]; jobs[i].status="İşleniyor";status="İşleniyor"
                currentTitle=job.title.isEmpty ? job.url:job.title;currentProgress=nil
                let report=FileManager.default.temporaryDirectory.appendingPathComponent("MediaDownloader-"+UUID().uuidString,isDirectory:true)
                do {
                    try FileManager.default.createDirectory(atPath:job.folder,withIntermediateDirectories:true)
                    try FileManager.default.createDirectory(at:report,withIntermediateDirectories:true)
                    var completed=false
                    defer {if completed{try? FileManager.default.removeItem(at:report)}}
                    guard let ffmpeg=Tools.locate("ffmpeg"),Tools.locate("ffprobe") != nil else {throw MediaError.message("FFmpeg / FFprobe eksik.")}
                    let exe:String, args:[String]
                    if job.spotify {
                        guard let s=Tools.locate("spotdl") else {throw MediaError.message("spotDL eksik.")}
                        exe=s; args=Commands.spotify(job,ffmpeg:ffmpeg,report:report)
                    } else {
                        guard let yt=Tools.locate("yt-dlp"),let deno=Tools.locate("deno") else {throw MediaError.message("yt-dlp veya Deno eksik.")}
                        var staged=Job(url:job.url,kind:job.kind,format:job.format,quality:job.quality,folder:report.path,playlist:job.playlist)
                        staged.video=job.video;staged.hint=job.hint;staged.naming=job.naming
                        exe=yt; args=Commands.yt(staged,ffmpeg:ffmpeg,deno:deno)
                    }
                    let r=Runner();runner=r
                    let code=try await r.run(exe,args,folder:job.folder) { line in
                        DispatchQueue.main.async {
                            self.append(line)
                            if let k=self.jobs.firstIndex(where:{$0.id==id}) {
                                if let match=line.range(of:"[0-9]+(?:\\.[0-9]+)?%",options:.regularExpression),line.contains("[download]"),
                                    let p=Double(line[match].dropLast()){
                                    self.jobs[k].progress=p/100;self.currentProgress=p/100
                                }
                                self.jobs[k].detail=String(line.suffix(500))
                            }
                        }
                    }
                    if job.spotify {
                        let errors=(try? String(contentsOf:report.appendingPathComponent("errors.txt"),encoding:.utf8)) ?? ""
                        let results=report.appendingPathComponent("results.spotdl")
                        let archive=report.appendingPathComponent("archive.txt")
                        let count=((try? String(contentsOf:archive,encoding:.utf8)) ?? "").split(whereSeparator:\.isNewline).count
                        if !errors.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty {
                            jobs[i].status="Eksik";jobs[i].detail="\(count) motor başarı kaydı; hata raporu logda.";append(errors)
                        } else if code != 0 || !FileManager.default.fileExists(atPath:results.path) || count==0 {
                            throw MediaError.message("spotDL doğrulanabilir sonuç bildirmedi (kod \(code)).")
                        } else {jobs[i].status="Tamamlandı";jobs[i].detail="\(count) motor başarı kaydı."}
                    } else {
                        guard code==0 else {throw MediaError.message("Motor hata kodu: \(code). Logu incele.")}
                        let outputs=try FileManager.default.contentsOfDirectory(at:report,includingPropertiesForKeys:[.isRegularFileKey]).filter{Catalog.extensions.contains($0.pathExtension.lowercased())}
                        guard !outputs.isEmpty else {throw MediaError.message("No output file")}
                        for input in outputs {
                            if stopRequested {throw CancellationError()}
                            let finished:URL
                            if job.kind == .audio {
                                finished=try await Catalog.tag(input,job:job,stage:report,runner:r,ffmpeg:ffmpeg,log:{self.append($0)})
                            }else if job.video.encode {
                                let target=report.appendingPathComponent(UUID().uuidString+"."+job.format.lowercased())
                                _ = try await Catalog.capture(r,ffmpeg,["-hide_banner","-nostdin","-v","error","-n","-i",input.path,"-map","0:v:0","-map","0:a:0?"]+job.video.arguments+[target.path],folder:report.path)
                                finished=target
                            }else{finished=input}
                            let name=job.kind == .video ? input.deletingPathExtension().lastPathComponent+"."+finished.pathExtension:finished.lastPathComponent
                            try Catalog.publish(finished,folder:job.folder,name:name)
                        }
                        jobs[i].status="Tamamlandı";jobs[i].detail=""
                    }
                    completed=jobs[i].status=="Tamamlandı"
                    if completed{jobs[i].progress=1;currentProgress=1}
                } catch {
                    jobs[i].status=stopRequested ? "Durduruldu":"Hata"
                    jobs[i].detail=error.localizedDescription;append(jobs[i].detail)
                }
                if jobs[i].status != "Tamamlandı" {append("Work files: "+report.path)}
            }
            status=stopRequested ? L("Durduruldu.","Stopped.") : L("Kuyruk bitti.","Queue finished.")
        }
    }
}
struct GlassPanel:ViewModifier {
    @ViewBuilder func body(content:Content)->some View {
        if #available(macOS 26.0,*) {content.glassEffect(.regular,in:.rect(cornerRadius:14))}
        else {content.background(.regularMaterial,in:RoundedRectangle(cornerRadius:14))}
    }
}
@MainActor struct ContentView:View {
    @StateObject private var model=Model()
    @AppStorage("language") private var language=""
    @AppStorage("theme") private var theme="system"
    @AppStorage("naming") private var naming=Naming.artistTitle
    @State private var links=""
    @State private var query=""
    @State private var kind=Kind.audio
    @State private var format="MP3"
    @State private var quality="En iyi"
    @State private var playlist=true
    @State private var installConfirm=false
    @State private var logOpen=false
    @State private var selected=Set<String>()
    @State private var queueSelection=Set<UUID>()
    @State private var video=VideoOptions()
    @State private var preset=0
    @State private var arrowY:CGFloat = -3
    @Environment(\.accessibilityReduceMotion) var reduceMotion
    var scheme:ColorScheme?{theme=="light" ? .light:theme=="dark" ? .dark:nil}
    var body:some View {
        Group {
            if language.isEmpty {
                VStack(spacing:16) {
                    Image(systemName:"arrow.down.circle.fill").font(.system(size:52))
                    Text("Media Downloader").font(.largeTitle.bold())
                    Text("Choose language / Dil seçin").font(.headline)
                    Button("Türkçe"){language="tr"}.buttonStyle(.borderedProminent)
                    Button("English"){language="en"}.buttonStyle(.borderedProminent)
                }.padding(40)
            }else{main}
        }.preferredColorScheme(scheme).frame(minWidth:830,minHeight:610)
    }
    var main:some View {
        VStack(alignment:.leading,spacing:12) {
            HStack {
                Image(systemName:"arrow.down.circle.fill").font(.system(size:32)).foregroundStyle(.blue)
                VStack(alignment:.leading) {
                    Text("Media Downloader").font(.title2.bold())
                    Text(L("Kerem Özmen tarafından geliştirildi","Developed by Kerem Özmen")+" · v2.0.1").font(.caption).foregroundStyle(.secondary)
                }
                if model.downloading {
                    HStack {
                        Image(systemName:"arrow.down").offset(y:reduceMotion ? 0:arrowY)
                            .onAppear{if !reduceMotion{withAnimation(.easeInOut(duration:0.4).repeatForever(autoreverses:true)){arrowY=3}}}
                            .onDisappear{arrowY = -3}
                        VStack(alignment:.leading){Text(model.currentTitle).font(.caption).lineLimit(1)
                            if let p=model.currentProgress{ProgressView(value:p)}else{ProgressView().controlSize(.small)}
                        }.frame(width:140)
                    }.padding(8).modifier(GlassPanel())
                }
                Spacer()
                Picker("",selection:$language){Text("Türkçe").tag("tr");Text("English").tag("en")}.labelsHidden().frame(width:95)
                Picker("",selection:$theme){Text(L("Sistem","System")).tag("system");Text(L("Açık","Light")).tag("light");Text(L("Koyu","Dark")).tag("dark")}.labelsHidden().frame(width:100)
            }
            searchPanel
            HSplitView {
                ScrollView {
                    VStack(alignment:.leading,spacing:10) {
                        Text(L("Yeni indirme","New download")).font(.headline)
                        TextEditor(text:$links).font(.system(.body,design:.monospaced)).frame(height:95)
                        HStack{Button(L("Panodan yapıştır","Paste")){if let p=NSPasteboard.general.string(forType:.string){links += (links.isEmpty ? "":"\n")+p}}
                            Button(L("Temizle","Clear")){links=""}}
                        Picker(L("Tür","Type"),selection:$kind){ForEach(Kind.allCases,id:\.self){Text(display($0.rawValue)).tag($0)}}.pickerStyle(.segmented)
                            .onChange(of:kind){_ in format=kind == .audio ? "MP3":"MP4";quality="En iyi"}
                        Picker(L("Format","Format"),selection:$format){ForEach(kind == .audio ? Commands.audio:Commands.video,id:\.self){Text($0).tag($0)}}
                            .onChange(of:format){_ in if ["WAV","FLAC"].contains(format){quality="En iyi"}}
                        Picker(L("Kalite","Quality"),selection:$quality){ForEach(kind == .video ? Commands.videoQuality:(["WAV","FLAC"].contains(format) ? ["En iyi"]:Commands.audioQuality),id:\.self){Text(display($0)).tag($0)}}
                        if kind == .audio {Picker(L("Dosya adı","Filename"),selection:$naming){ForEach(Naming.allCases,id:\.self){Text($0.label).tag($0)}}}
                        else {videoSettings}
                        Toggle(L("YouTube listesinin tamamı","Entire YouTube playlist"),isOn:$playlist)
                        HStack{Text(model.folder).lineLimit(2).truncationMode(.middle);Spacer();Button(L("Gözat","Browse")){model.chooseFolder()}}
                        Button(L("Kuyruğa ekle","Add to queue")){model.add(links,kind:kind,format:format,quality:quality,playlist:playlist,naming:naming,video:video)}.buttonStyle(.borderedProminent).disabled(model.busy)
                    }.padding(12)
                }.frame(minWidth:280)
                queuePanel.frame(minWidth:360).padding(12)
            }
            HStack {
                Text(display(model.status)).font(.caption).lineLimit(1);Spacer()
                Button(L("Klasörü aç","Open folder")){NSWorkspace.shared.open(URL(fileURLWithPath:model.folder,isDirectory:true))}
                Button(L("Motorları kur / güncelle","Install engines")){installConfirm=true}.disabled(model.busy)
            }.confirmationDialog(L("Homebrew ile motorları kur?","Install engines with Homebrew?"),isPresented:$installConfirm){
                Button(L("Başlat","Start")){model.install()}
                Button(L("Vazgeç","Cancel"),role:.cancel){}
            }
        }.padding(18)
    }
    var searchPanel:some View {
        VStack(alignment:.leading,spacing:8) {
            HStack{
                TextField(L("Şarkı veya sanatçı adı","Song or artist"),text:$query).onSubmit{model.search(query)}
                Button(L("Ara","Search")){selected=[];model.search(query)}.disabled(model.busy)
                if !model.results.isEmpty{Button(model.searchVisible ? L("Gizle","Hide"):L("Sonuçlar","Results")){model.searchVisible.toggle()}}
            }
            if model.searchVisible {
                ScrollView {
                    LazyVStack(alignment:.leading,spacing:5) {
                        ForEach(model.results){song in
                            HStack {
                                Toggle("",isOn:Binding(get:{selected.contains(song.id)},set:{if $0{selected.insert(song.id)}else{selected.remove(song.id)}})).labelsHidden()
                                AsyncImage(url:song.thumbnail){image in image.resizable().scaledToFill()} placeholder:{Image(systemName:"music.note")}.frame(width:64,height:40).clipped()
                                VStack(alignment:.leading){Text(song.title).lineLimit(1);Text(song.channel).font(.caption).foregroundStyle(.secondary)}
                                Spacer()
                                Text(song.duration>0 ? "\(Int(song.duration)/60):\(String(format:"%02d",Int(song.duration)%60))":"").font(.caption)
                            }.padding(3)
                        }
                    }
                }.frame(maxHeight:190)
                HStack {
                    Button(L("Tümünü seç","Select all")){selected=Set(model.results.map(\.id))}
                    Button(L("Seçimi temizle","Clear selection")){selected=[]}
                    Spacer()
                    Button(L("Seçilenleri kuyruğa ekle","Add selected to queue")){
                        model.addSongs(selected,format:kind == .audio ? format:"MP3",quality:kind == .audio ? quality:"En iyi",naming:naming);selected=[]
                    }.buttonStyle(.borderedProminent).disabled(selected.isEmpty||model.busy)
                }
            }
        }.padding(12).modifier(GlassPanel())
    }
    var queuePanel:some View {
        VStack(alignment:.leading,spacing:8) {
            Text(L("İndirme kuyruğu","Download queue")).font(.headline)
            List(selection:$queueSelection){ForEach(model.jobs){job in
                VStack(alignment:.leading,spacing:4){
                    HStack {Text(job.title.isEmpty ? job.url:job.title).lineLimit(1);Spacer();Text(display(job.status)).font(.caption)}
                    Text(job.format).font(.caption).foregroundStyle(.secondary)
                    if let p=job.progress{ProgressView(value:p)}else if job.status=="İşleniyor"{ProgressView().controlSize(.small)}
                    if ["Hata","Eksik"].contains(job.status){Text(job.detail).font(.caption).lineLimit(2)}
                }.tag(job.id)
            }}
            HStack{Button(L("Seçileni kaldır","Remove selected")){model.remove(queueSelection)}.disabled(model.busy)
                Button(L("Tamamlananları temizle","Clear completed")){model.clearCompleted()}.disabled(model.busy)
                Button(L("Tekrar dene","Retry")){model.retry()}.disabled(model.busy)}
            HStack{Button(L("İndirmeyi başlat","Start downloads")){model.start()}.buttonStyle(.borderedProminent).disabled(model.busy)
                Button(L("Durdur","Stop")){model.stop()}.disabled(!model.busy)}
            DisclosureGroup(L("İşlem günlüğü","Activity log"),isExpanded:$logOpen){
                HStack{Button(L("Kopyala","Copy")){NSPasteboard.general.clearContents();NSPasteboard.general.setString(model.log,forType:.string)};Button(L("Temizle","Clear")){model.log=""}}
                ScrollView{Text(model.log).font(.system(.caption,design:.monospaced)).textSelection(.enabled).frame(maxWidth:.infinity,alignment:.leading)}.frame(height:120)
            }
        }
    }
    func choice(_ label:String,_ binding:Binding<String>,_ options:[String])->some View {
        Picker(label,selection:binding){ForEach(options,id:\.self){Text($0).tag($0)}}
    }
    var videoSettings:some View {
        VStack(alignment:.leading,spacing:8){
            Picker(L("Video profili","Video preset"),selection:$preset){
                Text(L("Özel","Custom")).tag(0)
                Text("TV · MP4 720p / 30 FPS").tag(1)
                Text("TV · MP4 720p / 25 FPS").tag(2)
                Text("TV · MP4 1080p / 30 FPS").tag(3)
                Text("TV · AVI / Xvid 480p").tag(4)
                Text("TV · MPEG-2 576p / 25 FPS").tag(5)
            }.onChange(of:preset){p in
                guard p>0 else{return};video=VideoOptions();video.encode=true
                format=p==4 ? "AVI":p==5 ? "MPG":"MP4";quality=p==3 ? "1080p":p==4 ? "480p":p==5 ? "576p":"720p"
                video.fps=[2,4,5].contains(p) ? "25":"30";video.codec=p==4 ? "mpeg4":p==5 ? "mpeg2video":"libx264"
                video.bitrate=p==3 ? "5000":p==4 ? "1500":p==5 ? "4000":"2500";video.profile=p==3 ? "main":"baseline";video.level=p==3 ? "4.0":"3.1";video.audio=p==4 ? "libmp3lame":p==5 ? "mp2":"aac"
            }
            Toggle(L("Yeniden kodla","Re-encode"),isOn:$video.encode)
            if video.encode {
                choice("Video codec",$video.codec,["libx264","libx265","libvpx-vp9","libaom-av1","mpeg4","mpeg2video"])
                choice("FPS",$video.fps,["Source","23.976","24","25","29.97","30","50","60"])
                choice("Video kbps",$video.bitrate,["Auto","1500","2500","4000","5000","8000","12000"])
                if video.codec=="libx264"{
                    choice("H.264 profile",$video.profile,["Auto","baseline","main","high"])
                    choice("H.264 level",$video.level,["Auto","3.0","3.1","4.0","4.1","5.1"])
                }
                choice(L("Piksel formatı","Pixel format"),$video.pixel,["yuv420p","yuv420p10le"])
                choice(L("Ses codec","Audio codec"),$video.audio,["aac","libmp3lame","mp2","libopus","flac","pcm_s16le"])
                choice(L("Ses kbps","Audio kbps"),$video.audioBitrate,["96","128","192","256","320"])
                choice(L("Örnekleme","Sample rate"),$video.rate,["Auto","32000","44100","48000"])
                choice(L("Kanallar","Channels"),$video.channels,["Source","1","2"])
            }
        }
    }
}
@main struct MediaDownloaderApp:App {
    init(){
        if CommandLine.arguments.contains("--self-test"){
            do {
                try Commands.smoke()
                let pair=Catalog.identity("Artist: Track (Official Audio)","Artist")
                guard pair.0=="Artist",pair.1=="Track",Catalog.query(pair.0,pair.1)=="Artist - Track",
                    Catalog.unmaster("Track - Remastered 2021")=="Track",Catalog.clean("Track (Live)")=="Track (Live)" else{throw MediaError.message("Metadata test")}
                print("PASS: media arguments and catalog normalization");Darwin.exit(0)
            }catch{fputs("FAIL: \(error)\n",stderr);Darwin.exit(1)}
        }
    }
    var body:some Scene{WindowGroup{ContentView()}}
}
