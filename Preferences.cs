using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace MediaDownloader;
internal static class Preferences
{
    private static string PathFor(string name)=>Path.Combine(Engine.Root,name+".txt");
    private static string? Read(string name){try{return File.ReadAllText(PathFor(name)).Trim();}catch{return null;}}
    private static void Save(string name,string value){try{Directory.CreateDirectory(Engine.Root);File.WriteAllText(PathFor(name),value);}catch{}}
    internal static bool English {get;private set;}
    internal static int Theme {get=>int.TryParse(Read("theme"),out int i)?Math.Clamp(i,0,2):0;set=>Save("theme",Math.Clamp(value,0,2).ToString());}
    internal static void ApplyTheme(int index)=>Application.Current.ThemeMode=index switch {1=>ThemeMode.Light,2=>ThemeMode.Dark,_=>ThemeMode.System};
    internal static void Initialize(bool smoke)
    {
        if(smoke){English=false;return;}
        string? lang=Read("language");
        if(lang!="tr"&&lang!="en")
        {
            var app=Application.Current;
            var previous=app.ShutdownMode;
            app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            try{SelectLanguage(null);lang=Read("language");}
            finally{app.MainWindow=null;app.ShutdownMode=previous;}
        }
        English=lang=="en";
        ApplyTheme(Theme);
    }
    internal static Window CreateLanguageDialog(Window? owner,Action<string> choose)
    {
        var dialog=new Window
        {
            Title="Media Downloader · Language / Dil",
            Width=Math.Min(440,Math.Max(220,SystemParameters.WorkArea.Width-32)),
            SizeToContent=SizeToContent.Height,
            MaxHeight=Math.Max(180,SystemParameters.WorkArea.Height-32),
            ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,
            FontFamily=new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize=14,
            WindowStartupLocation=owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner
        };
        if(owner!=null)dialog.Owner=owner;
        var panel=new StackPanel{Margin=new Thickness(24)};
        panel.Children.Add(new TextBlock
        {
            Text="Choose language / Dil seçin",FontSize=20,FontWeight=FontWeights.SemiBold,
            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,20)
        });
        var tr=new Button{Content="Türkçe",MinHeight=44,HorizontalAlignment=HorizontalAlignment.Stretch,
            Margin=new Thickness(0,0,0,10),Padding=new Thickness(12,8,12,8)};
        var en=new Button{Content="English",MinHeight=44,HorizontalAlignment=HorizontalAlignment.Stretch,
            Padding=new Thickness(12,8,12,8)};
        tr.Click+=(_,_)=>choose("tr");
        en.Click+=(_,_)=>choose("en");
        panel.Children.Add(tr);panel.Children.Add(en);
        dialog.Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        return dialog;
    }
    internal static bool SelectLanguage(Window? owner)
    {
        Window? dialog=null;
        dialog=CreateLanguageDialog(owner,lang=>{Save("language",lang);dialog!.DialogResult=true;});
        return dialog.ShowDialog()==true;
    }
    internal static void VerifyLanguageDialog(Window owner)
    {
        var dialog=CreateLanguageDialog(owner,_=>{});
        try
        {
            dialog.Show();
            dialog.UpdateLayout();
            var scroll=(ScrollViewer)dialog.Content;
            var panel=(StackPanel)scroll.Content;
            if(panel.Children.Count!=3||panel.Children[1] is not Button tr||panel.Children[2] is not Button en||
                tr.ActualHeight<44||en.ActualHeight<44||tr.ActualWidth<=0||en.ActualWidth<=0)
                throw new InvalidOperationException("Language dialog buttons did not lay out.");
            if(SystemParameters.WorkArea.Height>=400&&scroll.ScrollableHeight>1)
                throw new InvalidOperationException("Language dialog content is clipped.");
        }
        finally{dialog.Close();}
    }
    private static readonly Dictionary<string,string> EnglishText=new(StringComparer.Ordinal)
    {
        ["Media Downloader logosu"]="Media Downloader logo",
        ["Kerem Özmen tarafından geliştirildi  ·  v2.0.1"]="Developed by Kerem Özmen  ·  v2.0.1",
        ["Canlı indirme bildirimi"]="Download activity",
        ["İndirme hazırlanıyor"]="Preparing download",
        ["Bilgiler alınıyor…"]="Fetching information…",
        ["Tema"]="Theme",
        ["Sistem"]="System",
        ["Açık"]="Light",
        ["Koyu"]="Dark",
        ["Ara"]="Search",
        ["Gizle"]="Hide",
        ["Sonuçlar"]="Results",
        ["Şarkı ara"]="Search songs",
        ["Şarkı veya sanatçı adı"]="Song or artist",
        ["Sanatçı veya şarkı adını yazıp Enter'a bas. YouTube sonuçları."]="Search by artist or song.",
        ["Şarkı arama sonuçları"]="Song results",
        ["Tümünü seç"]="Select all",
        ["Seçimi temizle"]="Clear selection",
        ["Kaynağı aç"]="Open source",
        ["0 seçili"]="0 selected",
        ["Seçilenleri kuyruğa ekle"]="Add selected to queue",
        ["Yeni indirme"]="New download",
        ["01   Bağlantılar"]="01   Links",
        ["Spotify, YouTube veya desteklenen diğer siteler. Her satıra bir bağlantı ekle."]="One link per line.",
        ["Medya bağlantıları"]="Media links",
        ["Panodan yapıştır"]="Paste",
        ["Temizle"]="Clear",
        ["02   Çıktı ayarları"]="02   Output settings",
        ["İndirme türü"]="Media type",
        ["♫  Ses / müzik"]="♫  Audio / music",
        ["Ses formatı"]="Audio format",
        ["Video formatı"]="Video format",
        ["Dosya formatı"]="File format",
        ["Ses kalitesi"]="Audio quality",
        ["Maks. çözünürlük"]="Max resolution",
        ["Kalite veya çözünürlük"]="Quality or resolution",
        ["Ses dosyası isimlendirme"]="Audio filenames",
        ["Sanatçı - Şarkı"]="Artist - Title",
        ["Şarkı - Sanatçı"]="Title - Artist",
        ["Yalnızca şarkı adı"]="Title only",
        ["Kaynağın orijinal başlığı"]="Original title",
        ["Video uyumluluğu"]="Video compatibility",
        ["Video hazır profili"]="Video preset",
        ["FFmpeg ile yeniden kodla"]="Re-encode with FFmpeg",
        ["Video codec"]="Video codec",
        ["Kare hızı"]="Frame rate",
        ["H.264 profil"]="H.264 profile",
        ["H264 profil"]="H.264 profile",
        ["H.264 seviye"]="H.264 level",
        ["H264 seviye"]="H.264 level",
        ["Piksel formatı / bit derinliği"]="Pixel format / bit depth",
        ["Piksel formatı"]="Pixel format",
        ["Ses codec"]="Audio codec",
        ["Video ses codec"]="Video audio codec",
        ["Ses bitrate (kbps)"]="Audio bitrate (kbps)",
        ["Video ses bitrate"]="Video audio bitrate",
        ["Örnekleme (Hz)"]="Sample rate (Hz)",
        ["Video ses örnekleme"]="Video sample rate",
        ["Ses kanalları"]="Audio channels",
        ["Video ses kanalları"]="Video audio channels",
        ["YouTube oturumu (isteğe bağlı)"]="YouTube session (optional)",
        ["Oturum dosyası seç / değiştir"]="Select / replace session file",
        ["Kaldır"]="Remove",
        ["Oturum yok"]="No session",
        ["Oturum kayıtlı"]="Session saved",
        ["YouTube oynatma listesinin tamamını indir"]="Entire YouTube playlist",
        ["03   Kayıt konumu"]="03   Save location",
        ["Kayıt klasörü"]="Output folder",
        ["Gözat"]="Browse",
        ["＋  Kuyruğa ekle"]="＋  Add to queue",
        ["İndirme kuyruğu"]="Download queue",
        ["Hataları göster"]="Show errors",
        ["Kuyruk henüz boş"]="Queue is empty",
        ["Bağlantıları ekle ve indirmeye başla."]="Add links to get started.",
        ["Seçileni kaldır"]="Remove selected",
        ["Tamamlananları temizle"]="Clear completed",
        ["Hatalar"]="Errors",
        ["▶  İndirmeyi başlat"]="▶  Start downloads",
        ["■  Durdur"]="■  Stop",
        ["İşlem günlüğü"]="Activity log",
        ["Logları kopyala"]="Copy log",
        ["Ayrıntılı kayıt"]="Detailed log",
        ["Hazır"]="Ready",
        ["Klasörü aç"]="Open folder",
        ["Motorları güncelle"]="Update engines",
        ["En iyi"]="Best",
        ["Otomatik"]="Auto",
        ["Kaynak"]="Source",
        ["Özel / elle ayarla"]="Custom",
        ["Eski TV · MP4 720p / 30 FPS"]="Older TV · MP4 720p / 30 FPS",
        ["Eski TV · MP4 720p / 25 FPS"]="Older TV · MP4 720p / 25 FPS",
        ["Çok eski TV · AVI / Xvid 480p"]="Legacy TV · AVI / Xvid 480p",
        ["Eski TV · MPEG-2 576p / 25 FPS"]="Older TV · MPEG-2 576p / 25 FPS",
        ["Bekliyor"]="Queued",
        ["Bilgiler alınıyor"]="Fetching information",
        ["İndiriliyor"]="Downloading",
        ["Tamamlandı"]="Completed",
        ["Eksik / hata"]="Incomplete / error",
        ["Durduruldu"]="Stopped",
        ["Motorlar kontrol ediliyor…"]="Checking engines…",
        ["Motorlar kontrol ediliyor"]="Checking engines",
        ["İndirmeler tamamlandı"]="Downloads complete",
        ["İndirme durduruldu"]="Download stopped",
        ["İndirme oturumu sona erdi"]="Download session ended",
        ["İşlem sona erdi."]="Finished.",
        ["İndirilemeyenleri Hatalar bölümünden görebilirsin."]="See Errors for failed items.",
        ["İşlem bitti · İndirilemeyen öğeler var"]="Finished · Some items failed",
        ["Şarkı aranıyor…"]="Searching…",
        ["Arama tamamlandı"]="Search complete",
        ["Arama durduruldu."]="Search stopped.",
        ["Arama durduruldu"]="Search stopped",
        ["Arama başarısız"]="Search failed",
        ["Durduruluyor…"]="Stopping…",
        ["Motorlar güncelleniyor…"]="Updating engines…",
        ["Motorlar güncel."]="Engines are up to date.",
        ["Yeni dil sonraki açılışta uygulanır."]="The new language takes effect next time you open the app.",
        ["Kuyruğa eklendi."]="Added to queue.",
        ["Seçilenler zaten kuyrukta."]="Already queued.",
        ["TV profili uygulandı; istersen değerleri değiştirebilirsin."]="TV preset applied.",
        ["Tüm oturum logları kopyalandı."]="Session log copied.",
        ["Çözünürlük üst sınırdır."]="Maximum resolution.",
        ["Çıkış formatı kaynak kalitesini artırmaz."]="Output format cannot improve source quality.",
        ["Oturum dosyası"]="Session file",
        ["Oturum güvenliği"]="Session security",
        ["İndirme sürüyor"]="Download in progress",
        ["Önce çalışan işlemi durdur."]="Stop the current operation first.",
        ["Önce çalışan indirmeyi durdur."]="Stop the current download first.",
        ["Kuyruğa eklenemedi"]="Could not add to queue",
        ["İndirilemeyenler"]="Failed downloads",
        ["Tekrar deneme"]="Retry",
        ["Kopyalandı"]="Copied",
        ["Kopyala"]="Copy",
        ["Kaydet"]="Save",
        ["Kapat"]="Close",
        ["İptal"]="Cancel",
        ["Yeniden dene"]="Retry",
    };
    internal static string T(string value)=>English&&EnglishText.TryGetValue(value,out string? result)?result:value;
    internal static string Bi(string tr,string en)=>English?en:tr;
    internal static void TranslateTree(DependencyObject root)
    {
        if(!English)return;
        if(root is TextBlock tb&&!BindingOperations.IsDataBound(tb,TextBlock.TextProperty))tb.Text=T(tb.Text);
        if(root is ContentControl cc&&cc.Content is string content&&!BindingOperations.IsDataBound(cc,ContentControl.ContentProperty))cc.Content=T(content);
        if(root is HeaderedContentControl hc&&hc.Header is string header)hc.Header=T(header);
        if(root is FrameworkElement fe&&fe.ToolTip is string tip)fe.ToolTip=T(tip);
        var name=System.Windows.Automation.AutomationProperties.GetName(root);
        if(!string.IsNullOrEmpty(name)&&!BindingOperations.IsDataBound(root,System.Windows.Automation.AutomationProperties.NameProperty))
            System.Windows.Automation.AutomationProperties.SetName(root,T(name));
        if(root is ComboBox cb&&cb.ItemsSource!=null)cb.ItemTemplate=(DataTemplate)cb.FindResource("TranslatedChoice");
        foreach(object child in LogicalTreeHelper.GetChildren(root))if(child is DependencyObject node)TranslateTree(node);
    }
}
public sealed class DisplayTranslation:IValueConverter
{
    public object Convert(object value,Type targetType,object parameter,CultureInfo culture)=>value is string text?Preferences.T(text):value;
    public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)=>Binding.DoNothing;
}
