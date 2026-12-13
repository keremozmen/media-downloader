# Media Downloader · v0.8.4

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

    dotnet publish MediaDownloader.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts

EXE dijital olarak imzalanmamıştır. İlk motor kurulumu internet ve disk alanı gerektirir. Kuyruk oturumluk ve seri çalışır. Kartlarda liste/medya başlığı, tamamlanan/toplam, toplam yüzde, aktif başlık, aktif yüzde ve yt-dlp için aktarılan boyut, hız, ETA gösterilir. Spotify listesi önce spotDL save ile çözülür, parçalar sırayla indirilir; spotDL simple-TUI aşamalarından hesaplanan aktif yüzde yaklaşık (≈) olarak etiketlenir. yt-dlp ayrı ses/video akışlarının yüzdesini ayrı ayrı raporlayabilir; liste yüzdesi yalnızca tamamlanan dosyaları sayar. Kaynak formatı ve platform erişilebilirliği indirme başarısını etkiler. Motorların dış lisansları geçerlidir; bu depoda yeniden dağıtılmazlar.

## Motorlar
- https://github.com/yt-dlp/yt-dlp
- https://github.com/spotDL/spotify-downloader
- https://github.com/denoland/deno
- https://github.com/yt-dlp/FFmpeg-Builds

## v0.4.0 – İndirilemeyenler ve loglar
Her çözümlenebilen liste öğesi ayrı takip edilir. Hatalı öğenin adı, bağlantısı ve nedeni karttaki uyarıdan veya Hatalar düğmesinden açılır. İşlem sonunda hata raporu otomatik açılır; kopyalanabilir veya TXT olarak kaydedilebilir. Kaynağın kimliğini gizlediği öğelerde bilinmeyen öğe ibaresi gösterilir. Durdurulan listelerde çözülmüş ancak denenmemiş öğeler de raporlanır. Logları kopyala düğmesi, ekrandaki kısaltmadan bağımsız olarak oturumun tamamını (Temizle'ye kadar) kopyalar. Spotify için her parça geçici klasörde oluşturulur, ffprobe ile ses akışı doğrulanır, sonra hedefe taşınır. Aynı isimli mevcut dosya üzerine yazılmaz; birebir aynıysa korunur, farklıysa numaralı isim verilir. Yeniden deneme mevcut Spotify parçalarını tekrar indirebilir. UTF-8 ve düz terminal ortamı Rich/cp1254 log hatasını azaltmak için ayarlanmıştır. Kaynak HTTP 403 ve eşleşme yok hataları ayrıca raporlanır; erişim hatalarının tamamen giderileceği garanti edilmez.

## v0.5.0 — Video uyumluluğu
Video türünü seçince FFmpeg yeniden kodlama menüsü açılır. MP4, MKV, WEBM, MOV, AVI ve MPG; 144p–4320p (576p dahil); codec, sabit FPS, video bitrate (kbps), H.264 profil/seviye, 8/10-bit 4:2:0, ses codec/bitrate (kbps), örnekleme ve kanal ayarları kullanılabilir. Geçerli codec seçenekleri kapsayıcıya göre değişir. Hazır profiller MP4 720p/25 veya 30 FPS, MP4 1080p/30 FPS, AVI Xvid 480p ve MPG MPEG-2 576p/25 FPS'tir. Bu profiller cihaz garantisi değildir; televizyonun kılavuzunu kontrol edin. Kodlama seçiliyse kaynak geçici klasöre indirilip FFmpeg ile dönüştürülür, FFprobe ile çıktı doğrulanır ve mevcut dosyalar üzerine yazılmaz. Kodlama daha uzun sürebilir; kaynak HDR içeriğinin SDR ton eşlemesi otomatik yapılmaz. Kodlama kapalıysa önceki format/çözünürlük davranışı kullanılır (AVI/MPG hariç).

## v0.5.1 — Kuyruk kararlılığı
Kuyruk kartlarındaki görüntüleme bağlamaları tek yönlüdür. Geçersiz format/kalite seçimi uyarı verir. Beklenmeyen WPF hataları %LOCALAPPDATA%\BoxyMediaDownloader\crash.log konumuna yazılır; hata mesajı gösterilir. Windows CI, yayın öncesinde --queue-smoke-test ile ses, elle video, tüm TV profilleri ve yeniden kodlamasız videonun kuyruğa eklenmesini, kartların oluşturulmasını ve ilerleme yüzdelerini çevrimdışı test eder.

## v0.6.0 — Yeni kimlik ve canlı bildirim
Media Downloader adı, özel mavi indirme logosu ve çok çözünürlüklü Windows uygulama simgesi. Üstteki bildirim balonu aktif kuyruk sırasını, liste adını, aktif parça/video sırasını, başlığını ve ilerlemeyi gösterir. İşlem bitince sonuç özeti kalır. Mevcut yerel motorlar ve ayarlar korunur; önceki veri klasörü mevcutsa yeniden kullanılır. Yeni kurulumlarda %LOCALAPPDATA%\MediaDownloader kullanılır. Windows CI simgeyi ve canlı bildirimin değerlerini de çevrimdışı doğrular.

## v0.6.1 — Spotify liste hazırlığı
spotDL logları Python logging ASCII dönüşümüyle (%%(message)a) Rich'e gönderilir; gerçek Türkçe/emoji başlıkları UTF-8 JSON'dan okunur. Liste hazırlığı sırasında şarkı sözleri önceden aranmaz. Bulunan parça sayısı ve geçen süre arayüzde gösterilir. Liste hazırlığı 5 dakika, tek Spotify parçası 10 dakika ile sınırlıdır; iptal veya süre aşımında motor işlemi sonlandırılır ve hata bildirilir. Windows CI metadata bildirimini ve argümanları çevrimdışı test eder; canlı Spotify erişimi ayrı doğrulanmalıdır.

## v0.7.0 — Spotify hızlı mod
Önceki save + tek parça başına yeni süreç mimarisi kaldırıldı. Bir playlist için tek spotDL download işlemi ve 6 paralel işçi kullanılır. Şarkı sözü araması kapalı; metadata ve kapak korunur. Üst bildirim ve kuyruk, motorun bildirdiği geçici başarı sayısı ile en son aktif parça adını gösterir (paralel işlemede sıra numarası değildir). Sonuçlar .spotdl JSON, başarılı kimlik arşivi, hata dosyası ve FFprobe ile doğrulanır. Yeni dosya adları Spotify kimliğiyle başlar; aynı kimlikli mevcut dosya spotDL tarafından atlanabilir, eski kimliksiz dosyalar tekrar indirilebilir. 5 dakika motor çıktısı gelmezse zaman aşımı uygulanır. İptalde mevcut çıktı dosyaları korunur; spotDL sonuç manifestini yazmadıysa tüm eksik parça adları bilinemez. Canlı hız/erişilebilirlik kaynak servisler, ağ ve donanıma bağlıdır.

## v0.8.0 — Adaptif yeniden deneme
İlk Spotify indirmesi 6 paralel işçiyle yapılır. Yalnızca doğrulanamayan parça kimlikleri 3 saniye bekleme sonrası 2 işçiyle, sonra 10 saniye bekleme sonrası tek işçiyle tekrar denenir. Son denemede eski kaynak bağlantısı temizlenerek YouTube araması önceliklendirilir; manuel kaynak seçilmişse o korunur. Sonuç arşivi ve FFprobe doğrulaması başarılı olmadıkça parça tamamlandı sayılmaz. Hata raporunda deneme nedenleri birleştirilir. Hatalar penceresindeki yeniden deneme düğmesi yalnızca tanımlanmış eksik bağlantıları hedefler; manuel kaynak seçeneği Spotify parçasına tek YouTube videosu bağlar. Orijinal başarılı dosyalar üzerine yazılmaz. Ulaşılamayan veya izin verilmeyen kaynaklar için başarı garantisi yoktur. Önceki oturum hata kayıtları kalıcı değildir; eski sürümden kalan dosyalar hedef klasöründe tutulmalıdır.

## v0.8.1 — YouTube oturum doğrulaması
Açık bot doğrulama hataları ayrı sınıflandırılır; aynı erişim reddini tekrar tekrar denemez. Birden fazla kaynakta doğrulama gerekiyorsa kalan denemeler durdurulur, başarısız parça bilgileri korunur. İsteğe bağlı yerel oturum dosyası seçimi yalnızca kullanıcının açık onayıyla yapılır; dosya kalıcı ayara yazılmaz, içeriği loglanmaz. spotDL'nin --cookie-file ve yt-dlp'nin --cookies seçenekleri kullanılır. Oturum dosyaları hassastır, paylaşılmamalıdır; üçüncü taraf otomasyon hesap erişimini etkileyebilir. Oturum dosyası başarı garantisi değildir. Yalnızca indirme hakkınız olan içeriklerde kullanın.

## v0.8.2 — Bağımsız ses motoru
İlk hızlı spotDL işlemi korunur. Eşleşmiş kaynakta gömülü yt-dlp format/indirme hatası oluşursa, yalnızca başarısız kimlikler bağımsız yt-dlp.exe ile bir kez denenir; Deno ve FFmpeg açıkça belirtilir. Doğrulanmış dosyalar korunur. Spotify etiketleri FFmpeg ile ses yeniden kodlanmadan eklenir; MP3/M4A/FLAC kapak gömme desteklenir, başarısızsa kapaksız çıktı üretilir. WAV/OPUS yedek yolunda kapak gömülmez, yalnızca mevcut söz bilgisi aktarılır. Açık erişim reddinde tekrar yapılmaz. Çevrimdışı test argümanları doğrular, canlı kaynak erişimini garanti etmez. Yalnızca indirme hakkınız olan içeriklerde kullanın.

## v0.8.3 — Kaynak kimliği ayrıştırması
YouTube motorunun yalnızca [youtube] VIDEO_ID: biçiminde kaynak bildirdiği format hatalarında, eşleşmiş kimlik de bağımsız motor tarafından işlenebilir. Tam URL desteği korunur. Eşleşmesi olmayan şarkılarda kaynak uydurulmaz; manuel eşleştirme gerekir. Açık erişim reddi için mevcut durdurma kuralı değişmez. Çevrimdışı testler gerçek hata biçimlerini kapsar.

## v0.8.4 — Yerel oturum ve temiz dosya adları
İsteğe bağlı oturum dosyası bir kez seçilerek Windows DPAPI CurrentUser ile uygulama verisinde şifreli saklanır. Çalışma sırasında yerel geçici Netscape dosyası açılır, normal kapanışta silinir; beklenmeyen kesintide geçici dosya kalabilir. Kaldır düğmesi saklanan kopyayı siler. Kaynak dosya, gerçek oturum verisi ve şifreli kopya GitHub'a gönderilmez. Erişim reddinde mevcut durdurma kuralları değişmez. Spotify kimliği yalnızca çalışma dosyasının adında tutulur; doğrulanmış sesler Sanatçı - Şarkı biçiminde kaydedilir. Yerel kimlik indeksi sonraki işlemlerde mevcut dosyaları tanır. NTFS üzerinde geçici hardlink, diğer dosya sistemlerinde geçici kopya kullanılabilir. Kayıt konumundaki temizleme düğmesi eski kimlik öneklerini de siler; çakışmada numara eklenir, mevcut dosyanın üzerine yazılmaz. Çevrimdışı testler yeniden adlandırmayı ve mevcut dosya eşleşmesini kapsar.
