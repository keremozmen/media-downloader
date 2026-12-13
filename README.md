# Boxy Media Downloader · v0.3.0

Windows 10/11 x64 için yerel, Türkçe medya indirme arayüzü. .NET 10 WPF'nin Microsoft Fluent teması, Windows sistem teması, açık/koyu seçenekleri, kart tabanlı düzen ve canlı indirme kuyruğu kullanılır.

## Kullanım

1. Actions bölümündeki başarılı Windows build çalışmasının artifact paketini indir ve ZIP'i çıkar. EXE'yi çalıştır.
2. Her satıra bir bağlantı gir; ses/video, format, kalite ve kayıt konumunu seç.
3. Kuyruğa ekle. Farklı ayarlar için bir grup daha eklenebilir.
4. İndirmeyi başlat. İlk çalıştırmada yt-dlp, spotDL, FFmpeg/FFprobe ve Deno resmi GitHub Releases üzerinden yerel uygulama klasörüne indirilir. Python ve .NET kurulumu gerekmez (self-contained EXE).
5. Motorları güncelle düğmesi motor paketlerini tekrar indirir. Sağlanan SHA-256 digest doğrulanır. Motorlar kurulum gerektirmez.

Ses: MP3, M4A, OPUS, WAV, FLAC. Video: MP4, MKV, WEBM, MOV; 144p–4320p veya en iyi mevcut çözünürlük. Çözünürlük üst sınırdır. Spotify bağlantıları yalnızca ses destekler. spotDL, Spotify orijinal sesini değil eşleşen YouTube sesini alır; FLAC/WAV kaynakta olmayan kaliteyi geri kazandırmaz. Yalnızca indirme hakkınız olan içeriklerde kullanın.

## Derleme

.NET 10 SDK ile Windows x64:

    dotnet publish BoxyMediaDownloader.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts

EXE dijital olarak imzalanmamıştır. İlk motor kurulumu internet ve disk alanı gerektirir. Kuyruk oturumluk ve seri çalışır. Kartlarda liste/medya başlığı, tamamlanan/toplam, toplam yüzde, aktif başlık, aktif yüzde ve yt-dlp için aktarılan boyut, hız, ETA gösterilir. Spotify listesi önce spotDL save ile çözülür, parçalar sırayla indirilir; spotDL simple-TUI aşamalarından hesaplanan aktif yüzde yaklaşık (≈) olarak etiketlenir. yt-dlp ayrı ses/video akışlarının yüzdesini ayrı ayrı raporlayabilir; liste yüzdesi yalnızca tamamlanan dosyaları sayar. Kaynak formatı ve platform erişilebilirliği indirme başarısını etkiler. Motorların dış lisansları geçerlidir; bu depoda yeniden dağıtılmazlar.

## Motorlar
- https://github.com/yt-dlp/yt-dlp
- https://github.com/spotDL/spotify-downloader
- https://github.com/denoland/deno
- https://github.com/yt-dlp/FFmpeg-Builds
