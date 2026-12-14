# Media Downloader

**Windows v1.8.4 · Windows 10/11 x64 · macOS v1.1.0 (Apple Silicon ve Intel) · Türkçe**

Yerel medya indirme ve dönüştürme uygulaması. .NET 10 WPF / Microsoft Fluent arayüzü, açık/koyu tema ve canlı işlem kuyruğu.

## İndir

[**Son sürüm – GitHub Releases**](https://github.com/keremozmen/media-downloader/releases/latest)

Sürüm sayfasındaki **MediaDownloader.exe** dosyasını indirip çalıştır. Kurulum, Python veya .NET runtime yüklemen gerekmez. İlk çalıştırmada gerekli motorlar resmi GitHub Releases sayfalarından indirilir. EXE dijital olarak imzalanmamıştır; sürümde SHA256.txt sağlanır.

## macOS (v1.1.0, geliştirme geçici olarak duraklatıldı)

[Mac paketlerini v1.1.0 sürümünden indir](https://github.com/keremozmen/media-downloader/releases/tag/v1.1.0). Yeni Windows sürümleri Mac paketlerini değiştirmez.

- Apple Silicon (M1 ve sonrası): `MediaDownloader-macos-arm64.zip`
- Intel: `MediaDownloader-macos-x86_64.zip`
- macOS 13 Ventura veya sonrası hedeflenir. ZIP'i açıp Media Downloader.app'i Applications klasörüne taşı. Uygulama ad-hoc imzalıdır, Apple Developer ID ile imzalanmamış ve noter onayı almamıştır; Gatekeeper uyarısı çıkabilir. Yalnızca kaynağı ve SHA-256 özetini doğruladığın uygulamayı kullan.
- [Homebrew](https://brew.sh/) yüklüyse uygulamadaki **Motorları kur** düğmesi yt-dlp, FFmpeg/FFprobe, Deno, pipx ve spotDL kurulumunu başlatır. Alternatif: `brew install yt-dlp ffmpeg deno pipx`, ardından `pipx install spotdl`. Motorlar uygulamaya gömülü değildir.
- SwiftUI arayüzünde ses/video formatları, kalite, klasör seçimi, seri kuyruk, Spotify listeleri (spotDL), loglar ve hata sonrası tekrar kuyruğa alma vardır.
- Mac ilk sürümünde Windows'a özel DPAPI oturum saklama, gelişmiş TV/codec profilleri, bağımsız Spotify yedek motoru, parça bazında doğrulama/kimlik indeksi ve otomatik eksik parça yeniden denemesi henüz yoktur. Spotify başarı sayısı motorun arşiv raporudur, dosya bazında bağımsız doğrulama değildir. Kaynak erişim hataları ve aynı başlıklı dosyalar sınırlama oluşturabilir.
- Derleme: `xcrun swiftc -swift-version 5 -parse-as-library -O macOS/MediaDownloader.swift -o MediaDownloader`. GitHub Actions ayrı mimarilerde .app paketler, çevrimdışı argüman testini çalıştırır ve ZIP/SHA-256 oluşturur.

## Windows: Şarkı araması ve çoklu seçim

Ana pencerenin üstünde şarkı veya sanatçı adını yaz ve Enter'a bas. YouTube'dan en fazla 15 sonuç; video küçük resmi, kanal ve süre gösterilir. Birden fazla parçayı işaretle, **Seçilenleri kuyruğa ekle** düğmesine bas. Mevcut ses formatı, kalite ve klasör kullanılır (video seçiliyse MP3'e geçilir). İndirme ayrı Başlat düğmesiyle başlar. Sonuçlar gizlenip tekrar açılabilir. Arama oturum bilgisi kullanmaz; küçük resimler YouTube'dan alınır ve albüm kapağı olmak zorunda değildir. Yalnızca indirme hakkınız olan içeriklerde kullanın. Yeni web ses dosyaları video kimliği olmadan kaydedilir; aynı isim varsa numara eklenir. Tekrar indirilen aynı kaynak yeni bir numaralı dosya oluşturabilir. Eski dosya adı temizleme düğmesi ana ekrandan kaldırılmıştır. Deezer doğrudan ses aktarımı bu sürümde yoktur.

## Ses isimlendirmesi ve kapaklar (Windows)

Çıktı ayarlarında **Ses dosyası isimlendirme**: Sanatçı - Şarkı (varsayılan), Şarkı - Sanatçı, Yalnızca şarkı adı veya Kaynağın orijinal başlığı. Tercih uygulama verisinde saklanır, kuyruğa ekleme anında her işe uygulanır. Yeni Spotify dosyaları da seçilen adı alır; daha önce indekslenen dosyalar yeniden adlandırılmaz. Video adları değişmez.

YouTube/web sesleri için motorun gerçek parça/sanatçı metadata bilgisi önceliklidir; yoksa başlık ayrıştırılır, en son kanal/yükleyici adı kullanılır. Bu tahmin her zaman gerçek sanatçı değildir. YouTube görseli tercih edilmişse MP3, M4A ve FLAC için seçilen video kimliğinden arama ekranındaki küçük resim ve alternatif boyutlar denenir. Motor farklı kimlik bildirirse kapak kullanılmaz; kimlik bilgisi eksikse tek video bağlantısı esas alınır. FFprobe ile gömülü görsel doğrulanır. FFmpeg, önceki görsel akışlarını kaldırıp bu parçaya ait görseli ve etiketleri ekler; ses yeniden kodlanmaz. Kapak alınamazsa başka şarkının görseli kullanılmaz. WAV/OPUS için kapak gömme yoktur. Eski MP3 dosyaları otomatik onarılmaz; gerekirse yeniden indirilir. YouTube küçük resmi gerçek albüm kapağı olmayabilir.

## MusicBrainz ve Cover Art Archive (Windows)

MusicBrainz ve Cover Art Archive web seslerinde alternatif metadata ve kapak kaynağıdır. Çıktı ayarlarında YouTube görseline geri dönüşü veya yalnızca kaynak bilgisini seçebilirsin. Ayar kuyruğa eklenirken kaydedilir; Spotify bağlantıları mevcut kendi metadata akışını kullanır. Arama sonuçlarının önizlemeleri hâlâ YouTube küçük resimleridir.

Şarkı ve sanatçı eşleşmesi tam olmalı, süre mevcutsa en fazla 5 saniye farklı olabilir. Birden fazla olası kayıt varsa kaynak etiketleri korunur; birden fazla albüm varsa ve kaynak albüm belirtmemişse yanlış kapak atamamak için kapak seçilmez. Tek albüm eşleşmesinde Cover Art Archive 500 piksel ön kapak denenir. Albüm, tarih ve tekil ISRC mevcutsa eklenir. Bu eşleştirme ses parmak izi doğrulaması değildir; tüm kayıtlar katalogda bulunmaz. MusicBrainz istekleri saniyede en fazla bir olacak şekilde sıralanır; anahtar gerekmez. Aranan sanatçı ve parça adı MusicBrainz'e, eşleşen yayın kimliği kapak servisine gönderilir. Kapak görselleri kendi kullanım haklarına tabidir. Eşleşme ya da bağlantı hatası indirmeyi engellemez. Önceden oluşturulmuş dosyalar değişmez.

[MusicBrainz API](https://musicbrainz.org/doc/MusicBrainz_API) · [Cover Art Archive API](https://musicbrainz.org/doc/Cover_Art_Archive/API)

## spotDL metadata (Windows, varsayılan)

v1.8.2: Tam eşleşme yoksa, yalnızca sanatçı, temel şarkı adı, varsa albüm adı ve gerçek süre (±5 saniye) uyuşan tek bir remaster adayının kapağı kullanılabilir. v1.8.4: Uyumlu remaster adayından eksik albüm adı (remaster son eki olmadan) ve albüm sanatçısı da tamamlanır. Mevcut kaynak albüm bilgisi, parça başlığı, tarih ve ISRC değiştirilmez. Tam eşleşmede katalog albüm sanatçısı da yazılır. Eski dosyalar otomatik değiştirilmez. Canlı, remix, akustik ve diğer farklı sürümler kabul edilmez. Birden fazla aday belirsizse kapak seçilmez. Logda katalog adaylarının başlık, sanatçı, albüm ve süre farkları gösterilir.

YouTube başlıklarındaki sondaki `(Official Audio)`, `(Official Music Video)`, `[Lyrics]` gibi sunum etiketleri katalog sorgusundan ve normal şarkı adından çıkarılır. Orijinal başlık isimlendirme seçeneği bunları korur. Remix, canlı, akustik ve diğer müzikal sürüm belirteçleri korunur; süre ve sanatçı kontrolleri değişmez.

Web sesleri ve YouTube araması için spotDL metadata sorgusu artık varsayılandır. Mevcut spotDL motorunun `save` işlemi sanatçı ve başlıkla katalog bilgisi alır; ses yeniden indirilmez. Spotify parça bağlantısı, sanatçı, başlık, varsa albüm ve gerçek ses süresi (±5 saniye) eşleşirse kapak ve albüm/tarih/ISRC etiketleri kullanılır. FFprobe gömülü kapağı doğrular. Eşleşme yoksa yerel kapak denenir; ayrıca isteğe bağlı MusicBrainz geri dönüşü vardır. Varsayılan mod YouTube küçük resmini gömmez. Spotify erişimi reddedilirse işlem kapaksız devam eder; erişim kısıtlaması aşılmaz. Bu özelliği yalnızca ses ve görseli kullanma hakkınız olduğunda kullanın. Eski metadata tercihi bu sürümde spotDL varsayılanına sıfırlanır; sonraki tercihler saklanır. SpotDL sürümü ve katalog erişimine bağlıdır.

## Mevcut dosyaya kapak ekleme

MusicBrainz 503/429 yanıtında sunucu bekleme süresine uyan en fazla bir kısa tekrar yapılır; servis uzun bekleme isterse sonraki katalog istekleri de ertelenir. Önceki sürümlerde oluşturulan yerel kapak arşivi korunur; ana ekrandaki manuel kapak onarım düğmesi kaldırılmıştır. Arşiv yalnızca bilgisayarınızda tutulur; otomatik çevrimiçi eşleşme her şarkıda garanti değildir.

## Performans ve Windows arayüzü

v1.8.1: Sol ayar paneli kapalı seçim kutuları ve metin alanları üzerinde de aynı kaydırma davranışını kullanır; açık seçim listelerinin kendi kaydırması korunur. Bilinen sanatçı adı video başlığında tekrar ediyorsa iki nokta, tire veya boşlukla ayrılmış önek temizlenir. Normal başlık içindeki iki nokta katalog sorgusunda boşluğa dönüştürülür; URL ve kaynak direktifleri reddedilir. Orijinal başlık isimlendirme modu korunur.

Arama kuyruğunda ardışık en fazla beş uygun parçanın spotDL metadata sorgusu tek süreçte hazırlanır. İlk ses aktarımıyla eşzamanlı başlar; her sonuç gerçek dosyanın sanatçı, başlık, albüm ve süresine göre tekrar doğrulanır. Toplu sorgu eksikse gerektiğinde tek parça sorgusu kullanılır. İndirme iptalinde metadata süreci de durur; katalog çıktısı oturum bitince silinir. Hız artışı ağ ve servis durumuna bağlıdır. Başlık yanındaki kompakt ilerleme göstergesi ve hareketli indirme oku yalnızca indirme sürecinde animasyon gösterir (Windows animasyon tercihi dikkate alınır). Liste kaydırmaları piksel bazlıdır; log paneli kapalıyken metin kontrolü güncellenmez. Kapak ekle/düzelt ve eski dosya adı temizleme düğmeleri ana ekrandan kaldırıldı.

## Windows arayüzü

v1.8.3: Çıktı ayarları sadeleştirildi. Ses dosyası isimlendirme ve metadata seçenekleri yalnızca ses modunda görünür; mod değişimlerinde tercihler korunur. YouTube oturumu ve oynatma listesi seçeneği her iki modda kalır. Başlığa geliştirici bilgisi eklendi.

Seçilen şarkılar kuyruğa eklenince arama sonuçları kapanır. Sonuçlar düğmesiyle yeniden açılır. Kuyrukta başlık, format, durum ve tek ilerleme çubuğu gösterilir; ayrıntılı işlem günlüğü başlangıçta kapalıdır, tıklayarak açılır.

## Özellikler (Windows)

- YouTube ve desteklenen diğer medya kaynakları; Spotify parça, albüm ve liste metadata/eşleştirmesi.
- Ses: MP3, M4A, OPUS, WAV, FLAC. Video: MP4, MKV, WEBM, MOV, AVI, MPG; 144p–4320p veya en iyi mevcut çözünürlük.
- FFmpeg video codec, FPS, bitrate, profil, piksel biçimi ve ses ayarları; eski TV uyumluluk profilleri.
- Canlı kuyruk, ilerleme, hız, ETA ve hata raporu; başarısız parçalar için yeniden deneme ve manuel kaynak eşleştirme.
- İlk Spotify işleminde 6 paralel işçi; uygun format hatalarında bağımsız yt-dlp motoru.
- Spotify metadata, kapak desteği (biçime göre), FFprobe doğrulaması; temiz dosya adları ve yerel dosya kimliği indeksi.
- İsteğe bağlı, Windows hesabına bağlı şifreli yerel oturum depolaması.

## Kullanım

1. Her satıra bir bağlantı gir.
2. Medya türünü, formatı, kaliteyi ve kayıt klasörünü seç.
3. Kuyruğa ekle, ardından indirmeyi başlat.
4. İndirme bitince hata raporunda başarısız öğeleri incele. 

Yalnızca indirme hakkın olan ve kaynağın izin verdiği içerikleri kullan. Spotify bağlantıları orijinal Spotify sesini indirmez; eşleşen medya kaynağını kullanır. Erişim reddi durumunda uygulama gereksiz tekrarları durdurur. WAV/FLAC dönüşümü kayıplı bir kaynağın kalitesini yükseltmez.

## Gizlilik ve güvenlik

Ayarlar ve motorlar %LOCALAPPDATA%\\MediaDownloader altında tutulur (eski kurulumlarda BoxyMediaDownloader). İsteğe bağlı oturum dosyası Windows DPAPI CurrentUser ile şifrelenir; geçici düz metin kopyası işlem sırasında kullanılır. Beklenmeyen kapanmada geçici dosya kalabilir. Kaldır düğmesi saklanan kopyayı siler, sağlayıcıdaki oturumu sonlandırmaz. Oturum dosyalarını, kişisel logları ve kimlik bilgilerini paylaşma. Üçüncü taraf motorlar ağ istekleri yapar; uygulamanın kendi yerel ayarları GitHub'a yüklenmez.

## Derleme

.NET 10 SDK ile Windows x64:

```powershell
dotnet publish MediaDownloader.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts
```

GitHub Actions, EXE'yi derler, SHA-256 özetini oluşturur ve çevrimdışı Windows UI / kuyruk testini çalıştırır. Başarılı test sonrasında sürüm yayınlanır. Bu test tüm canlı servislerin erişilebilirliğini kanıtlamaz. Kuyruk oturumluk tutulur; kaynak erişimi, eşleştirme ve codec uyumluluğu değişebilir.

## Bağımlılıklar

- [yt-dlp](https://github.com/yt-dlp/yt-dlp)
- [spotDL](https://github.com/spotDL/spotify-downloader)
- [Deno](https://github.com/denoland/deno)
- [FFmpeg/FFprobe](https://github.com/yt-dlp/FFmpeg-Builds)

Motorlar kendi lisanslarıyla dağıtılır ve ilk çalıştırmada ayrı indirilir.

[Değişiklik geçmişi](CHANGELOG.md) · [Güvenlik](SECURITY.md) · [Hata bildir](https://github.com/keremozmen/media-downloader/issues)

## English

Media Downloader is a standalone Turkish-language Windows x64 desktop application for authorized media downloads and audio/video conversion. Download the executable and SHA-256 checksum from Releases. External media engines are downloaded separately. The executable is unsigned; live source availability is not guaranteed.
