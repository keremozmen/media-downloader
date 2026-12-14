using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace MediaDownloader;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<Job> jobs = new();
    private CancellationTokenSource? active;
    private bool ready;
    private bool hasStoredSession;
    private void SelectCookieFile(object sender,RoutedEventArgs e)
    {
        if(active!=null){MessageBox.Show(this,"Önce çalışan indirmeyi durdur.");return;}
        if(MessageBox.Show(this,
            "Oturum dosyası hesabına erişim sağlayabilen hassas bilgiler içerebilir. Yalnızca kendi hesabın için, indirme hakkın olan içeriklerde kullan. YouTube üçüncü taraf otomasyonu sınırlayabilir ve hesap erişimi etkilenebilir. Dosyayı paylaşma. Uygulama bir kopyayı bu Windows hesabına bağlı şifreli yerel depoda saklar. Yalnızca işlem sırasında geçici dosya açılır. Kaldır düğmesi saklanan kopyayı siler; Google oturumunu ayrıca sonlandırabilirsin. Devam edilsin mi?",
            "Oturum güvenliği",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        var picker=new OpenFileDialog {Title="Yerel YouTube oturum dosyasını seç",Filter="Netscape cookie dosyası (*.txt)|*.txt|Tüm dosyalar (*.*)|*.*"};
        if(picker.ShowDialog(this)!=true)return;
        try
        {
            SessionVault.Import(picker.FileName);
            RefreshCookieStatus();
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Oturum dosyası",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    private void ClearCookieFile(object sender,RoutedEventArgs e)
    {
        if(active!=null){MessageBox.Show(this,"Önce çalışan indirmeyi durdur.");return;}
        try
        {
            SessionVault.Remove();
            RefreshCookieStatus();
            foreach(var job in jobs)job.CookieFile=null;
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Oturum dosyası",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    private void RefreshCookieStatus()
    {
        hasStoredSession=SessionVault.Exists;
        CookieStatus.Text=hasStoredSession?"Oturum kayıtlı":"Oturum yok";
        CookieStatus.ToolTip=hasStoredSession?"Windows hesabına bağlı şifreli yerel kopya.":null;
    }
    private Job? activityJob;
    private int activityPosition, activityTotal;
    private readonly System.Text.StringBuilder fullLog = new();
    private static readonly string SettingsPath = Path.Combine(Engine.Root, "folder.txt");
    private static readonly string NamingPath = Path.Combine(Engine.Root,"audio-naming.txt");
    private static readonly string MetadataPath=Path.Combine(Engine.Root,"metadata-source-v2.txt");
    private MetadataSource SelectedMetadata => (MetadataSource)(MetadataPicker.SelectedIndex<0?3:Math.Clamp(MetadataPicker.SelectedIndex,0,4));
    private void MetadataChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!ready||App.IsSmokeTest)return;
        try{Directory.CreateDirectory(Engine.Root);File.WriteAllText(MetadataPath,SelectedMetadata.ToString());}
        catch(Exception ex){Report("Metadata ayarı kaydedilemedi: "+ex.Message);}
    }
    private AudioNaming SelectedNaming => (AudioNaming)Math.Clamp(AudioNamingPicker.SelectedIndex,0,3);
    private void AudioNamingChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!ready||App.IsSmokeTest)return;
        try{Directory.CreateDirectory(Engine.Root);File.WriteAllText(NamingPath,SelectedNaming.ToString());}
        catch(Exception ex){Report("İsimlendirme ayarı kaydedilemedi: "+ex.Message);}
    }

    public MainWindow()
    {
        InitializeComponent();
        QueueList.ItemsSource = jobs;
        Folder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        try { if (File.Exists(SettingsPath)) Folder.Text = File.ReadAllText(SettingsPath); } catch { }
        if(!App.IsSmokeTest)
        {
            RefreshCookieStatus();
            try
            {
                if(File.Exists(NamingPath)&&Enum.TryParse<AudioNaming>(File.ReadAllText(NamingPath),out var mode)&&Enum.IsDefined(mode))
                    AudioNamingPicker.SelectedIndex=(int)mode;
                if(File.Exists(MetadataPath)&&Enum.TryParse<MetadataSource>(File.ReadAllText(MetadataPath),out var source)&&Enum.IsDefined(source))MetadataPicker.SelectedIndex=(int)source;
            }
            catch{}
        }
        ready = true;
        InitVideoControls();
        MediaKind.SelectedIndex = 0;
        RefreshQueue();
        if (App.IsSmokeTest)
            Loaded += (_,_) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(RunQueueSmokeTest));
        Closing += (_, e) => {
            if (active != null) { e.Cancel = true; MessageBox.Show(this, "Önce çalışan işlemi durdur.", "İndirme sürüyor"); }
        };
    }
    private void ThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready) return;
        Application.Current.ThemeMode = ThemePicker.SelectedIndex switch { 1 => ThemeMode.Light, 2 => ThemeMode.Dark, _ => ThemeMode.System };
    }
    private void KindChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready) return;
        FormatPicker.ItemsSource = MediaKind.SelectedIndex == 1 ? new[] { "MP4", "MKV", "WEBM", "MOV", "AVI", "MPG" } : new[] { "MP3", "M4A", "OPUS", "FLAC", "WAV" };
        FormatPicker.SelectedIndex = 0;
    }
    private void FormatChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || FormatPicker.SelectedItem is not string format) return;
        bool video = Engine.IsVideo(format);
        bool lossless = format is "FLAC" or "WAV";
        VideoPanel.Visibility = video ? Visibility.Visible : Visibility.Collapsed;
        AudioOptionsPanel.Visibility=video?Visibility.Collapsed:Visibility.Visible;
        if (video) SetVideoFormat(format);
        FormatLabel.Text = video ? "Video formatı" : "Ses formatı";
        QualityLabel.Text = video ? "Maks. çözünürlük" : "Ses kalitesi";
        QualityPicker.ItemsSource = video ? new[] {"En iyi", "4320p", "2160p", "1440p", "1080p", "720p", "576p", "480p", "360p", "240p", "144p"} :
            lossless ? new[] {"En iyi"} : new[] {"En iyi", "320 kbps", "256 kbps", "192 kbps", "128 kbps"};
        QualityPicker.SelectedIndex = 0;
        QualityPicker.ToolTip = video ? "Çözünürlük üst sınırdır." : "Çıkış formatı kaynak kalitesini artırmaz.";
    }
    private static string Pick(ComboBox box) => box.SelectedItem as string ?? "";
    private static void Choices(ComboBox box, string[] items, string? selected = null)
    {
        box.ItemsSource = items;
        box.SelectedItem = selected != null && items.Contains(selected) ? selected : items[0];
    }
    private void InitVideoControls()
    {
        Choices(VideoFps,new[]{"Kaynak","23.976","24","25","29.97","30","50","59.94","60"});
        Choices(VideoBitrate,new[]{"Otomatik","500","800","1000","1500","2000","2500","3000","4000","5000","6000","8000","10000","15000","20000","40000"});
        Choices(VideoProfile,new[]{"Otomatik","Baseline","Main","High"});
        Choices(VideoLevel,new[]{"Otomatik","3.0","3.1","3.2","4.0","4.1","4.2","5.0","5.1","5.2"});
        Choices(VideoSampleRate,new[]{"Otomatik","32000","44100","48000"});
        Choices(VideoChannels,new[]{"Stereo (2)","Mono (1)","Kaynak"});
        Choices(VideoPreset,new[]{"Özel / elle ayarla","Eski TV · MP4 720p / 30 FPS","Eski TV · MP4 720p / 25 FPS","TV · MP4 1080p / 30 FPS","Çok eski TV · AVI / Xvid 480p","Eski TV · MPEG-2 576p / 25 FPS"});
    }
    private void SetVideoFormat(string format)
    {
        Choices(VideoCodec,VideoSettings.VideoCodecs(format));
        Choices(VideoAudioCodec,VideoSettings.AudioCodecs(format));
        if (format=="MPG") VideoFps.SelectedItem="25";
    }
    private void VideoCodecChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || VideoProfile==null || VideoLevel==null || VideoPixel==null) return;
        string codec=Pick(VideoCodec);
        bool h264=codec=="H.264 / AVC";
        VideoProfile.IsEnabled=VideoLevel.IsEnabled=h264;
        if(!h264) { VideoProfile.SelectedIndex=0; VideoLevel.SelectedIndex=0; }
        Choices(VideoPixel,codec is "H.265 / HEVC" or "VP9" or "AV1" ? new[]{"8-bit 4:2:0","10-bit 4:2:0"} : new[]{"8-bit 4:2:0"});
    }
    private void VideoAudioChanged(object sender, SelectionChangedEventArgs e)
    {
        if(!ready || VideoAudioBitrate==null) return;
        bool lossless=Pick(VideoAudioCodec) is "PCM" or "FLAC";
        Choices(VideoAudioBitrate,lossless?new[]{"Otomatik"}:new[]{"128","96","160","192","224","256","320","384"});
        VideoAudioBitrate.IsEnabled=!lossless;
    }
    private void VideoPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if(!ready || VideoPreset.SelectedIndex<=0) return;
        int p=VideoPreset.SelectedIndex;
        EncodeVideo.IsChecked=true;
        FormatPicker.SelectedItem=p==4?"AVI":p==5?"MPG":"MP4";
        QualityPicker.SelectedItem=p==3?"1080p":p==4?"480p":p==5?"576p":"720p";
        VideoCodec.SelectedItem=p==4?"MPEG-4 / Xvid":p==5?"MPEG-2":"H.264 / AVC";
        VideoFps.SelectedItem=p is 2 or 4 or 5?"25":"30";
        VideoBitrate.SelectedItem=p==3?"5000":p==4?"1500":p==5?"4000":"2500";
        VideoProfile.SelectedItem=p is 1 or 2?"Baseline":p==3?"Main":"Otomatik";
        VideoLevel.SelectedItem=p is 1 or 2?"3.1":p==3?"4.0":"Otomatik";
        VideoPixel.SelectedItem="8-bit 4:2:0";
        VideoAudioCodec.SelectedItem=p==4?"MP3":p==5?"MP2":"AAC-LC";
        VideoAudioBitrate.SelectedItem=p==5?"192":"128";
        VideoSampleRate.SelectedItem=p==4?"44100":"48000";
        VideoChannels.SelectedItem="Stereo (2)";
        // Presets are applied once; edits below remain fully independent.
        StatusText.Text="TV profili uygulandı; istersen değerleri değiştirebilirsin.";
    }
    private VideoSettings? ReadVideoSettings(string format) =>
        Engine.IsVideo(format) && EncodeVideo.IsChecked==true
            ? new VideoSettings(Pick(VideoCodec),Pick(VideoFps),Pick(VideoBitrate),Pick(VideoProfile),Pick(VideoLevel),
              Pick(VideoPixel),Pick(VideoAudioCodec),Pick(VideoAudioBitrate),Pick(VideoSampleRate),Pick(VideoChannels))
            : null;
    private void PasteLinks(object sender, RoutedEventArgs e)
    {
        try { if (Clipboard.ContainsText()) { Links.AppendText((string.IsNullOrWhiteSpace(Links.Text) ? "" : Environment.NewLine) + Clipboard.GetText()); Links.ScrollToEnd(); } }
        catch (Exception ex) { Report(ex.Message); }
    }
    private void ClearLinks(object sender, RoutedEventArgs e) => Links.Clear();
    private void ClearLog(object sender, RoutedEventArgs e) { fullLog.Clear(); Log.Clear(); }
    private void CopyLog(object sender, RoutedEventArgs e)
    {
        try { if (fullLog.Length > 0) { Clipboard.SetText(fullLog.ToString()); StatusText.Text = "Tüm oturum logları kopyalandı."; } }
        catch (Exception ex) { Report(ex.Message); }
    }
    private void ShowJobFailures(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Job job }) ShowFailureReport(new[] {job});
    }
    private void ShowAllFailures(object sender, RoutedEventArgs e) => ShowFailureReport(jobs);
    private sealed record RetryTarget(Job Parent,FailureEntry Failure)
    {
        public override string ToString()=>Failure.Title;
    }
    private readonly System.Collections.Generic.Dictionary<Job,RetryTarget> retryOrigins=new();
    private void QueueFailedRetries(RetryTarget[] targets,string? manualSource=null)
    {
        if(active!=null)return;
        if(targets.Any(t=>Engine.IsAuthenticationError(t.Failure.Reason)) && !hasStoredSession)
        {
            MessageBox.Show(this,"YouTube oturum doğrulaması istiyor. Tarayıcıda YouTube'a normal giriş yapıp doğrulama durumunu kontrol et; aynı başarısız istekleri topluca tekrar göndermek işe yaramayabilir. Erişim sorununu çözdükten sonra tekrar dene.",
                "YouTube erişimi",MessageBoxButton.OK,MessageBoxImage.Warning);
            return;
        }
        var queued=new System.Collections.Generic.List<Job>();
        foreach(var t in targets)
        {
            if(!t.Parent.FailureEntries.Contains(t.Failure))continue;
            bool spotify=Engine.IsSpotify(t.Parent.Url);
            if(spotify && !Engine.IsSpotifyTrack(t.Failure.Url))continue;
            if(!spotify && (!Uri.TryCreate(t.Failure.Url,UriKind.Absolute,out var u)||u.Scheme is not ("http" or "https")))continue;
            var job=new Job(t.Failure.Url,t.Parent.Format,t.Parent.Quality,t.Parent.Folder,false,t.Parent.Video,manualSource){Naming=t.Parent.Naming,SearchMetadata=t.Parent.SearchMetadata,Metadata=t.Parent.Metadata};
            Engine.Validate(job);
            job.CollectionTitle=t.Failure.Title;
            retryOrigins[job]=t;
            jobs.Add(job);queued.Add(job);
        }
        RefreshQueue();
        if(queued.Count>0)_=RunDownloadsAsync(queued.ToArray());
        else MessageBox.Show(this,"Yeniden denenebilecek tekil parça bağlantısı bulunamadı.","Tekrar deneme");
    }
    private string? AskManualSource(Window owner,RetryTarget target)
    {
        var dialog=new Window {Owner=owner,Title="Manuel kaynak eşleştir",Width=600,Height=280,MinWidth=440,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new StackPanel {Margin=new Thickness(20)};
        panel.Children.Add(new TextBlock{Text=target.Failure.Title,FontWeight=FontWeights.SemiBold,FontSize=18,TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(new TextBlock{Text="Doğru YouTube veya YouTube Music videosunu seçip bağlantısını yapıştır. Spotify etiketleri korunur; yalnızca indirme hakkın olan kaynağı kullan.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,8)});
        var input=new TextBox{Text="",Margin=new Thickness(0,0,0,12)};
        panel.Children.Add(input);
        var ok=new Button{Content="Eşleştir ve indir",HorizontalAlignment=HorizontalAlignment.Right,Padding=new Thickness(12,8,12,8)};
        ok.Click+=(_,_)=>{if(!Engine.IsYoutubeVideo(input.Text.Trim())){MessageBox.Show(dialog,"Geçerli tek bir HTTPS YouTube video bağlantısı gir.");return;}dialog.DialogResult=true;};
        panel.Children.Add(ok);dialog.Content=panel;
        return dialog.ShowDialog()==true?input.Text.Trim():null;
    }
    private void ShowFailureReport(System.Collections.Generic.IEnumerable<Job> source)
    {
        var affected = source.Where(j=>j.HasFailures).ToArray();
        if (affected.Length == 0) { MessageBox.Show(this,"Henüz kayıtlı indirme hatası yok.","İndirilemeyenler"); return; }
        string report = string.Join(Environment.NewLine+Environment.NewLine, affected.Select(j =>
            $"{j.CollectionTitle} | {j.CountText}"+Environment.NewLine+j.FailureReport));
        var window = new Window { Owner=this, Title="İndirilemeyen parçalar / videolar", Width=780, Height=520, MinWidth=420, MinHeight=300, WindowStartupLocation=WindowStartupLocation.CenterOwner };
        var grid = new Grid { Margin=new Thickness(20) };
        grid.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height=new GridLength(1,GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
        bool auth=affected.Any(j=>j.FailureEntries.Any(f=>Engine.IsAuthenticationError(f.Reason)));
        var heading = new TextBlock { Text=$"{affected.Sum(j=>j.FailureEntries.Count)} hata / doğrulanamayan öğe kaydı"+(auth?" · YouTube oturum doğrulaması gerekiyor":""), FontSize=20, FontWeight=FontWeights.SemiBold, Margin=new Thickness(0,0,0,12), TextWrapping=TextWrapping.Wrap };
        grid.Children.Add(heading);
        var box = new TextBox { Text=report, IsReadOnly=true, TextWrapping=TextWrapping.Wrap, VerticalScrollBarVisibility=ScrollBarVisibility.Auto, AcceptsReturn=true };
        Grid.SetRow(box,1); grid.Children.Add(box);
        var controls=new StackPanel {Margin=new Thickness(0,12,0,0)};
        var targets=affected.SelectMany(j=>j.FailureEntries.Select(f=>new RetryTarget(j,f)))
            .Where(t=>Engine.IsSpotify(t.Parent.Url)?Engine.IsSpotifyTrack(t.Failure.Url):
                Uri.TryCreate(t.Failure.Url,UriKind.Absolute,out var u)&&u.Scheme is ("http" or "https")).ToArray();
        var spotifyTargets=targets.Where(t=>Engine.IsSpotifyTrack(t.Failure.Url)).ToArray();
        RetryTarget[]? requested=null;
        string? manualSource=null;
        var retryRow=new WrapPanel {Margin=new Thickness(0,0,0,8)};
        var retryButton=new Button {Content="İndirilemeyenleri yeniden dene",Padding=new Thickness(10,6,10,6),IsEnabled=active==null&&targets.Length>0};
        retryButton.Click+=(_,_)=>{requested=targets;window.Close();};
        var matchPicker=new ComboBox{ItemsSource=spotifyTargets,Width=240,Margin=new Thickness(8,0,0,0),IsEnabled=active==null&&spotifyTargets.Length>0};
        if(spotifyTargets.Length>0)matchPicker.SelectedIndex=0;
        var matchButton=new Button{Content="Manuel kaynak",Padding=new Thickness(10,6,10,6),Margin=new Thickness(8,0,0,0),IsEnabled=active==null&&spotifyTargets.Length>0};
        matchButton.Click+=(_,_)=>{if(matchPicker.SelectedItem is RetryTarget target && AskManualSource(window,target) is string link){requested=new[]{target};manualSource=link;window.Close();}};
        retryRow.Children.Add(retryButton);retryRow.Children.Add(matchPicker);retryRow.Children.Add(matchButton);
        controls.Children.Add(retryRow);
        var buttons = new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right };
        var copy = new Button { Content="Listeyi kopyala", Padding=new Thickness(12,6,12,6) };
        copy.Click += (_,_)=>{ try { Clipboard.SetText(report); copy.Content="Kopyalandı"; } catch (Exception ex) { MessageBox.Show(window,ex.Message); } };
        var save = new Button { Content="TXT kaydet", Padding=new Thickness(12,6,12,6), Margin=new Thickness(8,0,0,0) };
        save.Click += (_,_)=>{ try { var dialog=new SaveFileDialog { FileName="indirilemeyenler.txt",Filter="Metin dosyası|*.txt",DefaultExt=".txt" }; if(dialog.ShowDialog(window)==true) File.WriteAllText(dialog.FileName,report,new System.Text.UTF8Encoding(true)); } catch(Exception ex) { MessageBox.Show(window,ex.Message); } };
        var close = new Button { Content="Kapat", Padding=new Thickness(12,6,12,6), Margin=new Thickness(8,0,0,0) };
        close.Click += (_,_)=>window.Close();
        buttons.Children.Add(copy); buttons.Children.Add(save); buttons.Children.Add(close);
        controls.Children.Add(buttons);
        Grid.SetRow(controls,2); grid.Children.Add(controls); window.Content=grid; window.ShowDialog();
        if(requested!=null)
        {
            try{QueueFailedRetries(requested,manualSource);}
            catch(Exception ex){Report(ex.Message);}
        }
    }
    private void BrowseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Kayıt klasörü seç" };
        if (Directory.Exists(Folder.Text)) dialog.InitialDirectory = Folder.Text;
        if (dialog.ShowDialog(this) == true) { Folder.Text = dialog.FolderName; SaveFolder(); }
    }
    private async void RepairCover(object sender,RoutedEventArgs e)
    {
        if(active!=null)return;
        var audio=new OpenFileDialog{Title="Kapak eklenecek ses dosyası",Filter="Ses dosyaları (*.mp3;*.m4a;*.flac)|*.mp3;*.m4a;*.flac"};
        try{if(Directory.Exists(Folder.Text))audio.InitialDirectory=Folder.Text;}catch{}
        if(audio.ShowDialog(this)!=true)return;
        var image=new OpenFileDialog{Title="Kullanım hakkın olan albüm kapağını seç",Filter="Görseller (*.jpg;*.jpeg;*.png;*.webp)|*.jpg;*.jpeg;*.png;*.webp"};
        if(image.ShowDialog(this)!=true)return;
        using var cts=new CancellationTokenSource();active=cts;Busy(true);
        StatusText.Text="Kapak ekleniyor…";
        try
        {
            await Engine.RepairCoverAsync(audio.FileName,image.FileName,EngineLog,cts.Token);
            StatusText.Text="Kapak güncellendi.";
            MessageBox.Show(this,"Kapak doğrulandı. Ses yeniden kodlanmadı. Orijinal dosyanın .bak yedeği aynı klasörde saklandı.","Kapak",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        catch(OperationCanceledException){StatusText.Text="İşlem durduruldu.";}
        catch(Exception ex){Report(ex.Message);MessageBox.Show(this,ex.Message,"Kapak eklenemedi",MessageBoxButton.OK,MessageBoxImage.Warning);}
        finally{active=null;Busy(false);}
    }
    private void CleanExistingNames(object sender,RoutedEventArgs e)
    {
        if(active!=null){MessageBox.Show(this,"Önce çalışan işlemi durdur.");return;}
        try
        {
            string path=Path.GetFullPath(Folder.Text.Trim());
            if(!Directory.Exists(path))throw new IOException("Klasör bulunamadı.");
            if(MessageBox.Show(this,"Seçili klasördeki Spotify kimliğiyle başlayan veya YouTube video kimliğiyle biten ses dosyalarının adları temizlenecek. Ses ve etiketler değişmez; aynı adlı dosyaların üzerine yazılmaz.",
                "Dosya adlarını temizle",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            int count=SpotifyFiles.CleanExisting(path)+WebAudioNames.CleanExisting(path);
            MessageBox.Show(this,$"{count} dosya yeniden adlandırıldı.","Dosya adları");
        }
        catch(Exception ex){Report(ex.Message);}
    }
    private void SaveFolder()
    {
        if (App.IsSmokeTest) return;
        try { Directory.CreateDirectory(Engine.Root); File.WriteAllText(SettingsPath, Folder.Text.Trim()); } catch { }
    }
    private void OpenFolder(object sender, RoutedEventArgs e)
    {
        try { string path = Path.GetFullPath(Folder.Text.Trim()); if (!Directory.Exists(path)) throw new IOException("Klasör henüz mevcut değil.");
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Report(ex.Message); }
    }
    private void AddJobs(object sender, RoutedEventArgs e)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(Folder.Text)) throw new ArgumentException("Kayıt klasörünü seç.");
            string path = Path.GetFullPath(Folder.Text.Trim());
            var urls = Links.Text.Split(new[] {'\r','\n'}, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToArray();
            if (urls.Length == 0) throw new ArgumentException("En az bir bağlantı gir.");
            string format = Pick(FormatPicker), quality = Pick(QualityPicker);
            if (string.IsNullOrWhiteSpace(format) || string.IsNullOrWhiteSpace(quality))
                throw new ArgumentException("Dosya formatı ve kalite / çözünürlüğü seç.");
            var video = ReadVideoSettings(format);
            if (video==null && format is ("AVI" or "MPG")) throw new ArgumentException("AVI / MPG için FFmpeg yeniden kodlama açık olmalı.");
            video?.Validate(format,quality);
            var batch = urls.Select(url => new Job(url, format, quality, path, Playlist.IsChecked == true, video){Naming=SelectedNaming,Metadata=SelectedMetadata}).ToArray();
            foreach (var job in batch) Engine.Validate(job);
            Directory.CreateDirectory(path);
            foreach (var job in batch) jobs.Add(job);
            SaveFolder(); Links.Clear(); RefreshQueue();
            StatusText.Text = "Hazır";
        }
        catch (Exception ex)
        {
            if (App.IsSmokeTest) throw;
            App.WriteDiagnostic("Kuyruğa ekleme", ex);
            Report(ex.Message);
            MessageBox.Show(this,ex.Message,"Kuyruğa eklenemedi",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
    private IReadOnlyList<SongSearchResult> songResults=Array.Empty<SongSearchResult>();
    private async void SearchSongs(object sender,RoutedEventArgs e)=>await SearchSongsInlineAsync();
    private async void SongQueryKeyDown(object sender,System.Windows.Input.KeyEventArgs e)
    {
        if(e.Key!=System.Windows.Input.Key.Enter)return;
        e.Handled=true;await SearchSongsInlineAsync();
    }
    private void SetSongResults(IReadOnlyList<SongSearchResult> values)
    {
        foreach(var result in songResults)result.PropertyChanged-=SongResultChanged;
        songResults=values;
        foreach(var result in songResults)result.PropertyChanged+=SongResultChanged;
        SongResults.ItemsSource=songResults;
        RefreshSongSelection();
    }
    private void SongResultChanged(object? sender,PropertyChangedEventArgs e)=>RefreshSongSelection();
    private void RefreshSongSelection()
    {
        if(QueueSongsButton==null||SongSelectionCount==null||CheckAllSongsButton==null||UncheckAllSongsButton==null)return;
        int n=songResults.Count(r=>r.IsChecked);
        SongSelectionCount.Text=$"{n} seçili";
        QueueSongsButton.IsEnabled=active==null&&n>0;
        CheckAllSongsButton.IsEnabled=active==null&&songResults.Count>0;
        UncheckAllSongsButton.IsEnabled=active==null&&n>0;
    }
    private void CheckAllSongs(object sender,RoutedEventArgs e)
    { if(active==null)foreach(var result in songResults)result.IsChecked=true; }
    private void UncheckAllSongs(object sender,RoutedEventArgs e)
    { if(active==null)foreach(var result in songResults)result.IsChecked=false; }
    private void ToggleSearchResults(object sender,RoutedEventArgs e)
    {
        bool show=SongResultsPanel.Visibility!=Visibility.Visible;
        SongResultsPanel.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        ToggleSearchResultsButton.Content=show?"Gizle":"Sonuçlar";
    }
    private void PreviewSong(object sender,RoutedEventArgs e)
    {
        var item=SongResults.SelectedItem as SongSearchResult??songResults.FirstOrDefault(r=>r.IsChecked);
        if(item==null)return;
        try{Process.Start(new ProcessStartInfo(item.Url){UseShellExecute=true});}
        catch(Exception ex){SongSearchStatus.Text=ex.Message;}
    }
    private async Task SearchSongsInlineAsync()
    {
        if(active!=null)return;
        string query=SongQuery.Text.Trim();
        if(query.Length<2){SongSearchStatus.Text="En az iki karakter yaz.";return;}
        using var cts=new CancellationTokenSource();active=cts;Busy(true);
        SetSongResults(Array.Empty<SongSearchResult>());
        SongResultsPanel.Visibility=Visibility.Collapsed;
        ToggleSearchResultsButton.Visibility=Visibility.Collapsed;
        SongSearchStatus.Text="Aranıyor… (Durdur düğmesiyle iptal edebilirsin.)";
        StatusText.Text="Şarkı aranıyor…";
        try
        {
            var found=await Engine.SearchSongsAsync(query,line=>Dispatcher.InvokeAsync(()=>{
                if(ReferenceEquals(active,cts))SongSearchStatus.Text=line;
            }),cts.Token);
            SetSongResults(found);
            if(found.Count>0)
            {
                SongResultsPanel.Visibility=Visibility.Visible;
                ToggleSearchResultsButton.Visibility=Visibility.Visible;
                ToggleSearchResultsButton.Content="Gizle";
                SongSearchStatus.Text=$"{found.Count} sonuç · İstediğin parçaları işaretle.";
            }
            else SongSearchStatus.Text="Sonuç bulunamadı.";
            StatusText.Text="Arama tamamlandı";
        }
        catch(OperationCanceledException){SongSearchStatus.Text="Arama durduruldu.";StatusText.Text="Arama durduruldu";}
        catch(Exception ex){SongSearchStatus.Text=ex.Message;StatusText.Text="Arama başarısız";}
        finally{active=null;Busy(false);}
    }
    private void QueueSelectedSongs(object sender,RoutedEventArgs e)
    {
        if(active!=null)return;
        try
        {
            var selected=songResults.Where(r=>r.IsChecked).ToArray();
            if(selected.Length==0)return;
            if(string.IsNullOrWhiteSpace(Folder.Text))throw new ArgumentException("Önce kayıt klasörünü seç.");
            string folder=Path.GetFullPath(Folder.Text.Trim());
            string format=Pick(FormatPicker),quality=Pick(QualityPicker);
            if(Engine.IsVideo(format)||string.IsNullOrWhiteSpace(format))
            {
                MediaKind.SelectedIndex=0;FormatPicker.SelectedItem="MP3";
                format="MP3";quality=Pick(QualityPicker);
            }
            if(string.IsNullOrWhiteSpace(quality))quality="En iyi";
            var batch=selected.Where(song=>!jobs.Any(j=>j.Url==song.Url&&j.Format==format&&j.Quality==quality&&
                j.Folder.Equals(folder,StringComparison.OrdinalIgnoreCase)&&j.Naming==SelectedNaming&&j.Metadata==SelectedMetadata&&!j.HasFailures))
                .Select(song=>new Job(song.Url,format,quality,folder,false){CollectionTitle=song.Title,Naming=SelectedNaming,SearchMetadata=song,Metadata=SelectedMetadata}).ToArray();
            foreach(var job in batch)Engine.Validate(job);
            Directory.CreateDirectory(folder);
            foreach(var job in batch)jobs.Add(job);
            foreach(var song in selected)song.IsChecked=false;
            SaveFolder();RefreshQueue();RefreshSongSelection();
            SongResultsPanel.Visibility=Visibility.Collapsed;
            ToggleSearchResultsButton.Visibility=Visibility.Visible;
            ToggleSearchResultsButton.Content="Sonuçlar";
            SongSearchStatus.Text=batch.Length>0?"Kuyruğa eklendi.":"Seçilenler zaten kuyrukta.";
            StatusText.Text="Hazır";
        }
        catch(Exception ex){SongSearchStatus.Text=ex.Message;Report(ex.Message);}
    }
    // Offline UI regression test: uses the real controls, AddJobs handler and WPF item layout.
    private void RunQueueSmokeTest()
    {
        string folder=Path.Combine(Path.GetTempPath(),"BoxyQueueSmoke-"+Guid.NewGuid().ToString("N"));
        try
        {
            Folder.Text=folder;
            void AddAndVerify()
            {
                int old=jobs.Count;
                Links.Text="https://www.youtube.com/watch?v=queue-smoke-test";
                AddButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,AddButton));
                if(jobs.Count!=old+1)throw new InvalidOperationException("Kuyruğa öğe eklenmedi.");
                var job=jobs.Last();
                QueueList.ScrollIntoView(job);
                QueueList.UpdateLayout();
                UpdateLayout();
                var row=QueueList.ItemContainerGenerator.ContainerFromItem(job) as DependencyObject
                    ?? throw new InvalidOperationException("Kuyruk kartı oluşturulmadı.");
                var bars=FindProgressBars(row).ToArray();
                if(bars.Length!=1)throw new InvalidOperationException("Kuyruk tek ilerleme çubuğu oluşturulmadı.");
                job.Total=4; job.Completed=1; job.Progress=42;
                QueueList.UpdateLayout();
                UpdateLayout();
                if(Math.Abs(bars[0].Value-25)>0.01)
                    throw new InvalidOperationException("Kuyruk yüzdesi arayüze doğru aktarılmadı.");
                job.CollectionTitle="Deneme playlisti";
                job.CurrentIndex=2; job.CurrentTitle="2/4 · Deneme parçası";
                job.Indeterminate=false;
                SetActivity(job,2,3);
                UpdateLayout();
                if(ActivityBubble.Visibility!=Visibility.Visible || Grid.GetColumn(ActivityBubble)!=1 || !downloadAnimationActive || ActivityHeading.Text!="Deneme playlisti" ||
                   !ActivityDetail.Text.Contains("2/4") || !ActivityPercent.Text.Contains("42") ||
                   Math.Abs(ActivityProgress.Value-42)>0.01 || Icon==null)
                    throw new InvalidOperationException("Canlı bildirim veya uygulama ikonu doğrulanamadı.");
                FinishActivity("Test tamamlandı","1/1",100);
                if(downloadAnimationActive||ActivityArrowOffset.HasAnimatedProperties)throw new InvalidOperationException("İndirme animasyonu durmadı.");
                jobs.Clear(); RefreshQueue(); UpdateLayout();
            }
            MediaKind.SelectedIndex=0;
            AudioNamingPicker.SelectedIndex=2; MetadataPicker.SelectedIndex=3;
            if(AudioOptionsPanel.Visibility!=Visibility.Visible||VideoPanel.Visibility!=Visibility.Collapsed||
                !DeveloperCredit.Text.Contains("Kerem Özmen")||!DeveloperCredit.Text.Contains("v1.8.4"))
                throw new InvalidOperationException("Ses ayarları veya geliştirici bilgisi yanlış.");
            AddAndVerify();
            MediaKind.SelectedIndex=1;
            if(AudioOptionsPanel.Visibility!=Visibility.Collapsed||VideoPanel.Visibility!=Visibility.Visible)
                throw new InvalidOperationException("Video modunda ses dosyası ayarları gizlenmedi.");
            MediaKind.SelectedIndex=0;
            if(AudioOptionsPanel.Visibility!=Visibility.Visible||AudioNamingPicker.SelectedIndex!=2||MetadataPicker.SelectedIndex!=3)
                throw new InvalidOperationException("Ses ayarları video modu sonrasında korunmadı.");
            AudioNamingPicker.SelectedIndex=0;
            MediaKind.SelectedIndex=1;
            VideoPreset.SelectedIndex=0; AddAndVerify();
            for(int i=1;i<VideoPreset.Items.Count;i++)
            {
                VideoPreset.SelectedIndex=i;
                AddAndVerify();
            }
            VideoPreset.SelectedIndex=0;
            FormatPicker.SelectedItem="MP4"; EncodeVideo.IsChecked=false;
            AddAndVerify();
            var spotJob=new Job("https://open.spotify.com/playlist/test","MP3","En iyi",folder,true);
            var spotTracker=new QueueProgress(spotJob);
            spotJob.ResetProgress(); SetActivity(spotJob,1,1);
            if(!spotTracker.Accept("BOXY_META {\"total\":118,\"seconds\":15}") || spotJob.Total!=118 ||
                !spotJob.Indeterminate || !Convert.ToString(ActivityDetail.ToolTip)!.Contains("118") || !Convert.ToString(ActivityDetail.ToolTip)!.Contains("15 sn"))
                throw new InvalidOperationException("Spotify metadata ilerlemesi doğrulanamadı.");
            var fastArgs=Engine.FastSpotifyArgs(spotJob,"result.spotdl","errors.txt","archive.txt");
            if(fastArgs[0]!="download" || !fastArgs.Contains("%(message)a") || fastArgs.Last()!="--lyrics" ||
                fastArgs[fastArgs.IndexOf("--threads")+1]!="6" || !fastArgs.Contains("--archive") ||
                !fastArgs.Contains("--save-errors") || fastArgs.Contains("save"))
                throw new InvalidOperationException("Spotify hızlı indirme argümanları eksik.");
            if(Engine.DecodeSpotLog(@"'Found 118 songs in D\xfc\u011f\xfcnde \U0001f483 (Playlist)'")!="Found 118 songs in Düğünde 💃 (Playlist)")
                throw new InvalidOperationException("Spotify emoji log dönüşümü başarısız.");
            if(!spotTracker.Accept("BOXY_SP_FAST {\"total\":118,\"reported\":12,\"title\":\"Deneme\",\"current\":\"Parça\",\"stage\":\"İndiriliyor\",\"seconds\":20}") ||
                spotJob.LiveReported!=12 || spotJob.Completed!=0 || !Convert.ToString(ActivityDetail.ToolTip)!.Contains("12/118"))
                throw new InvalidOperationException("Spotify canlı paralel indirme sayacı doğrulanamadı.");
            if(!spotTracker.Accept("BOXY_BATCH_LIST {\"title\":\"Deneme\",\"total\":118}") || spotJob.LiveReported.HasValue)
                throw new InvalidOperationException("Spotify doğrulama geçişi başarısız.");
            if(!Engine.IsAuthenticationError("ERROR: Sign in to confirm you’re not a bot") ||
                Engine.IsAuthenticationError("LookupError: No results found"))
                throw new InvalidOperationException("YouTube erişim hatası sınıflandırması başarısız.");
            var one=new Job("https://open.spotify.com/track/2nhl9Eyda6d2Snj0wWWsyy","MP3","En iyi",folder,false,null,"https://www.youtube.com/watch?v=cCxHj5ePYRQ");
            if(!Engine.IsSpotifyTrack(one.Url)||!Engine.IsYoutubeVideo(one.ManualSource!) ||
                Engine.FastSpotifyArgs(one,"s","e","a")[1]!=one.ManualSource+"|"+one.Url)
                throw new InvalidOperationException("Manuel kaynak eşleştirme başarısız.");
            if(!Engine.CanUseIndependentSource("AudioProviderError: Requested format is not available") ||
                Engine.CanUseIndependentSource("YT-DLP download error: Sign in to confirm you’re not a bot") ||
                Engine.CanUseIndependentSource("YT-DLP download error: HTTP Error 403"))
                throw new InvalidOperationException("Bağımsız motor hata sınıflandırması yanlış.");
            if(Engine.ExtractYoutubeUrl("AudioProviderError: ERROR: [youtube] x1B9nuO__fo: Requested format is not available")!="https://www.youtube.com/watch?v=x1B9nuO__fo" ||
                Engine.ExtractYoutubeUrl("ERROR: [youtube] 1H2Eq8uv_M8: Requested format is not available")!="https://www.youtube.com/watch?v=1H2Eq8uv_M8" ||
                Engine.ExtractYoutubeUrl("ERROR: [youtube] 8YRWadLLlXc: Requested format is not available")!="https://www.youtube.com/watch?v=8YRWadLLlXc" ||
                Engine.ExtractYoutubeUrl("LookupError: No results found for song")!=null ||
                Engine.ExtractYoutubeUrl("ERROR: [youtube] x1B9nuO__foo: invalid ID")!=null ||
                Engine.ExtractYoutubeUrl("YT-DLP download error - https://music.youtube.com/watch?v=cCxHj5ePYRQ")!="https://music.youtube.com/watch?v=cCxHj5ePYRQ")
                throw new InvalidOperationException("YouTube kaynak kimliği ayrıştırması başarısız.");
            var directArgs=Engine.IndependentAudioArgs(one,one.ManualSource!,folder);
            if(!directArgs.Contains("bestaudio/best") || !directArgs.Contains("--js-runtimes") ||
                directArgs.Last()!=one.ManualSource || directArgs.Contains("--cookies"))
                throw new InvalidOperationException("Bağımsız motor argümanları yanlış.");
            using(var tagDoc=System.Text.Json.JsonDocument.Parse("{\"name\":\"Test\",\"artists\":[\"Artist A\",\"Artist B\"],\"album_name\":\"Album\",\"track_number\":2,\"tracks_count\":8}"))
            {
                var tags=Engine.IndependentTagArgs(tagDoc.RootElement,"in.mp3","out.mp3","cover.jpg");
                if(!tags.Contains("artist=Artist A, Artist B")||!tags.Contains("track=2/8")||!tags.Contains("attached_pic")||!tags.Contains("copy"))
                    throw new InvalidOperationException("Bağımsız motor metadata argümanları yanlış.");
            }
            string naming=Path.Combine(folder,"naming"),indexRoot=Path.Combine(folder,"index");
            Directory.CreateDirectory(naming);
            string oldName="[2nhl9Eyda6d2Snj0wWWsyy] Artist - Song.mp3";
            string clean=Path.Combine(naming,"Artist - Song.mp3");
            File.WriteAllText(clean,"keep");
            File.WriteAllText(Path.Combine(naming,oldName),"test");
            if(SpotifyFiles.CleanExisting(naming,indexRoot)!=1 || File.Exists(Path.Combine(naming,oldName)) ||
                File.ReadAllText(clean)!="keep" || !File.Exists(Path.Combine(naming,"Artist - Song (2).mp3")))
                throw new InvalidOperationException("Dosya adı temizliği veya çakışma koruması yanlış.");
            using(var staging=new SpotifyFiles(naming,".mp3",_=>{},indexRoot))
            {
                if(File.ReadAllText(Path.Combine(staging.Stage,oldName))!="test")
                    throw new InvalidOperationException("Yeniden adlandırılan dosya eşleşmesi kayboldu.");
                staging.PublishVerified("2nhl9Eyda6d2Snj0wWWsyy",".mp3");
            }
            if(Directory.GetFiles(naming).Length!=2 || SpotifyFiles.CleanName("Normal.mp3")!=null)
                throw new InvalidOperationException("Mevcut dosyalar korunmadı.");
            var searchResults=SongSearchResult.Parse("""
                {"entries":[null,{"id":"AbCdEf123_-","title":"Test parçası","channel":"Test kanal","duration":183.4,"ie_key":"Youtube"},
                {"id":"AbCdEf123_-","title":"Tekrar"},{"id":"https://evil.example","title":"Geçersiz"},
                {"id":"ABCDEFGHIJK","title":"Canlı","live_status":"is_live"},
                {"id":"abcdefghijk","title":"Uzun","duration":3601,"uploader":"Test"}]}
                """);
            if(searchResults.Count!=2 || searchResults[0].Duration!="3:03" ||
                searchResults[0].Url!="https://www.youtube.com/watch?v=AbCdEf123_-" ||
                searchResults[1].Duration!="1:00:01" || searchResults[1].Channel!="Test" ||
                SongSearchResult.Parse("{\"entries\":[]}").Count!=0)
                throw new InvalidOperationException("Şarkı araması sonuç ayrıştırması başarısız.");
            if(searchResults[0].ThumbnailUrl!="https://i.ytimg.com/vi/AbCdEf123_-/mqdefault.jpg")
                throw new InvalidOperationException("Küçük resim bağlantısı yanlış.");
            Folder.Text=folder;MediaKind.SelectedIndex=0;FormatPicker.SelectedItem="MP3";
            int oldCount=jobs.Count;
            songResults=searchResults;searchResults[0].IsChecked=true;searchResults[1].IsChecked=true;
            SongResultsPanel.Visibility=Visibility.Visible;
            QueueSelectedSongs(this,new RoutedEventArgs());
            if(SongResultsPanel.Visibility!=Visibility.Collapsed||LogExpander.IsExpanded||ToggleSearchResultsButton.Content?.ToString()!="Sonuçlar")
                throw new InvalidOperationException("Arama veya log panelinin varsayılan görünümü yanlış.");
            if(jobs.Count!=oldCount+2 || jobs.Skip(oldCount).Any(j=>j.Format!="MP3"||j.Playlist||j.Status!="Bekliyor") ||
                searchResults.Any(r=>r.IsChecked))
                throw new InvalidOperationException("Çoklu şarkı seçimi kuyruğa eklenemedi.");
            SetSongResults(Array.Empty<SongSearchResult>());
            var (_,webArgs)=Engine.Command(new Job(searchResults[0].Url,"MP3","En iyi",folder,false));
            if(webArgs[webArgs.IndexOf("-o")+1]!="%(title).180B.%(ext)s")
                throw new InvalidOperationException("Ses dosyası adında video kimliği kaldı.");
            string webOld=Path.Combine(naming,"Artist - Video [AbCdEf123_-].mp3");
            File.WriteAllText(webOld,"web");
            File.WriteAllText(Path.Combine(naming,"Artist - Video.mp3"),"keep-web");
            if(WebAudioNames.CleanExisting(naming)!=1||File.Exists(webOld)||
                File.ReadAllText(Path.Combine(naming,"Artist - Video (2).mp3"))!="web"||
                File.ReadAllText(Path.Combine(naming,"Artist - Video.mp3"))!="keep-web")
                throw new InvalidOperationException("Web dosya adı temizliği başarısız.");
            using(var webMeta=System.Text.Json.JsonDocument.Parse("""
                {"id":"AbCdEf123_-","title":"Şarkı","track":"Şarkı","artist":"Sanatçı","channel":"Başka Kanal","album":"Albüm"}
                """))
            {
                var tags=AudioMetadata.FromWeb(webMeta.RootElement,"fallback");
                if(tags.FileName(AudioNaming.ArtistTitle,".mp3")!="Sanatçı - Şarkı.mp3"||
                    tags.FileName(AudioNaming.TitleArtist,".mp3")!="Şarkı - Sanatçı.mp3"||
                    tags.FileName(AudioNaming.TitleOnly,".mp3")!="Şarkı.mp3"||
                    tags.FileName(AudioNaming.SourceTitle,".mp3")!="Şarkı.mp3"||
                    AudioMetadata.CoverUrl(searchResults[0].Url,webMeta.RootElement)!="https://i.ytimg.com/vi/AbCdEf123_-/hqdefault.jpg"||
                    AudioMetadata.CoverUrl(searchResults[1].Url,webMeta.RootElement)!=null)
                    throw new InvalidOperationException("Ses etiketi, dosya adı veya kapak kimliği yanlış.");
                var tagArgs=tags.TagArgs("input.mp3","output.mp3","current.jpg");
                var noCover=tags.TagArgs("input.mp3","output.mp3",null);
                if(!tagArgs.Contains("artist=Sanatçı")||!tagArgs.Contains("title=Şarkı")||
                    !tagArgs.Contains("1:v:0")||!tagArgs.Contains("attached_pic")||!tagArgs.Contains("copy")||
                    !tagArgs.Contains("-map_metadata")||noCover.Contains("1:v:0"))
                    throw new InvalidOperationException("Kapak izolasyonu veya ses etiketleme argümanları yanlış.");
            }
            if(AudioMetadata.CoverCandidates(searchResults[0].Url,default).Count!=3||
                AudioMetadata.CoverCandidates(searchResults[0].Url,default)[0]!=searchResults[0].ThumbnailUrl||
                AudioMetadata.HasAttachedPicture("{\"streams\":[{\"codec_type\":\"audio\"}]}")||
                !AudioMetadata.HasAttachedPicture("{\"streams\":[{\"codec_type\":\"video\",\"disposition\":{\"attached_pic\":1}}]}"))
                throw new InvalidOperationException("Kapak geri dönüşü veya FFprobe doğrulaması yanlış.");
            using(var fallbackMeta=System.Text.Json.JsonDocument.Parse("{\"title\":\"Artist - Track\",\"channel\":\"Label\"}"))
                if(AudioMetadata.FromWeb(fallbackMeta.RootElement,"fallback").FileName(AudioNaming.ArtistTitle,".mp3")!="Artist - Track.mp3")
                    throw new InvalidOperationException("Sanatçı ve başlık ayrıştırması yanlış.");
            const string catalogJson="""
                {"recordings":[{"id":"11111111-1111-4111-8111-111111111111","title":"Track","length":180000,"artist-credit":[{"name":"Artist"}],"isrcs":["USABC2600001"],"releases":[{"id":"22222222-2222-4222-8222-222222222222","title":"Album","status":"Official","date":"2026-01-01"}]}]}
                """;
            var original=new AudioMetadata("Artist","Track","Artist - Track",null);
            var catalog=MusicBrainzMetadata.Select(catalogJson,original,181);
            if(catalog==null||catalog.Tags.Album!="Album"||catalog.Tags.Isrc!="USABC2600001"||
                catalog.Covers.Count!=1||catalog.Covers[0]!="https://coverartarchive.org/release/22222222-2222-4222-8222-222222222222/front-500"||
                MusicBrainzMetadata.Select(catalogJson,original with {Title="Track (Remix)"},181)!=null||
                MusicBrainzMetadata.Select(catalogJson,original,200)!=null||
                MusicBrainzMetadata.Select(catalogJson,original with {Artist="Wrong artist"},181)!=null)
                throw new InvalidOperationException("MusicBrainz eşleştirme testi başarısız.");
            var ambiguous=MusicBrainzMetadata.Select(catalogJson.Replace("\"status\":\"Official\",\"date\":\"2026-01-01\"}","\"status\":\"Official\",\"date\":\"2026-01-01\"},{\"id\":\"33333333-3333-4333-8333-333333333333\",\"title\":\"Another Album\",\"status\":\"Official\"}"),original,180);
            if(ambiguous==null||ambiguous.Covers.Count!=0)throw new InvalidOperationException("Belirsiz albüm kapağı seçildi.");
            var artIdentity=new ArtworkIdentity("Artist","Track","Album",180);
            string artRoot=Path.Combine(folder,"artwork-test");
            string artFile=Path.Combine(folder,"artwork-test.jpg");
            File.WriteAllText(artFile,"offline artwork fixture");
            LocalArtwork.Remember(artIdentity,artFile,artRoot);
            if(LocalArtwork.Find(artIdentity with {Seconds=181},artRoot)==null||
                LocalArtwork.Find(artIdentity with {Seconds=190},artRoot)!=null||
                LocalArtwork.Find(artIdentity with {Title="Other"},artRoot)!=null||
                LocalArtwork.Find(artIdentity with {Album="Other Album"},artRoot)!=null)
                throw new InvalidOperationException("Yerel kapak eşleşme testi başarısız.");
            MetadataPicker.SelectedIndex=1;
            if(SelectedMetadata!=MetadataSource.MusicBrainzThenYoutube)throw new InvalidOperationException("Metadata kaynağı seçimi yanlış.");
            MetadataPicker.SelectedIndex=3;
            if(SelectedMetadata!=MetadataSource.SpotdlOnly)throw new InvalidOperationException("spotDL varsayılan seçimi yanlış.");
            const string spotCatalog="""
                [{"url":"https://open.spotify.com/track/2nhl9Eyda6d2Snj0wWWsyy","song_id":"2nhl9Eyda6d2Snj0wWWsyy","name":"Track","artists":["Artist"],"album_name":"Album","duration":180,"date":"2026-01-01","cover_url":"https://i.scdn.co/image/test"}]
                """;
            using(var videoTitle=System.Text.Json.JsonDocument.Parse("""
                {"title":"Olası - Yine Sev Beni (Official Audio)","channel":"Olası"}
                """))
            {
                var fromVideo=AudioMetadata.FromWeb(videoTitle.RootElement,"fallback");
                if(fromVideo.Artist!="Olası"||fromVideo.Title!="Yine Sev Beni"||
                    SpotdlCatalog.Query(fromVideo)!="Olası - Yine Sev Beni"||
                    fromVideo.FileName(AudioNaming.ArtistTitle,".mp3")!="Olası - Yine Sev Beni.mp3"||
                    fromVideo.FileName(AudioNaming.SourceTitle,".mp3")!="Olası - Yine Sev Beni (Official Audio).mp3")
                    throw new InvalidOperationException("Video başlığı ayrıştırma testi başarısız.");
            }
            using(var colonTitle=System.Text.Json.JsonDocument.Parse("""
                {"title":"Example Band: Example Song (Official Music Video)","channel":"Example Band"}
                """))
            {
                var normalized=AudioMetadata.FromWeb(colonTitle.RootElement,"fallback");
                if(normalized.Artist!="Example Band"||normalized.Title!="Example Song"||
                    SpotdlCatalog.Query(normalized)!="Example Band - Example Song"||
                    normalized.FileName(AudioNaming.ArtistTitle,".mp3")!="Example Band - Example Song.mp3"||
                    normalized.SourceTitle!="Example Band: Example Song (Official Music Video)")
                    throw new InvalidOperationException("İki noktalı video başlığı testi başarısız.");
            }
            using(var spacedTitle=System.Text.Json.JsonDocument.Parse("""
                {"title":"Example Band Example Song (Official Music Video)","channel":"Example Band"}
                """))
            {
                if(AudioMetadata.FromWeb(spacedTitle.RootElement,"fallback").Title!="Example Song")
                    throw new InvalidOperationException("Ayraçsız sanatçı başlığı testi başarısız.");
            }
            if(SpotdlCatalog.Query(original with {Title="Track: Part II"})!="Artist - Track Part II"||
                SpotdlCatalog.Query(original with {Title="spotify:track:example"})!=null||
                AudioMetadata.StripArtistPrefix("Artistical Song","Artist",true)!="Artistical Song"||
                AudioMetadata.StripArtistPrefix("Artist Song","Artist",false)!="Artist Song")
                throw new InvalidOperationException("Katalog sorgusu ve başlık güvenliği testi başarısız.");
            var batchArgs=SpotdlCatalog.SaveArgs(new[]{"Artist - Track","Other - Song"},"out.spotdl","ffmpeg.exe");
            if(batchArgs[0]!="save"||batchArgs[1]!="Artist - Track"||batchArgs[2]!="Other - Song"||
                batchArgs.Count(a=>a=="--save-file")!=1||batchArgs.Contains("--preload")||
                ScrollStep(120)!=-28||ScrollStep(-30)!=7||Math.Abs(ScrollStep(1200))>84||
                VirtualizingPanel.GetScrollUnit(QueueList)!=ScrollUnit.Pixel||VirtualizingPanel.GetScrollUnit(SongResults)!=ScrollUnit.Pixel)
                throw new InvalidOperationException("Toplu metadata veya piksel kaydırma testi başarısız.");
            if(AudioMetadata.CleanWebTitle("Track (Official Music Video)")!="Track"||
                AudioMetadata.CleanWebTitle("Track [Official Audio] [Lyrics]")!="Track"||
                AudioMetadata.CleanWebTitle("Track (Live) (Official Video)")!="Track (Live)"||
                AudioMetadata.CleanWebTitle("Track (Remix)")!="Track (Remix)"||
                AudioMetadata.CleanWebTitle("Track (Sped Up)")!="Track (Sped Up)"||
                AudioMetadata.CleanWebTitle("Track (Acoustic)")!="Track (Acoustic)"||
                SpotdlCatalog.Select(spotCatalog,original with {Title="Track (Official Audio)"},181)==null)
                throw new InvalidOperationException("Video etiketi veya müzikal sürüm ayrımı başarısız.");
            string remastered=spotCatalog.Replace("\"name\":\"Track\"","\"name\":\"Track - Remastered 2021\"")
                .Replace("\"album_name\":\"Album\"","\"album_name\":\"Album (Remastered)\"");
            remastered=remastered.Replace("\"album_name\":\"Album (Remastered)\"","\"album_name\":\"Album (Remastered)\",\"album_artist\":\"Album Artist\",\"isrc\":\"USABC2600001\"");
            var edition=SpotdlCatalog.Choose(remastered,original with {Album="Album"},181);
            if(edition==null||!edition.CoverOnly||
                SpotdlCatalog.Choose(remastered,original,190)!=null||
                SpotdlCatalog.Choose(remastered,original with {Title="Track (Live)"},181)!=null||
                SpotdlCatalog.Choose(remastered.Replace("Remastered 2021","Remix"),original,181)!=null||
                SpotdlCatalog.Choose(spotCatalog,original,181)?.CoverOnly!=false)
                throw new InvalidOperationException("Remaster kapak eşleştirme testi başarısız.");
            var sourceTags=original with {Date="1991",Isrc="SOURCE-ID"};
            var remasterTags=SpotdlCatalog.ApplyRemasterAlbum(sourceTags,edition!.Track);
            var remasterArgs=remasterTags.TagArgs("input.mp3","output.mp3","cover.jpg");
            if(remasterTags.Album!="Album"||remasterTags.AlbumArtist!="Album Artist"||
                remasterTags.Title!=sourceTags.Title||remasterTags.Artist!=sourceTags.Artist||
                remasterTags.Date!="1991"||remasterTags.Isrc!="SOURCE-ID"||
                !remasterArgs.Contains("album=Album")||!remasterArgs.Contains("album_artist=Album Artist")||
                remasterArgs.Contains("ISRC=USABC2600001")||remasterArgs.Contains("date=2026-01-01")||
                SpotdlCatalog.ApplyRemasterAlbum(original with {Album="Known Album",AlbumArtist="Known Artist"},edition.Track).Album!="Known Album"||
                SpotdlCatalog.ApplyRemasterAlbum(original,edition.Track).Date!=null||
                SpotdlCatalog.ApplyRemasterAlbum(original,edition.Track).Isrc!=null||
                SpotdlCatalog.Apply(original,edition.Track).AlbumArtist!="Album Artist")
                throw new InvalidOperationException("Albüm ve albüm sanatçısı etiketi testi başarısız.");
            var diagnostics=new List<string>();
            if(SpotdlCatalog.Choose(spotCatalog,original,200,diagnostics.Add)!=null||
                !diagnostics.Any(x=>x.Contains("süre")&&x.Contains("200")))
                throw new InvalidOperationException("Metadata aday tanılama testi başarısız.");
            var exact=SpotdlCatalog.Select(spotCatalog,original,181);
            if(exact==null||SpotdlCatalog.Apply(original,exact.Value).Album!="Album"||
                SpotdlCatalog.Select(spotCatalog,original,190)!=null||
                SpotdlCatalog.Select(spotCatalog,original with {Title="Track (Remix)"},180)!=null||
                SpotdlCatalog.Select(spotCatalog,original with {Artist="Wrong"},180)!=null||
                SpotdlCatalog.Query(original with {Title="https://example.com"})!=null||
                SpotdlCatalog.SaveArgs("Artist - Track","out.spotdl","ffmpeg.exe")[0]!="save"||
                SpotdlCatalog.SaveArgs("Artist - Track","out.spotdl","ffmpeg.exe").Contains("--preload"))
                throw new InvalidOperationException("spotDL metadata-only eşleştirme testi başarısız.");
            AudioNamingPicker.SelectedIndex=2;
            if(SelectedNaming!=AudioNaming.TitleOnly)throw new InvalidOperationException("İsimlendirme seçimi yanlış.");
            AudioNamingPicker.SelectedIndex=0;
            var retryArgs=Engine.RetrySpotifyArgs(one,"input.spotdl","s","e","a",2);
            if(retryArgs[1]!="input.spotdl" || retryArgs[retryArgs.IndexOf("--threads")+1]!="1" ||
               retryArgs[retryArgs.IndexOf("--audio")+1]!="youtube")
                throw new InvalidOperationException("Adaptif tekrar ayarları doğrulanamadı.");
            using(var retryDoc=System.Text.Json.JsonDocument.Parse("{\"song_id\":\"2nhl9Eyda6d2Snj0wWWsyy\",\"download_url\":\"old\"}"))
                if(!Engine.RetryMetadata(retryDoc.RootElement,null).Contains("\"download_url\":null"))
                    throw new InvalidOperationException("Alternatif kaynak araması için URL temizlenmedi.");
            if(!spotTracker.Accept("BOXY_SP_RETRY {\"round\":1,\"total\":118,\"verified\":98,\"remaining\":20,\"current\":\"Tekrar\"}") ||
                spotJob.LiveReported!=98 || !Convert.ToString(ActivityDetail.ToolTip)!.Contains("Tekrar 1/2"))
                throw new InvalidOperationException("Tekrar ilerleme göstergesi doğrulanamadı.");
            spotJob.AddFailure("Deneme",one.Url,"Hata");
            if(!spotJob.ResolveFailure(spotJob.FailureEntries[0])||spotJob.HasFailures||spotJob.Completed!=1)
                throw new InvalidOperationException("Hata kaydı çözümleme başarısız.");
            FinishActivity("Test tamamlandı","1/1",100);
            App.WriteSmokeResult("PASS: queue, TV presets, icon, live progress, adaptive Spotify retry, manual matching and error resolution.");
            Application.Current.Shutdown(0);
        }
        catch(Exception ex)
        {
            App.WriteDiagnostic("Queue smoke test",ex);
            App.WriteSmokeResult("FAIL: "+ex);
            Application.Current.Shutdown(1);
        }
        finally { try { Directory.Delete(folder,true); } catch {} }
    }
    private static System.Collections.Generic.IEnumerable<ProgressBar> FindProgressBars(DependencyObject root)
    {
        if(root is ProgressBar p) yield return p;
        for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var bar in FindProgressBars(System.Windows.Media.VisualTreeHelper.GetChild(root,i)))yield return bar;
    }
    private void RemoveSelected(object sender, RoutedEventArgs e)
    {
        if (active == null && QueueList.SelectedItem is Job job) { jobs.Remove(job); RefreshQueue(); }
    }
    private void ClearDone(object sender, RoutedEventArgs e)
    {
        if (active != null) return;
        foreach (var job in jobs.Where(j => j.Status == "Tamamlandı").ToArray()) jobs.Remove(job);
        RefreshQueue();
    }
    private void RefreshQueue()
    {
        QueueCount.Text = "";
        EmptyState.Visibility = jobs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        StartButton.IsEnabled = active == null && jobs.Any(j => j.Status != "Tamamlandı");
    }
    private void Busy(bool state)
    {
        AddButton.IsEnabled = RemoveButton.IsEnabled = ClearButton.IsEnabled = UpdateButton.IsEnabled = SongSearchButton.IsEnabled = !state;
        SongQuery.IsEnabled=!state;SongResults.IsEnabled=!state;RefreshSongSelection();
        StopButton.IsEnabled = state;
        RefreshQueue();
    }
    private void Report(string message)
    {
        AppendLog(message);
        StatusText.Text = message.Length > 80 ? message[..80] + "…" : message;
    }
    private void LogExpanded(object sender,RoutedEventArgs e)
    {
        if(Log==null)return;
        int length=Math.Min(fullLog.Length,100000);
        Log.Text=fullLog.ToString(fullLog.Length-length,length);
        Log.ScrollToEnd();
    }
    private void AppendLog(string line)
    {
        string entry=$"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}";
        fullLog.Append(entry);
        if(LogExpander.IsExpanded)
        {
            bool follow=Log.VerticalOffset>=Log.ExtentHeight-Log.ViewportHeight-12;
            if(Log.Text.Length>150000&&follow)Log.Text=Log.Text[^100000..];
            Log.AppendText(entry);
            if(follow)Log.ScrollToEnd();
        }
    }
    private sealed class ScrollState { public long Last; public double Target; }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer,ScrollState> scrollStates=new();
    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if(root is ScrollViewer viewer)return viewer;
        if(root is not System.Windows.Media.Visual)return null;
        for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);i++)
        {
            var found=FindScrollViewer(System.Windows.Media.VisualTreeHelper.GetChild(root,i));
            if(found!=null)return found;
        }
        return null;
    }
    internal static double ScrollStep(int delta)=>Math.Clamp(-delta/120.0*28,-84,84);
    private void GentleScroll(object sender,System.Windows.Input.MouseWheelEventArgs e)
    {
        if(sender is not DependencyObject root||e.Delta==0)return;
        // Keep a single vertical scrolling owner for the settings pane. Closed
        // combo boxes and text fields must not consume touchpad wheel events.
        // An open dropdown retains its normal scrolling behavior.
        if(sender==OptionsScroll)
        {
            for(DependencyObject? node=e.OriginalSource as DependencyObject;node!=null&&node!=root;)
            {
                if(node is ComboBox { IsDropDownOpen:true })return;
                node=node is FrameworkContentElement f?f.Parent:
                    node is System.Windows.Media.Visual?System.Windows.Media.VisualTreeHelper.GetParent(node):null;
            }
        }
        var viewer=FindScrollViewer(root);
        if(viewer==null)return;
        if(viewer.ScrollableHeight<=0){if(sender==OptionsScroll)e.Handled=true;return;}
        var state=scrollStates.GetOrCreateValue(viewer);
        long now=Environment.TickCount64;
        if(now-state.Last>160)state.Target=viewer.VerticalOffset;
        state.Last=now;
        state.Target=Math.Clamp(state.Target+ScrollStep(e.Delta),0,viewer.ScrollableHeight);
        viewer.ScrollToVerticalOffset(state.Target);
        e.Handled=true;
    }
    private bool downloadAnimationActive;
    private void SetDownloadAnimation(bool running)
    {
        if(downloadAnimationActive==running)return;
        downloadAnimationActive=running;
        ActivityArrowOffset.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,null);
        ActivityArrowOffset.Y=0;
        if(running&&SystemParameters.ClientAreaAnimation)
        {
            var motion=new System.Windows.Media.Animation.DoubleAnimation(-3,3,TimeSpan.FromMilliseconds(380))
            {
                AutoReverse=true,RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever,
                EasingFunction=new System.Windows.Media.Animation.SineEase{EasingMode=System.Windows.Media.Animation.EasingMode.EaseInOut}
            };
            ActivityArrowOffset.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,motion);
        }
    }
    private void EngineLog(string line) => Dispatcher.InvokeAsync(() => AppendLog(line));
    private void SetActivity(Job job,int position,int total)
    {
        if(activityJob!=null)activityJob.PropertyChanged-=ActivityChanged;
        activityJob=job; activityPosition=position; activityTotal=total;
        job.PropertyChanged+=ActivityChanged;
        ActivityBubble.Visibility=Visibility.Visible;
        SetDownloadAnimation(true);
        RefreshActivity();
    }
    private void ActivityChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(Dispatcher.CheckAccess()) RefreshActivity();
        else Dispatcher.InvokeAsync(RefreshActivity);
    }
    private void RefreshActivity()
    {
        var job=activityJob;
        if(job==null)return;
        string ordinal=job.LiveReported.HasValue
            ? $"Motor: {job.LiveReported}/{(job.Total>0?job.Total.ToString():"?")} tamamladı"
            : job.Total>0 && job.CurrentIndex>0 ? $"Parça / video {job.CurrentIndex}/{job.Total}" : "Liste bilgileri alınıyor";
        ActivityHeading.Text=job.CollectionTitle;
        ActivityHeading.ToolTip=ActivityHeading.Text;
        ActivityDetail.Text=job.Total>1?job.CurrentTitle+" · "+job.Status:job.Status;
        ActivityDetail.ToolTip=$"{ordinal} · {job.CurrentTitle} · {job.TransferText}";
        ActivityPercent.Text=job.CurrentPercent;
        ActivityProgress.IsIndeterminate=job.Indeterminate;
        ActivityProgress.Value=job.Progress;
    }
    private void FinishActivity(string title,string detail,double progress)
    {
        if(activityJob!=null)activityJob.PropertyChanged-=ActivityChanged;
        activityJob=null;
        SetDownloadAnimation(false);
        ActivityBubble.Visibility=Visibility.Visible;
        ActivityHeading.Text=title; ActivityHeading.ToolTip=title;
        ActivityDetail.Text=detail; ActivityDetail.ToolTip=detail;
        ActivityProgress.IsIndeterminate=false;
        ActivityProgress.Value=Math.Clamp(progress,0,100);
        ActivityPercent.Text=$"%{ActivityProgress.Value:0}";
    }
    private async void StartDownloads(object sender, RoutedEventArgs e)
    {
        if(active!=null)return;
        var pending=jobs.Where(j=>j.Status!="Tamamlandı" && !j.HasFailures).ToArray();
        if(pending.Length==0)
        {
            ShowFailureReport(jobs);
            return;
        }
        await RunDownloadsAsync(pending);
    }
    private async Task RunDownloadsAsync(Job[] pending)
    {
        if(active!=null || pending.Length==0)return;
        using var cts = new CancellationTokenSource(); active = cts; Busy(true);
        using var catalogCts=CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        Task<string?>? catalogBatch=null;
        try
        {
            StatusText.Text = "Motorlar kontrol ediliyor…";
            FinishActivity("İndirme hazırlanıyor","Motorlar kontrol ediliyor",0);
            ActivityProgress.IsIndeterminate=true; ActivityPercent.Text="—";
            SetDownloadAnimation(true);
            await Engine.InstallAsync(false, EngineLog, cts.Token);
            using var session=pending.Any(j=>Engine.IsSpotify(j.Url)||Engine.IsYoutubeVideo(j.Url)) && hasStoredSession ? SessionVault.Open() : null;
            if(session!=null)AppendLog("Kayıtlı yerel oturum dosyası açıldı.");
            for(int position=0;position<pending.Length;position++)
            {
                cts.Token.ThrowIfCancellationRequested();
                var job=pending[position];
                if(job.PrefetchedCatalog==null&&Engine.CanPrefetchSearchCatalog(job))
                {
                    if(catalogBatch!=null)await catalogBatch;
                    catalogBatch=Engine.BeginSearchCatalogBatch(pending.Skip(position).TakeWhile(Engine.CanPrefetchSearchCatalog).Take(5).ToArray(),EngineLog,catalogCts.Token);
                }
                if(Engine.IsSpotify(job.Url)||Engine.IsYoutubeVideo(job.Url))job.CookieFile=session?.Path;
                job.ResetProgress(); job.Status = "Bilgiler alınıyor";
                SetActivity(job,position+1,pending.Length);
                StatusText.Text = job.Source + " · İndiriliyor";
                try
                {
                    var tracker = new QueueProgress(job);
                    await Engine.RunAsync(job, line => Dispatcher.Invoke(() => {
                        if (!tracker.Accept(line)) AppendLog(line);
                    }), cts.Token);
                    if (job.Total > job.Completed + job.Failed)
                        job.AddFailure("Kimliği bildirilmeyen öğeler",job.Url,$"{job.Total-job.Completed-job.Failed} öğe için sonuç doğrulanamadı.");
                    if (job.Completed == 0 && job.Failed == 0) throw new IOException("Motor tamamlanmış dosya bildirmedi.");
                    job.Status = job.HasFailures ? "Eksik / hata" : "Tamamlandı";
                    job.Indeterminate = false;
                    job.TransferText = job.Failed > 0 ? "Bazı öğeler indirilemedi." : "İşlem tamamlandı.";
                    if (job.Failed == 0 && job.Total > 0 && job.Completed == job.Total) job.Progress = 100;

                }
                catch (OperationCanceledException) { job.Status = "Durduruldu"; throw; }
                catch (Exception ex) {
                    if (!job.HasFailures) job.AddFailure(job.CollectionTitle,job.Url,ex.Message);
                    job.Status = "Eksik / hata"; job.TransferText="İndirilemeyenler listesine bak."; AppendLog(ex.Message);
                }
                finally
                {
                    if(retryOrigins.Remove(job,out var origin) && job.Status=="Tamamlandı" && origin.Parent.ResolveFailure(origin.Failure))
                    {
                        origin.Parent.TransferText="Yeniden denenen parça doğrulandı.";
                        if(!origin.Parent.HasFailures && origin.Parent.Completed>=origin.Parent.Total)
                            origin.Parent.Status="Tamamlandı";
                    }
                    job.LiveReported=null; job.Indeterminate = false; job.OverallUnknown = false; RefreshQueue();
                }
                if(job.FailureEntries.Any(f=>Engine.IsAuthenticationError(f.Reason)) &&
                    pending.Skip(position+1).Any(j=>Engine.IsSpotify(j.Url)||Engine.IsYoutubeVideo(j.Url)))
                {
                    AppendLog("YouTube doğrulama istedi; kalan kuyruk öğeleri beklemede bırakıldı. Erişim doğrulandıktan sonra devam et.");
                    break;
                }
            }
            StatusText.Text = pending.Any(j => j.HasFailures) ? "İşlem bitti · İndirilemeyen öğeler var" : "İndirmeler tamamlandı";
        }
        catch (OperationCanceledException) { Report("İşlem durduruldu."); }
        catch (Exception ex) { Report(ex.Message); }
        finally {
            catalogCts.Cancel();
            if(catalogBatch!=null)
                try{await catalogBatch;}catch(OperationCanceledException){}catch(Exception ex){AppendLog("Metadata: "+ex.Message);}
            foreach(var job in pending){job.CookieFile=null;job.PrefetchedCatalog=null;}
            active = null; Busy(false);
            int finished=pending.Count(j=>j.Status=="Tamamlandı");
            int failures=pending.Sum(j=>j.Failed);
            string endTitle=cts.IsCancellationRequested?"İndirme durduruldu":finished==pending.Length?"İndirmeler tamamlandı":"İndirme oturumu sona erdi";
            FinishActivity(endTitle,failures>0?"İndirilemeyenleri Hatalar bölümünden görebilirsin.":"İşlem sona erdi.",100d*finished/pending.Length);
            var affected=pending.Where(j=>j.HasFailures).ToArray();
            if (affected.Length>0) ShowFailureReport(affected);
        }
    }
    private void StopDownloads(object sender, RoutedEventArgs e)
    {
        active?.Cancel(); StopButton.IsEnabled = false; StatusText.Text = "Durduruluyor…";
    }
    private async void UpdateEngines(object sender, RoutedEventArgs e)
    {
        if (active != null) return;
        using var cts = new CancellationTokenSource(); active = cts; Busy(true);
        try { StatusText.Text = "Motorlar güncelleniyor…"; await Engine.InstallAsync(true, EngineLog, cts.Token); Report("Motorlar güncel."); }
        catch (OperationCanceledException) { Report("Güncelleme durduruldu."); }
        catch (Exception ex) { Report(ex.Message); }
        finally { active = null; Busy(false); }
    }
}

public sealed class Job : INotifyPropertyChanged
{
    public string Url { get; }
    public string Format { get; }
    public string Quality { get; }
    public string Folder { get; }
    public bool Playlist { get; }
    public string Source => Engine.IsSpotify(Url) ? "Spotify · spotDL" : "Web · yt-dlp";
    public VideoSettings? Video { get; }
    public string? ManualSource { get; }
    internal string? CookieFile { get; set; }
    internal AudioNaming Naming {get;set;}=AudioNaming.ArtistTitle;
    internal MetadataSource Metadata {get;set;}=MetadataSource.SpotdlOnly;
    internal SongSearchResult? SearchMetadata {get;set;}
    internal CatalogPrefetch? PrefetchedCatalog {get;set;}
    public string Details => $"{Source}  ·  {Format}  ·  {Quality}" + (Video==null?"":$"  ·  {Video.Codec}  ·  {Video.Fps} FPS  ·  {Video.AudioCodec}");
    private string status = "Bekliyor", collectionTitle = "Bağlantı", currentTitle = "—", transferText = "Bekliyor";
    private double progress;
    private bool indeterminate, overallUnknown, estimated;
    private int total, completed, failed, currentIndex;
    private int? liveReported;
    public int? LiveReported { get=>liveReported; set { liveReported=value; Changed(nameof(LiveReported)); UpdateCounts(); } }
    public int CurrentIndex { get => currentIndex; set { currentIndex=Math.Max(0,value); Changed(nameof(CurrentIndex)); } }
    public ObservableCollection<FailureEntry> FailureEntries { get; } = new();
    public bool HasFailures => FailureEntries.Count>0;
    public string FailureButtonText => $"⚠ {FailureEntries.Count} kayıt · İndirilemeyenleri göster";
    public string FailureReport => string.Join(Environment.NewLine+Environment.NewLine,FailureEntries.Select((f,i)=>$"{i+1}. {f.Title}{Environment.NewLine}Bağlantı: {f.Url}{Environment.NewLine}Neden: {f.Reason}"));
    public void AddFailure(string title,string url,string reason)
    {
        FailureEntries.Add(new FailureEntry(title,url,reason)); Failed++;
        Changed(nameof(HasFailures)); Changed(nameof(FailureButtonText)); Changed(nameof(FailureReport));
    }
    public bool ResolveFailure(FailureEntry failure)
    {
        if(!FailureEntries.Remove(failure))return false;
        Failed--; Completed++;
        Changed(nameof(HasFailures)); Changed(nameof(FailureButtonText)); Changed(nameof(FailureReport));
        return true;
    }
    public string Status { get => status; set { status = value; Changed(nameof(Status)); UpdateQueueDisplay(); } }
    public string CollectionTitle { get => collectionTitle; set { collectionTitle = value; Changed(nameof(CollectionTitle)); } }
    public string CurrentTitle { get => currentTitle; set { currentTitle = value; Changed(nameof(CurrentTitle)); } }
    public string TransferText { get => transferText; set { transferText = value; Changed(nameof(TransferText)); } }
    public double Progress { get => progress; set { progress = double.IsFinite(value) ? Math.Clamp(value, 0, 100) : 0; Changed(nameof(Progress)); Changed(nameof(CurrentPercent)); UpdateQueueDisplay(); } }
    public bool Indeterminate { get => indeterminate; set { indeterminate = value; Changed(nameof(Indeterminate)); Changed(nameof(CurrentPercent)); UpdateQueueDisplay(); } }
    public bool Estimated { get => estimated; set { estimated = value; Changed(nameof(CurrentPercent)); } }
    public bool OverallUnknown { get => overallUnknown; set { overallUnknown = value; Changed(nameof(OverallUnknown)); } }
    public int Total { get => total; set { total = Math.Max(0,value); UpdateCounts(); } }
    public int Completed { get => completed; set { completed = Math.Max(0,value); UpdateCounts(); } }
    public int Failed { get => failed; set { failed = Math.Max(0,value); UpdateCounts(); } }
    public string CountText => LiveReported.HasValue ? $"Motor: {LiveReported}/{(Total>0?Total.ToString():"?")} · doğrulama bekleniyor" : Total > 0 ? $"{Completed} / {Total} tamamlandı" + (Failed > 0 ? $" · {Failed} hata" : "") : $"{Completed} tamamlandı · Toplam bilinmiyor";
    public double OverallProgress => Total > 0 ? Math.Min(100, 100.0 * (LiveReported??Completed) / Total) : 0;
    public string OverallText => Total > 0 ? (LiveReported.HasValue?"≈ ":"")+$"%{OverallProgress:0}" : "—";
    public string CurrentPercent => Indeterminate ? "—" : (Estimated ? "≈ " : "") + $"%{Progress:0}";
    public Job(string url, string format, string quality, string folder, bool playlist, VideoSettings? video=null,string? manualSource=null)
    {
        (Url, Format, Quality, Folder, Playlist) = (url, format, quality, folder, playlist);
        Video=video; ManualSource=manualSource;
        CollectionTitle = Source;
    }
    public void ResetProgress()
    {
        FailureEntries.Clear(); Changed(nameof(HasFailures)); Changed(nameof(FailureButtonText)); Changed(nameof(FailureReport));
        LiveReported=null;
        Total = Completed = Failed = CurrentIndex = 0; Progress = 0; Indeterminate = OverallUnknown = true; Estimated = false;
        CurrentTitle = "Bilgiler alınıyor…"; TransferText = "Bağlantı çözümleniyor";
    }
    public double QueueProgressValue => Status=="Tamamlandı"?100:Total>1?OverallProgress:Progress;
    public bool QueueProgressUnknown => Status!="Bekliyor"&&Status!="Tamamlandı"&&!HasFailures&&Indeterminate;
    public string QueueProgressText => Status=="Bekliyor"?"":Status=="Tamamlandı"?"":HasFailures?"":QueueProgressUnknown?"":$"%{QueueProgressValue:0}";
    private void UpdateQueueDisplay()
    {
        Changed(nameof(QueueProgressValue));Changed(nameof(QueueProgressUnknown));Changed(nameof(QueueProgressText));
    }
    private void UpdateCounts()
    {
        UpdateQueueDisplay();
        Changed(nameof(CountText)); Changed(nameof(OverallProgress)); Changed(nameof(OverallText));
        if (Total > 0) OverallUnknown = false;
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}

public sealed record FailureEntry(string Title,string Url,string Reason);
