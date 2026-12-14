import Foundation

final class Captured: @unchecked Sendable {
    private let lock=NSLock()
    private var lines=[String]()
    func add(_ s:String){lock.lock();lines.append(s);lock.unlock()}
    var text:String {lock.lock();defer{lock.unlock()};return lines.joined(separator:"\n")}
}
enum Catalog {
    static let extensions:Set<String>=["mp3","m4a","opus","flac","wav","mp4","mkv","webm","mov","avi","mpg","mpeg"]
    static func capture(_ runner:Runner,_ executable:String,_ args:[String],folder:String) async throws -> String {
        let buffer=Captured()
        let code=try await runner.run(executable,args,folder:folder){buffer.add($0)}
        guard code==0 else {throw MediaError.message("Engine exit \(code): "+String(buffer.text.suffix(500)))}
        return buffer.text
    }
    static func json(_ text:String)throws->Any {
        if let obj=try? JSONSerialization.jsonObject(with:Data(text.utf8)){return obj}
        for line in text.components(separatedBy:.newlines).reversed() where line.hasPrefix("{"){
            if let obj=try? JSONSerialization.jsonObject(with:Data(line.utf8)){return obj}
        }
        throw MediaError.message("Invalid engine JSON")
    }
    static func norm(_ s:String)->String{s.folding(options:[.caseInsensitive,.widthInsensitive],locale:Locale(identifier:"en_US_POSIX")).replacingOccurrences(of:"[^\\p{L}\\p{N}]+",with:" ",options:.regularExpression).trimmingCharacters(in:.whitespaces)}
    static func clean(_ s:String)->String {
        let label="(?i)\\s*(?:\\(\\s*(?:official\\s+)?(?:music\\s+video|audio|video|lyrics?|visuali[sz]er)\\s*\\)|\\[\\s*(?:official\\s+)?(?:music\\s+video|audio|video|lyrics?|visuali[sz]er)\\s*\\])\\s*$"
        var value=s
        for _ in 0..<4{value=value.replacingOccurrences(of:label,with:"",options:.regularExpression)}
        return value.trimmingCharacters(in:.whitespacesAndNewlines)
    }
    static func unmaster(_ s:String)->String {
        s.replacingOccurrences(of:"(?i)\\s*(?:[-–—]\\s*|\\(|\\[)(?:(?:19|20)\\d{2}\\s+)?remaster(?:ed)?(?:\\s+(?:19|20)\\d{2})?[)\\]]?\\s*$",with:"",options:.regularExpression).trimmingCharacters(in:.whitespaces)
    }
    static func identity(_ title:String,_ artist:String)->(String,String) {
        var a=artist.replacingOccurrences(of:"(?i)\\s+-\\s+Topic$",with:"",options:.regularExpression)
        var t=clean(title)
        if a.isEmpty,let r=t.range(of:" - "){a=String(t[..<r.lowerBound]);t=String(t[r.upperBound...])}
        if !a.isEmpty {
            let pattern="(?i)^"+NSRegularExpression.escapedPattern(for:a)+"(?:\\s*[:：]\\s*|\\s+[-–—]\\s+|\\s+)"
            let stripped=t.replacingOccurrences(of:pattern,with:"",options:.regularExpression)
            if !stripped.isEmpty {t=stripped}
        }
        return(a,t)
    }
    static func query(_ a:String,_ t:String)->String? {
        let q=a+" - "+t
        guard !a.isEmpty,!t.isEmpty,q.count<=350,!q.hasPrefix("-"),
              !q.contains("/"),!q.contains("\\"),!q.contains("|"),q.rangeOfCharacter(from:.controlCharacters)==nil,
              q.range(of:"(?i)(?:https?|file|spotify|ytsearch|soundcloud):|\\.spotdl",options:.regularExpression)==nil else{return nil}
        return q.replacingOccurrences(of:":",with:" ")
    }
    static func choose(_ rows:[[String:Any]],artist:String,title:String,album:String?,seconds:Double)->([String:Any],Bool)? {
        var exact=[[String:Any]](), editions=[[String:Any]]()
        for row in rows {
            guard let url=row["url"] as? String,url.range(of:"^https://open\\.spotify\\.com/track/[A-Za-z0-9]{22}(?:\\?.*)?$",options:.regularExpression) != nil,
                  let name=row["name"] as? String,let duration=row["duration"] as? Double,duration>0,seconds>0,abs(seconds-duration)<=5 else{continue}
            let a=(row["artists"] as? [String])?.joined(separator:", ") ?? row["artist"] as? String ?? ""
            let al=row["album_name"] as? String ?? ""
            guard norm(a)==norm(artist) else{continue}
            if norm(name)==norm(title) && (album==nil||norm(al)==norm(album!)){exact.append(row)}
            else if norm(unmaster(title))==norm(title),norm(unmaster(name))==norm(title),unmaster(name) != name,
                    album==nil||norm(unmaster(al))==norm(album!){editions.append(row)}
        }
        if exact.count==1{return(exact[0],false)}
        if exact.isEmpty && editions.count==1{return(editions[0],true)}
        return nil
    }
    static func safe(_ value:String)->String {
        let s=value.replacingOccurrences(of:"[\\\\/:*?\"<>|\\p{Cc}]",with:"_",options:.regularExpression).trimmingCharacters(in:CharacterSet(charactersIn:" ."))
        return String((s.isEmpty ? "Track":s).prefix(120))
    }
    static func publish(_ file:URL,folder:String,name:String)throws {
        let dir=URL(fileURLWithPath:folder,isDirectory:true)
        let n=URL(fileURLWithPath:name)
        let stem=safe(n.deletingPathExtension().lastPathComponent),ext=n.pathExtension
        for i in 1...10000 {
            let target=dir.appendingPathComponent(stem+(i==1 ? "":" (\(i))")+"."+ext)
            if !FileManager.default.fileExists(atPath:target.path) {
                try FileManager.default.copyItem(at:file,to:target);return
            }
        }
        throw MediaError.message("No unique output filename")
    }
    static func tag(_ input:URL,job:Job,stage:URL,runner:Runner,ffmpeg:String,log:@escaping @MainActor (String)->Void) async throws -> URL {
        guard let probe=Tools.locate("ffprobe"),let spot=Tools.locate("spotdl") else{throw MediaError.message("ffprobe / spotDL missing")}
        let info=try await capture(runner,probe,["-v","error","-show_entries","format=duration:format_tags","-of","json",input.path],folder:stage.path)
        let root=try json(info) as? [String:Any]
        let format=root?["format"] as? [String:Any] ?? [:]
        let rawTags=format["tags"] as? [String:Any] ?? [:]
        var tags=[String:String]()
        for (k,v) in rawTags {if let s=v as? String{tags[k.lowercased()]=s}}
        let raw=tags["title"] ?? job.hint?.title ?? input.deletingPathExtension().lastPathComponent
        var (artist,title)=identity(raw,tags["artist"] ?? job.hint?.channel ?? tags["uploader"] ?? "")
        let seconds=Double(format["duration"] as? String ?? "") ?? 0
        var album=tags["album"],albumArtist=tags["album_artist"],date=tags["date"],isrc=tags["isrc"]
        var cover:URL?
        let save=stage.appendingPathComponent(UUID().uuidString+".spotdl")
        if let q=query(artist,title),seconds>0 {
            do {
                _ = try await capture(runner,spot,["save",q,"--save-file",save.path,"--ffmpeg",ffmpeg,"--threads","1","--max-retries","1","--headless","--simple-tui","--lyrics"],folder:stage.path)
                let rows=try JSONSerialization.jsonObject(with:Data(contentsOf:save)) as? [[String:Any]] ?? []
                if let (row,edition)=choose(rows,artist:artist,title:title,album:album,seconds:seconds) {
                    if !edition {
                        artist=(row["artists"] as? [String])?.joined(separator:", ") ?? row["artist"] as? String ?? artist
                        title=row["name"] as? String ?? title
                        album=row["album_name"] as? String ?? album
                        albumArtist=row["album_artist"] as? String ?? albumArtist
                        date=row["date"] as? String ?? date;isrc=row["isrc"] as? String ?? isrc
                    }else{
                        if album==nil,let al=row["album_name"] as? String{album=unmaster(al)}
                        if albumArtist==nil{albumArtist=row["album_artist"] as? String}
                    }
                    if ["mp3","m4a","flac"].contains(input.pathExtension.lowercased()),
                       let address=row["cover_url"] as? String,let url=URL(string:address),url.scheme=="https",
                       ["i.scdn.co","image-cdn-ak.spotifycdn.com","image-cdn-fa.spotifycdn.com"].contains(url.host ?? "") {
                        var req=URLRequest(url:url);req.timeoutInterval=15
                        let (data,response)=try await URLSession.shared.data(for:req)
                        if let h=response as? HTTPURLResponse,h.statusCode==200,data.count>0,data.count<=8_000_000 {
                            let c=stage.appendingPathComponent(UUID().uuidString+".jpg");try data.write(to:c);cover=c
                        }
                    }
                    await log("spotDL: "+artist+" - "+title)
                }else{await log(L("Katalog eşleşmesi yok.","No catalog match."))}
            }catch is CancellationError{throw CancellationError()}
            catch{await log("spotDL: "+error.localizedDescription)}
        }
        let ext=input.pathExtension.lowercased()
        let work=stage.appendingPathComponent(UUID().uuidString,isDirectory:true)
        try FileManager.default.createDirectory(at:work,withIntermediateDirectories:true)
        let stem:String
        switch job.naming{case .artistTitle:stem=artist.isEmpty ? title:artist+" - "+title
        case .titleArtist:stem=artist.isEmpty ? title:title+" - "+artist
        case .titleOnly:stem=title
        case .sourceTitle:stem=raw}
        let output=work.appendingPathComponent(safe(stem)+"."+ext)
        func arguments(_ art:URL?)->[String] {
            var args=["-hide_banner","-nostdin","-v","error","-n","-i",input.path]
            if let art=art{args += ["-i",art.path]}
            args += ["-map","0:a:0","-map_metadata","-1","-c:a","copy"]
            if art != nil{args += ["-map","1:v:0","-c:v","mjpeg","-disposition:v:0","attached_pic"]}
            for (key,value) in [("artist",Optional(artist)),("title",Optional(title)),("album",album),("album_artist",albumArtist),("date",date),("ISRC",isrc)] {
                if let value=value,!value.isEmpty{args += ["-metadata",key+"="+value]}
            }
            if ext=="mp3"{args += ["-id3v2_version","3"]}
            return args+[output.path]
        }
        do {
            _ = try await capture(runner,ffmpeg,arguments(cover),folder:stage.path)
            if cover != nil{
                let result=try await capture(runner,probe,["-v","error","-show_entries","stream=codec_type:stream_disposition=attached_pic","-of","json",output.path],folder:stage.path)
                let doc=try json(result) as? [String:Any]
                guard (doc?["streams"] as? [[String:Any]] ?? []).contains(where:{(($0["disposition"] as? [String:Any])?["attached_pic"] as? Int)==1}) else{throw MediaError.message("Artwork verification failed")}
            }
        }catch is CancellationError{throw CancellationError()}
        catch {
            try? FileManager.default.removeItem(at:output)
            _ = try await capture(runner,ffmpeg,arguments(nil),folder:stage.path)
        }
        let check=try await capture(runner,probe,["-v","error","-select_streams","a:0","-show_entries","stream=codec_type","-of","default=nw=1:nk=1",output.path],folder:stage.path)
        guard check.contains("audio") else{throw MediaError.message("Invalid output audio")}
        return output
    }
}
