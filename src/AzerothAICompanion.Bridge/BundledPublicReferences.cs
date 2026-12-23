using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed record PublicReferenceBundleManifest(int Schema,string ApplicationVersion,string TargetClientKey,long PreparedAt,string ArchiveSha256,
    Dictionary<string,string> Files);

/// <summary>Release data only. Extracts verified downloaded references without network or player evidence.</summary>
internal static class BundledPublicReferences
{
    private const long MaximumTotal=768L*1024*1024;
    private static readonly Lazy<PublicReferenceBundleManifest> manifest=new(()=>
    {
        using var input=GameFiles.Open("PublicReferences.manifest.json")
            ??throw new InvalidDataException("The release public reference bundle is missing.");
        return JsonSerializer.Deserialize<PublicReferenceBundleManifest>(input,Protocol.Json)
            ??throw new InvalidDataException("The release public reference manifest is missing.");
    });
    internal static PublicReferenceBundleManifest Manifest=>manifest.Value;
    internal static string DirectoryFor(string directory)
    {
        var existing = Path.Combine(directory, "BundledPublicReferences", Manifest.ArchiveSha256);
        return Directory.Exists(existing) ? existing :
            Path.Combine(directory, "References", "Forever", "Extracted", Manifest.ArchiveSha256);
    }
    private static bool Hash(string value)=>value is {Length:64}&&value.All(char.IsAsciiHexDigit);
    internal static bool Allowed(string path)=>Regex.IsMatch(path,
        @"^(PublicMapReferences/(current\.json|[a-f0-9]{32}/(receipt\.json|manifest\.json|pois\.json|travel\.json|world-navigation\.zip|source\.zip|LICENSE|THIRD_PARTY\.md|UiMap\.csv|UiMapAssignment\.csv))|PublicReferenceAssets/(WorldArtwork|InstanceAtlas|FlightCatalogue|FishingCatalogue)/(current\.json|[a-f0-9]{32}/(manifest\.json|sources\.zip|[1-9]\d{0,9}\.jpg))|PublicResourceDownloads/[a-f0-9]{64}\.json)$",
        RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    internal static void ValidateManifest(PublicReferenceBundleManifest value)
    {
        if(value.Schema!=1||!Version.TryParse(value.ApplicationVersion,out _)||!Regex.IsMatch(value.TargetClientKey,@"^Forever/\d+\.\d+\.\d+/\d+$",RegexOptions.CultureInvariant)
            ||value.PreparedAt<=0||value.PreparedAt>DateTimeOffset.UtcNow.ToUnixTimeSeconds()+300||!Hash(value.ArchiveSha256)
            ||value.Files is not {Count:>0 and <=2048}||value.Files.Any(pair=>!Allowed(pair.Key)||!Hash(pair.Value))
            ||!value.Files.ContainsKey("PublicMapReferences/current.json")
            ||Enum.GetValues<PublicResourceComponent>().Where(PublicReferenceAssets.Supports)
                .Any(component=>!value.Files.ContainsKey($"PublicReferenceAssets/{component}/current.json")))
            throw new InvalidDataException("Invalid release public reference manifest.");
    }
    private static string FileHash(string path)
    {using var input=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();}
    internal static void ValidateFiles(string root,PublicReferenceBundleManifest value)
    {
        ValidateManifest(value);long total=0;
        foreach(var pair in value.Files)
        {
            var path=Path.Combine(root,pair.Key);var info=new FileInfo(path);
            if(!info.Exists||info.Length>192L*1024*1024||(total+=info.Length)>MaximumTotal
                ||(info.Attributes&FileAttributes.ReparsePoint)!=0||FileHash(path)!=pair.Value)
                throw new InvalidDataException("Release reference integrity failed: "+pair.Key);
        }
    }
    internal static void Extract(Stream input,string root,PublicReferenceBundleManifest value)
    {
        ValidateManifest(value);
        if(!Convert.ToHexString(SHA256.HashData(input)).Equals(value.ArchiveSha256,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Release reference archive integrity failed.");
        input.Position=0;using var archive=new ZipArchive(input,ZipArchiveMode.Read,true);
        if(archive.Entries.Count!=value.Files.Count||archive.Entries.Select(entry=>entry.FullName).Distinct().Count()!=archive.Entries.Count
            ||archive.Entries.Any(entry=>!value.Files.ContainsKey(entry.FullName)||entry.Length>192L*1024*1024)
            ||archive.Entries.Sum(entry=>entry.Length)>MaximumTotal)throw new InvalidDataException("Invalid release reference archive members.");
        foreach(var entry in archive.Entries)
        {
            var path=Path.Combine(root,entry.FullName);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var source=entry.Open();using var output=File.Create(path);var buffer=new byte[65536];long length=0;int read;
            while((read=source.Read(buffer))>0)
            {if((length+=read)>entry.Length)throw new InvalidDataException("Oversized release reference member.");output.Write(buffer,0,read);}
        }
        ValidateFiles(root,value);
    }
    internal static string Ensure(string directory)
    {
        var value=Manifest;ValidateManifest(value);var root=DirectoryFor(directory);
        try{ValidateFiles(root,value);return root;}catch(Exception error) when(error is IOException or UnauthorizedAccessException or InvalidDataException){}
        var stage=root+"-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(stage);
        using var resource=GameFiles.Open("PublicReferences.bundle.zip")
            ??throw new InvalidDataException("The release public reference archive is missing.");
        // Keep extraction bounded and on disk.
        Extract(resource,stage,value);
        if(Directory.Exists(root))
        {
            // Preserve a damaged extraction for diagnosis; never touch downloaded current/previous generations.
            Directory.Move(root,root+"-corrupt-"+Guid.NewGuid().ToString("N"));
        }
        Directory.Move(stage,root);return root;
    }
    internal static void Load(string directory)
    {
        var root=Ensure(directory);
        PublicNavigationData.Load(directory,root);
        PublicReferenceAssets.Load(directory,PublicMapImageCodec.Valid,root);
    }
}
