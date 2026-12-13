using System;
using System.IO;
using System.Security.Cryptography;

namespace MediaDownloader;

// Local, opt-in Windows-account-bound storage. Never embed real session data in the app.
internal static class SessionVault
{
    private static string Saved => Path.Combine(Engine.Root,"session","youtube.dpapi");
    internal static bool Exists => File.Exists(Saved);
    internal static void Import(string source)
    {
        Engine.ValidateCookieFile(source);
        if(new FileInfo(source).Length>4_000_000)throw new IOException("Oturum dosyası beklenenden büyük.");
        byte[] plain=File.ReadAllBytes(source);
        string? temp=null;
        try
        {
            var encrypted=ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(Saved)!);
            temp=Saved+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllBytes(temp,encrypted);
            File.Move(temp,Saved,true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            if(temp!=null)try{File.Delete(temp);}catch{}
        }
    }
    internal static void Remove(){if(File.Exists(Saved))File.Delete(Saved);}
    internal static SessionLease? Open()
    {
        if(!Exists)return null;
        string dir=Path.Combine(Engine.Root,"session","work-"+Guid.NewGuid().ToString("N"));
        byte[]? plain=null;
        try
        {
            plain=ProtectedData.Unprotect(File.ReadAllBytes(Saved),null,DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(dir);
            string path=Path.Combine(dir,"cookies.txt");
            File.WriteAllBytes(path,plain);
            Engine.ValidateCookieFile(path);
            return new SessionLease(dir,path);
        }
        catch
        {
            try{Directory.Delete(dir,true);}catch{}
            throw new IOException("Kayıtlı oturum dosyası açılamadı. Kaldırıp yeniden seç.");
        }
        finally{if(plain!=null)CryptographicOperations.ZeroMemory(plain);}
    }
    internal sealed class SessionLease(string directory,string path):IDisposable
    {
        internal string Path {get;}=path;
        public void Dispose(){try{Directory.Delete(directory,true);}catch{}}
    }
}
