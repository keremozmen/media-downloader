using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace Boxy;

public partial class App : Application
{
    internal static bool IsSmokeTest { get; private set; }
    private static readonly string DiagnosticPath=Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BoxyMediaDownloader","crash.log");
    protected override void OnStartup(StartupEventArgs e)
    {
        IsSmokeTest=e.Args.Contains("--queue-smoke-test",StringComparer.Ordinal);
        DispatcherUnhandledException+=OnDispatcherError;
        AppDomain.CurrentDomain.UnhandledException+=(_,args)=>{
            if(args.ExceptionObject is Exception ex)WriteDiagnostic("Unhandled exception",ex);
        };
        base.OnStartup(e);
    }
    internal static void WriteDiagnostic(string context,Exception error)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DiagnosticPath)!);
            File.AppendAllText(DiagnosticPath,$"{DateTime.Now:O} | {context}{Environment.NewLine}{error}{Environment.NewLine}{Environment.NewLine}",new System.Text.UTF8Encoding(false));
        }
        catch {}
    }
    internal static void WriteSmokeResult(string message)
    {
        try
        {
            string? path=Environment.GetEnvironmentVariable("BOXY_SMOKE_RESULT");
            if(!string.IsNullOrWhiteSpace(path))File.WriteAllText(path,message);
        }
        catch {}
    }
    private void OnDispatcherError(object sender,DispatcherUnhandledExceptionEventArgs e)
    {
        WriteDiagnostic("WPF dispatcher",e.Exception);
        e.Handled=true;
        if(IsSmokeTest)
        {
            WriteSmokeResult("FAIL: "+e.Exception);
            Shutdown(1);
            return;
        }
        // An unexpected layout/dispatcher exception may leave UI state invalid.
        // Report it rather than silently disappearing or resuming corrupted state.
        try { MessageBox.Show("Beklenmeyen arayüz hatası oluştu. Hata ayrıntıları crash.log dosyasına kaydedilmeye çalışıldı.\n\n"+e.Exception.Message+"\n\n"+DiagnosticPath,
            "Boxy Media Downloader",MessageBoxButton.OK,MessageBoxImage.Error); }
        finally { Shutdown(1); }
    }
}
