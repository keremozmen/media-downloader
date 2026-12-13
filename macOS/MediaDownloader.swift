import SwiftUI
import AppKit
import Foundation
import Darwin

enum MediaError: LocalizedError {
    case message(String)
    var errorDescription: String? { switch self { case .message(let text): return text } }
}
enum Kind: String, CaseIterable { case audio = "Ses", video = "Video" }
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
    static let video = ["MP4","MKV","WEBM","MOV"]
    static let audioQuality = ["En iyi","320 kbps","256 kbps","192 kbps","128 kbps"]
    static let videoQuality = ["En iyi","2160p","1080p","720p","576p","480p","360p"]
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
            a += ["-f","bv*"+cap+"+ba/b"+cap,"--merge-output-format",f,"--recode-video",f]
        }
        return a + ["--",job.url]
    }
    static func spotify(_ job: Job, ffmpeg: String, report: URL) -> [String] {
        let format = job.format.lowercased()
        let bitrate = job.quality == "En iyi" || ["wav","flac"].contains(format) ? "auto" : job.quality.replacingOccurrences(of:" kbps",with:"k")
        return ["download",job.url,"--format",format,"--bitrate",bitrate,"--ffmpeg",ffmpeg,
                "--output","{artists} - {title}.{output-ext}","--overwrite","skip","--threads","6",
                "--simple-tui","--print-errors","--log-level","INFO","--lyrics",
                "--save-errors",report.appendingPathComponent("errors.txt").path,
                "--save-file",report.appendingPathComponent("results.spotdl").path,
                "--archive",report.appendingPathComponent("archive.txt").path]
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
    func add(_ links:String, kind:Kind, format:String, quality:String, playlist:Bool) {
        let urls = links.components(separatedBy:.newlines).map{$0.trimmingCharacters(in:.whitespacesAndNewlines)}.filter{!$0.isEmpty}
        guard !urls.isEmpty, urls.allSatisfy(Commands.validURL) else { status = "Her satıra geçerli bir HTTP(S) bağlantısı gir."; return }
        let added = urls.map { Job(url:$0,kind:kind,format:format,quality:quality,folder:folder,playlist:playlist) }
        guard !added.contains(where:{$0.spotify && $0.kind == .video}) else { status = "Spotify yalnızca ses formatlarını destekler."; return }
        jobs += added; UserDefaults.standard.set(folder,forKey:"folder"); status = "\(added.count) öğe eklendi."
    }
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
        busy=true;stopRequested=false
        Task {
            defer {busy=false;runner=nil;refresh()}
            for id in ids {
                if stopRequested {break}
                guard let i=jobs.firstIndex(where:{$0.id==id}) else {continue}
                let job=jobs[i]; jobs[i].status="İşleniyor";status="İşleniyor: "+job.url
                let report=FileManager.default.temporaryDirectory.appendingPathComponent("MediaDownloader-"+UUID().uuidString,isDirectory:true)
                do {
                    try FileManager.default.createDirectory(atPath:job.folder,withIntermediateDirectories:true)
                    try FileManager.default.createDirectory(at:report,withIntermediateDirectories:true)
                    defer {try? FileManager.default.removeItem(at:report)}
                    guard let ffmpeg=Tools.locate("ffmpeg"),Tools.locate("ffprobe") != nil else {throw MediaError.message("FFmpeg / FFprobe eksik.")}
                    let exe:String, args:[String]
                    if job.spotify {
                        guard let s=Tools.locate("spotdl") else {throw MediaError.message("spotDL eksik.")}
                        exe=s; args=Commands.spotify(job,ffmpeg:ffmpeg,report:report)
                    } else {
                        guard let yt=Tools.locate("yt-dlp"),let deno=Tools.locate("deno") else {throw MediaError.message("yt-dlp veya Deno eksik.")}
                        exe=yt; args=Commands.yt(job,ffmpeg:ffmpeg,deno:deno)
                    }
                    let r=Runner();runner=r
                    let code=try await r.run(exe,args,folder:job.folder) { line in
                        DispatchQueue.main.async {
                            self.append(line)
                            if let k=self.jobs.firstIndex(where:{$0.id==id}) {self.jobs[k].detail=String(line.suffix(500))}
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
                        jobs[i].status="Tamamlandı";jobs[i].detail="Motor başarılı çıkış bildirdi."
                    }
                } catch {
                    jobs[i].status=stopRequested ? "Durduruldu":"Hata"
                    jobs[i].detail=error.localizedDescription;append(jobs[i].detail)
                }
                try? FileManager.default.removeItem(at:report)
            }
            status=stopRequested ? "Durduruldu." : "Kuyruk bitti. Eksik veya hatalı öğeleri kontrol et."
        }
    }
}
@MainActor struct ContentView: View {
    @StateObject private var model=Model()
    @State private var links=""
    @State private var kind=Kind.audio
    @State private var format="MP3"
    @State private var quality="En iyi"
    @State private var playlist=true
    @State private var installConfirm=false
    var body: some View {
        VStack(alignment:.leading,spacing:14) {
            HStack {
                Image(systemName:"arrow.down.circle.fill").font(.system(size:36)).foregroundStyle(.blue)
                VStack(alignment:.leading) {
                    Text("Media Downloader").font(.title.bold())
                    Text("macOS · 1.1.0").foregroundStyle(.secondary)
                }
                Spacer()
                Text(model.missing.isEmpty ? "Motorlar hazır" : "Eksik: "+model.missing.joined(separator:", "))
                    .font(.caption).foregroundStyle(.secondary)
            }
            HStack {
                Button("Motorları kontrol et"){model.refresh()}
                Button("Motorları kur…"){installConfirm=true}.disabled(model.busy)
                Link("Homebrew",destination:URL(string:"https://brew.sh/")!)
                Link("GitHub",destination:URL(string:"https://github.com/keremozmen/media-downloader")!)
                Spacer()
            }.confirmationDialog("Homebrew ile yt-dlp, FFmpeg, Deno ve pipx; pipx ile spotDL kurulacak. İnternet ve disk alanı gerekir.",isPresented:$installConfirm,titleVisibility:.visible) {
                Button("Kurulumu başlat"){model.install()}
                Button("Vazgeç",role:.cancel){}
            }
            HSplitView {
                VStack(alignment:.leading,spacing:10) {
                    Text("Yeni indirme").font(.headline)
                    Text("Her satıra bir bağlantı").foregroundStyle(.secondary)
                    TextEditor(text:$links).font(.system(.body,design:.monospaced)).frame(minHeight:90)
                        .overlay(RoundedRectangle(cornerRadius:6).stroke(Color.secondary.opacity(0.3)))
                    Picker("Tür",selection:$kind){ForEach(Kind.allCases,id:\.self){Text($0.rawValue).tag($0)}}.pickerStyle(.segmented)
                        .onChange(of:kind){_ in format=kind == .audio ? "MP3":"MP4";quality="En iyi"}
                    Picker("Format",selection:$format){ForEach(kind == .audio ? Commands.audio:Commands.video,id:\.self){Text($0).tag($0)}}
                    Picker("Kalite",selection:$quality){ForEach(kind == .audio ? Commands.audioQuality:Commands.videoQuality,id:\.self){Text($0).tag($0)}}
                    Toggle("YouTube listesinin tamamı",isOn:$playlist)
                    HStack{Text(model.folder).lineLimit(2).truncationMode(.middle);Spacer();Button("Gözat"){model.chooseFolder()}}
                    Button("Kuyruğa ekle"){model.add(links,kind:kind,format:format,quality:quality,playlist:playlist)}.buttonStyle(.borderedProminent)
                    Text("Yalnızca indirme hakkın olan ve kaynağın izin verdiği içerikleri kullan.").font(.caption).foregroundStyle(.secondary)
                    Spacer()
                }.frame(minWidth:280).padding(10)
                VStack(alignment:.leading,spacing:10) {
                    HStack {
                        Text("Kuyruk").font(.headline);Spacer()
                        Button("Başlat"){model.start()}.buttonStyle(.borderedProminent).disabled(model.busy)
                        Button("Durdur"){model.stop()}.disabled(!model.busy)
                    }
                    List(model.jobs){job in
                        VStack(alignment:.leading,spacing:4){
                            Text(job.url).lineLimit(1)
                            Text(job.format+" · "+job.quality+" · "+job.status).font(.caption).foregroundStyle(.secondary)
                            if !job.detail.isEmpty {Text(job.detail).font(.caption2).lineLimit(2)}
                        }
                    }
                    HStack{
                        Button("Hatalıları kuyruğa al"){model.retry()}.disabled(model.busy)
                        Button("Tamamlananları temizle"){model.clearCompleted()}.disabled(model.busy)
                    }
                    HStack {
                        Text("Motor logu").font(.headline);Spacer()
                        Button("Kopyala"){NSPasteboard.general.clearContents();NSPasteboard.general.setString(model.log,forType:.string)}
                        Button("Temizle"){model.log=""}
                    }
                    ScrollView{Text(model.log).font(.system(.caption,design:.monospaced)).textSelection(.enabled).frame(maxWidth:.infinity,alignment:.leading)}
                        .frame(minHeight:110).background(Color(nsColor:.textBackgroundColor))
                }.frame(minWidth:360).padding(10)
            }
            HStack{if model.busy {ProgressView().controlSize(.small)};Text(model.status).font(.caption);Spacer();Button("Klasörü aç"){NSWorkspace.shared.open(URL(fileURLWithPath:model.folder,isDirectory:true))}}
        }.padding(18).frame(minWidth:830,minHeight:610)
    }
}
@main struct MediaDownloaderApp: App {
    init() {
        if CommandLine.arguments.contains("--self-test") {
            do {try Commands.smoke();print("PASS: URL validation, audio/video/Spotify arguments");Darwin.exit(0)}
            catch {fputs("FAIL: \(error)\n",stderr);Darwin.exit(1)}
        }
    }
    var body: some Scene { WindowGroup { ContentView() } }
}
