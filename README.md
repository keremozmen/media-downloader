# Media Downloader

**v1.0.0 · Windows 10/11 x64 · Türkçe · Tek EXE**

Yerel medya indirme ve dönüştürme uygulaması. .NET 10 WPF / Microsoft Fluent arayüzü, açık/koyu tema ve canlı işlem kuyruğu.

## İndir

[**Son sürüm – GitHub Releases**](https://github.com/keremozmen/media-downloader/releases/latest)

Sürüm sayfasındaki **MediaDownloader.exe** dosyasını indirip çalıştır. Kurulum, Python veya .NET runtime yüklemen gerekmez. İlk çalıştırmada gerekli motorlar resmi GitHub Releases sayfalarından indirilir. EXE dijital olarak imzalanmamıştır; sürümde SHA256.txt sağlanır.

## Özellikler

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
4. İndirme bitince hata raporunda başarısız öğeleri incele. Önceki kimlik öneklerini kaldırmak için kayıt konumundaki dosya adlarını temizleme düğmesini kullan.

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
