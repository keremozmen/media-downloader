using System;
using System.Collections.ObjectModel;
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

namespace Boxy;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<Job> jobs = new();
    private CancellationTokenSource? active;
    private bool ready;
    private static readonly string SettingsPath = Path.Combine(Engine.Root, "folder.txt");

    public MainWindow()
    {
        InitializeComponent();
        QueueList.ItemsSource = jobs;
        Folder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        try { if (File.Exists(SettingsPath)) Folder.Text = File.ReadAllText(SettingsPath); } catch { }
        ready = true;
        MediaKind.SelectedIndex = 0;
        RefreshQueue();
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
        FormatPicker.ItemsSource = MediaKind.SelectedIndex == 1 ? new[] { "MP4", "MKV", "WEBM" } : new[] { "MP3", "M4A", "OPUS", "FLAC", "WAV" };
        FormatPicker.SelectedIndex = 0;
    }
    private void FormatChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || FormatPicker.SelectedItem is not string format) return;
        bool video = Engine.IsVideo(format);
        bool lossless = format is "FLAC" or "WAV";
        QualityLabel.Text = video ? "Maksimum çözünürlük" : "Ses kalitesi";
        QualityPicker.ItemsSource = video ? new[] {"En iyi", "2160p", "1440p", "1080p", "720p", "480p", "360p"} :
            lossless ? new[] {"En iyi"} : new[] {"En iyi", "320 kbps", "256 kbps", "192 kbps", "128 kbps"};
        QualityPicker.SelectedIndex = 0;
        QualityHint.Text = video ? "Çözünürlük üst sınırdır; kaynakta olmayan çözünürlük oluşturulmaz." :
            "Spotify, eşleşen YouTube sesini kullanır. WAV / FLAC dönüşümü kaynak kalitesini artırmaz.";
    }
    private void PasteLinks(object sender, RoutedEventArgs e)
    {
        try { if (Clipboard.ContainsText()) { Links.AppendText((string.IsNullOrWhiteSpace(Links.Text) ? "" : Environment.NewLine) + Clipboard.GetText()); Links.ScrollToEnd(); } }
        catch (Exception ex) { Report(ex.Message); }
    }
    private void ClearLinks(object sender, RoutedEventArgs e) => Links.Clear();
    private void ClearLog(object sender, RoutedEventArgs e) => Log.Clear();
    private void BrowseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Kayıt klasörü seç" };
        if (Directory.Exists(Folder.Text)) dialog.InitialDirectory = Folder.Text;
        if (dialog.ShowDialog(this) == true) { Folder.Text = dialog.FolderName; SaveFolder(); }
    }
    private void SaveFolder()
    {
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
            string path = Path.GetFullPath(Folder.Text.Trim());
            if (string.IsNullOrWhiteSpace(Folder.Text)) throw new ArgumentException("Kayıt klasörünü seç.");
            var urls = Links.Text.Split(new[] {'\r','\n'}, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToArray();
            if (urls.Length == 0) throw new ArgumentException("En az bir bağlantı gir.");
            string format = (string)FormatPicker.SelectedItem, quality = (string)QualityPicker.SelectedItem;
            var batch = urls.Select(url => new Job(url, format, quality, path, Playlist.IsChecked == true)).ToArray();
            foreach (var job in batch) Engine.Validate(job);
            Directory.CreateDirectory(path);
            foreach (var job in batch) jobs.Add(job);
            SaveFolder(); Links.Clear(); RefreshQueue();
            StatusText.Text = batch.Length + " öğe eklendi";
        }
        catch (Exception ex) { Report(ex.Message); }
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
        QueueCount.Text = $"{jobs.Count} öğe · {jobs.Count(j => j.Status == "Tamamlandı")} tamamlandı";
        EmptyState.Visibility = jobs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        StartButton.IsEnabled = active == null && jobs.Any(j => j.Status != "Tamamlandı");
    }
    private void Busy(bool state)
    {
        AddButton.IsEnabled = RemoveButton.IsEnabled = ClearButton.IsEnabled = UpdateButton.IsEnabled = !state;
        StopButton.IsEnabled = state;
        RefreshQueue();
    }
    private void Report(string message)
    {
        AppendLog(message);
        StatusText.Text = message.Length > 80 ? message[..80] + "…" : message;
    }
    private void AppendLog(string line)
    {
        if (Log.Text.Length > 150000) Log.Text = Log.Text[^100000..];
        Log.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}"); Log.ScrollToEnd();
    }
    private void EngineLog(string line) => Dispatcher.InvokeAsync(() => AppendLog(line));
    private async void StartDownloads(object sender, RoutedEventArgs e)
    {
        if (active != null) return;
        var pending = jobs.Where(j => j.Status != "Tamamlandı").ToArray();
        if (pending.Length == 0) return;
        using var cts = new CancellationTokenSource(); active = cts; Busy(true);
        try
        {
            StatusText.Text = "Motorlar kontrol ediliyor…";
            await Engine.InstallAsync(false, EngineLog, cts.Token);
            foreach (var job in pending)
            {
                cts.Token.ThrowIfCancellationRequested();
                job.Status = "İndiriliyor"; job.Progress = 0; job.Indeterminate = true;
                StatusText.Text = job.Source + " · İndiriliyor";
                try
                {
                    await Engine.RunAsync(job, line => Dispatcher.InvokeAsync(() => {
                        AppendLog(line);
                        if (!Engine.IsSpotify(job.Url))
                        {
                            var m = Regex.Match(line, @"\[download\]\s+(\d+(?:\.\d+)?)%");
                            if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
                            { job.Indeterminate = false; job.Progress = Math.Clamp(p, 0, 100); }
                        }
                    }), cts.Token);
                    job.Status = "Tamamlandı"; job.Progress = 100;
                }
                catch (OperationCanceledException) { job.Status = "Durduruldu"; throw; }
                catch (Exception ex) { job.Status = "Hata"; AppendLog(ex.Message); }
                finally { job.Indeterminate = false; RefreshQueue(); }
            }
            StatusText.Text = pending.Any(j => j.Status == "Hata") ? "İşlem bitti · Hatalar var" : "İndirmeler tamamlandı";
        }
        catch (OperationCanceledException) { Report("İşlem durduruldu."); }
        catch (Exception ex) { Report(ex.Message); }
        finally { active = null; Busy(false); }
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
    public string Details => $"{Format}  ·  {Quality}";
    private string status = "Bekliyor";
    private double progress;
    private bool indeterminate;
    public string Status { get => status; set { status = value; Changed(nameof(Status)); } }
    public double Progress { get => progress; set { progress = value; Changed(nameof(Progress)); } }
    public bool Indeterminate { get => indeterminate; set { indeterminate = value; Changed(nameof(Indeterminate)); } }
    public Job(string url, string format, string quality, string folder, bool playlist)
        => (Url, Format, Quality, Folder, Playlist) = (url, format, quality, folder, playlist);
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
