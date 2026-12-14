using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MediaDownloader;

internal sealed record ArtworkIdentity(string Artist,string Title,string? Album,double Seconds)
{
    private static string Normalize(string value)=>value.Trim().Normalize(NormalizationForm.FormC).ToUpperInvariant();
    internal string Key=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        JsonSerializer.Serialize(new[]{Normalize(Artist),Normalize(Title)}))));
    internal bool Valid=>!string.IsNullOrWhiteSpace(Artist)&&Artist!="Bilinmeyen sanatçı"&&
        !string.IsNullOrWhiteSpace(Title)&&double.IsFinite(Seconds)&&Seconds>0;
    internal bool Matches(ArtworkIdentity other)=>Valid&&other.Valid&&Key==other.Key&&Math.Abs(Seconds-other.Seconds)<=3&&
        (string.IsNullOrWhiteSpace(Album)||string.IsNullOrWhiteSpace(other.Album)||Normalize(Album)==Normalize(other.Album));
}
internal static class LocalArtwork
{
    private static string Store=>Path.Combine(Engine.Root,"local-artwork");
    internal static string? Find(ArtworkIdentity identity,string? root=null)
    {
        if(!identity.Valid)return null;
        try
        {
            string stem=Path.Combine(root??Store,identity.Key);
            var stored=JsonSerializer.Deserialize<ArtworkIdentity>(File.ReadAllText(stem+".json"));
            string jpg=stem+".jpg";
            return stored!=null&&stored.Matches(identity)&&File.Exists(jpg)&&new FileInfo(jpg).Length>0?jpg:null;
        }
        catch{return null;}
    }
    internal static void Remember(ArtworkIdentity identity,string jpeg,string? root=null)
    {
        if(!identity.Valid)return;
        string folder=root??Store;
        Directory.CreateDirectory(folder);
        string stem=Path.Combine(folder,identity.Key);
        // Remove the identity before replacing artwork so an interrupted write cannot
        // associate newly imported artwork with an older version of a recording.
        string temp=stem+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.Delete(stem+".json");
            File.Copy(jpeg,temp);
            File.Move(temp,stem+".jpg",true);
            File.WriteAllText(temp,JsonSerializer.Serialize(identity));
            File.Move(temp,stem+".json",true);
        }
        finally{try{File.Delete(temp);}catch{}}
    }
}
