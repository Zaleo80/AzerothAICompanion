using AzerothAICompanion.Core;
using System.Net;
using System.IO.Compression;
using System.Text.Json;

namespace AzerothAICompanion.Bridge;

internal static class RetailMapImage
{
    internal sealed record Receipt(int Id,string Url,string Hash,string? Tag,long At,string Revision,byte[] Bytes);
    private static string PathFor(string root,int id) => Path.Combine(root,"RetailArtwork",id+".json");
    internal static Receipt? Read(string root,int id)
    {
        var path = PathFor(root,id);
        return ReadFile(path,id) ?? ReadFile(path+".previous",id);
    }
    private static Receipt? ReadFile(string path,int id)
    {
        var file=new FileInfo(path);
        try
        {
            if(!file.Exists || file.Length>3*1024*1024 || file.Attributes.HasFlag(FileAttributes.ReparsePoint))return null;
            var r=JsonSerializer.Deserialize<Receipt>(File.ReadAllBytes(file.FullName),Protocol.Json);
            return r is {Bytes.Length:>0 and <=2097152,At:>0} && r.Id==id && r.Revision==RetailAtlas.For(null).Build
                && r.Url==RetailAtlas.For(null).Artwork(id) && r.Hash==PublicMapUpdates.Hash(r.Bytes) ? r : null;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or FormatException){return null;}
    }
    internal static List<MapLink> Targets(MapHierarchy hierarchy, int id)
    {
        var overview = hierarchy.Find(id)?.Kind == "Continent";
        return hierarchy.Children(id)
            .Where(t => t.Kind == "Continent" || t.Kind == "Region" && (overview || t.Bounds is { Valid: true }))
            .OrderBy(t => t.Bounds is null).ThenBy(t => t.Name).ToList();
    }

    private sealed record MapArtwork(int MapId, int ArtId, string Build, string Sha256);

    internal static Bitmap? FlightBackground(RetailAtlas atlas, int id) =>
        atlas.Maps.FirstOrDefault(m=>m.Id==id) is {} map ? IndexedBackground(atlas,map) : null;

    private static Bitmap? Background(RetailAtlas atlas, int id, string collection)
    {
        using var manifest = GameFiles.Open($"Retail.{collection}.{id}.json");
        using var image = GameFiles.Open($"Retail.{collection}.{id}.jpg");
        if (manifest == null || image == null) return null;
        return Decode(atlas, id, manifest, image);
    }

    private static Bitmap? Decode(RetailAtlas atlas, int id, Stream manifest, Stream image)
    {
        if (image.Length is < 1 or > 8388608) return null;
        var entry = JsonSerializer.Deserialize<MapArtwork>(manifest, Protocol.Json);
        if (entry == null || entry.MapId != id || entry.Build != atlas.Build ||
            (!atlas.FlightArt.TryGetValue(id, out var artId) && !atlas.PhasedBaseArt.TryGetValue(id, out artId)) ||
            entry.ArtId != artId ||
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(image)) != entry.Sha256) return null;
        image.Position = 0;
        using var decoded = Image.FromStream(image);
        if ((decoded.Width, decoded.Height) is not ((512,512) or (3665,2440)) &&
            (decoded.Width is < 1000 or > 3840 || Math.Abs(decoded.Width*2-decoded.Height*3) > 8)) return null;
        return new Bitmap(decoded);
    }

    private static Bitmap? PackedBackground(RetailAtlas atlas, int id)
    {
        if (!atlas.FlightArt.ContainsKey(id) && !atlas.PhasedBaseArt.ContainsKey(id)) return null;
        using var file = GameFiles.Open($"Retail.MapArt.{id % 16}.zip");
        if (file is null || file.Length is < 1 or > 50331648) return null;
        using var archive = new ZipArchive(file, ZipArchiveMode.Read);
        if (archive.Entries.Count > 512 ||
            archive.GetEntry($"{id}.json") is not { Length: > 0 and <= 65536 } receipt ||
            archive.GetEntry($"{id}.jpg") is not { Length: > 0 and <= 8388608 } jpeg) return null;
        using var manifest = receipt.Open();
        using var input = jpeg.Open();
        using var image = new MemoryStream((int)jpeg.Length);
        input.CopyTo(image);
        image.Position = 0;
        return Decode(atlas, id, manifest, image);
    }

    internal static Bitmap? InstanceBackground(RetailAtlas atlas, MapDefinition map) =>
        map.Instance?.UiMapId is int id && map.Id == RetailAtlas.FloorBase + id &&
        map.Instance.ClientKey == atlas.SourceClient && atlas.Floors.Any(f => f.Id == map.Id && f.Instance == map.Instance)
            ? Background(atlas, id, "InstanceMaps") ?? PackedBackground(atlas, id) : null;

    internal static Bitmap? IndexedBackground(RetailAtlas atlas, MapDefinition map)
    {
        if (map.Instance != null) return InstanceBackground(atlas, map);
        if (!atlas.Maps.Any(m => m.Id == map.Id && m.Instance == null && m.SourceUrl == map.SourceUrl)) return null;
        return Background(atlas,map.Id,"FlightMaps") ?? PackedBackground(atlas, map.Id);
    }

    internal static string? MapNotice(RetailAtlas atlas, MapDefinition map)
    {
        var id = map.Instance?.UiMapId ?? map.Id;
        if (atlas.PhasedBaseArt.ContainsKey(id)) return "Base map · Your current phase may differ.";
        return atlas.FlightArt.ContainsKey(id) ? null : "No verified artwork for this Retail map.";
    }

    internal static Bitmap? Create(MapDefinition? map,string root, bool flightChart = false)
    {
        if(map is null)return null;
        var atlas=RetailAtlas.For(null);
        if(Read(root,map.Id) is {} source && PublicMapImageCodec.RetailFrame(source.Bytes) is { } frame)
        {
            using var input=new MemoryStream(frame);
            using var decoded=Image.FromStream(input);
            return new Bitmap(decoded);
        }
        if ((flightChart ? FlightBackground(atlas,map.Id) : IndexedBackground(atlas,map)) is { } background)
            return background;
        // A neutral surface preserves the normalized frame without inventing walkable geography.
        var bitmap=new Bitmap(1002,668);
        using var g=Graphics.FromImage(bitmap);
        using var wash=new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0,0,1002,668),
            Color.FromArgb(30,46,53),Color.FromArgb(12,21,30),55f);
        g.FillRectangle(wash,0,0,1002,668);
        // Zone bounds are navigation targets, never tiles of a continent image.
        if (flightChart || atlas.Hierarchy.Find(map.Id)?.Kind == "Continent")
        {
            g.DrawString(map.Name + " · Artwork unavailable",SystemFonts.DefaultFont,Brushes.Ivory,12,12);
            return bitmap;
        }
        var targets = Targets(atlas.Hierarchy,map.Id);
        int drawn = 0;
        // Paint larger frames first, matching the canvas's smallest-first hit test.
        // Missing and ambiguous placements stay off the geographic layer.
        using var outline = new Pen(Color.FromArgb(150,221,184,113));
        foreach (var target in targets.Where(t => t.Bounds is { Valid: true })
            .OrderByDescending(t => t.Bounds!.Width * t.Bounds.Height).Take(64))
        {
            var b=target.Bounds!;
            var rect=new RectangleF((float)b.Left*1002,(float)b.Top*668,(float)b.Width*1002,(float)b.Height*668);
            if (atlas.Artwork(target.MapId) != null && Read(root,target.MapId) is {} child &&
                PublicMapImageCodec.RetailFrame(child.Bytes) is {} bytes)
            {
                using var input=new MemoryStream(bytes);
                using var image=Image.FromStream(input);
                g.DrawImage(image,rect);
                drawn++;
            }
            g.DrawRectangle(outline,rect);
        }
        using var title=new Font("Georgia",17f,FontStyle.Bold);
        using var brush=new SolidBrush(Color.FromArgb(205,190,154));
        using var border=new Pen(Color.FromArgb(100,185,158,103),2);
        g.DrawRectangle(border,9,9,983,649);
        if (drawn == 0)
            g.DrawString(map.Name + " · Artwork unavailable",title,brush,new RectangleF(28,24,940,65));
        return bitmap;
    }

    // Rotate across launches, including when a slow source exhausts the launch timeout.
    // The cursor is scheduling metadata and never changes an artwork receipt.
    internal static async Task<string> CheckRevisions(HttpClient http, string root, List<int> changed,
        Func<bool> active, CancellationToken token)
    {
        var folder = new DirectoryInfo(Path.Combine(root, "RetailArtwork"));
        if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) return "No cached Retail artwork.";
        var cursor = new FileInfo(Path.Combine(folder.FullName, "revision.cursor"));
        var last = 0;
        if (cursor.Exists && cursor.Length <= 12 && !cursor.Attributes.HasFlag(FileAttributes.ReparsePoint))
            int.TryParse(File.ReadAllText(cursor.FullName), out last);
        var atlas = RetailAtlas.For(null);
        var ids = atlas.Maps.Select(m => m.Id).Where(id => File.Exists(PathFor(root, id)))
            .OrderBy(id => id <= last).ThenBy(id => id).ToArray();
        var tags = new Dictionary<string, string?>();
        int visited = 0, unknown = 0;
        try
        {
            foreach (var id in ids.Take(70))
            {
                token.ThrowIfCancellationRequested();
                if (!active() || !ReferenceEquals(atlas, RetailAtlas.For(null))) break;
                visited++;
                if (Read(root, id) is not { Tag: not null } saved) { unknown++; continue; }
                if (!tags.TryGetValue(saved.Url, out var tag))
                {
                    using var head = new HttpRequestMessage(HttpMethod.Head, saved.Url);
                    try
                    {
                        using var response = await http.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, token);
                        tag = response.IsSuccessStatusCode ? response.Headers.ETag?.ToString() : null;
                    }
                    catch (HttpRequestException) { tag = null; }
                    tags.Add(saved.Url, tag);
                }
                if (tag is null) unknown++;
                else if (tag != saved.Tag) changed.Add(id);
            }
        }
        finally
        {
            if (visited > 0)
            {
                var temp = cursor.FullName + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, ids[visited - 1].ToString(System.Globalization.CultureInfo.InvariantCulture));
                    File.Move(temp, cursor.FullName, true);
                }
                finally { File.Delete(temp); }
            }
        }
        return $"Retail artwork reviewed: {visited}/{ids.Length} cached maps. Changed: {changed.Count}. Unknown: {unknown}.";
    }

    internal static async Task<(int Available, int Total)> PrepareMissing(HttpClient http, string root, CancellationToken token)
    {
        var atlas = RetailAtlas.For(null);
        var groups = atlas.Maps.Select(m => (m.Id, Url: atlas.Artwork(m.Id)))
            .Where(m => m.Url != null).GroupBy(m => m.Url).Take(400).ToArray();
        int available = 0, total = groups.Sum(g => g.Count());
        long size = 0;
        foreach (var group in groups)
        {
            token.ThrowIfCancellationRequested();
            if (size >= 96 * 1024 * 1024 || !ReferenceEquals(atlas, RetailAtlas.For(null))) break;
            var first = group.First().Id;
            var receipt = group.Select(m => Read(root, m.Id)).FirstOrDefault(r => r != null);
            if (receipt == null)
            {
                try
                {
                    await Fetch(http, root, first, token);
                    receipt = Read(root, first);
                }
                catch (Exception e) when (!token.IsCancellationRequested &&
                    e is InvalidDataException or HttpRequestException or OperationCanceledException)
                { continue; }
            }
            if (receipt == null) continue;
            foreach (var map in group)
            {
                if (map.Id != receipt.Id && Read(root, map.Id) == null)
                    await Save(root, receipt with { Id = map.Id }, token);
                size += receipt.Bytes.Length;
                available++;
            }
        }
        return (available, total);
    }

    internal static async Task Fetch(HttpClient http,string root,int id,CancellationToken token)
    {
        var atlas=RetailAtlas.For(null);
        var url=atlas.Artwork(id) ?? throw new InvalidDataException("No unique Retail artwork reference.");
        using var response=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);
        if(response.StatusCode!=HttpStatusCode.OK || (response.RequestMessage?.RequestUri is {} actual && actual.AbsoluteUri!=url)
            || response.Content.Headers.ContentType?.MediaType!="image/jpeg"
            || response.Content.Headers.ContentLength>2097152)throw new InvalidDataException("Retail map unavailable.");
        await response.Content.LoadIntoBufferAsync(2097152,token);
        var bytes=await response.Content.ReadAsByteArrayAsync(token);
        if(await Task.Run(()=>PublicMapImageCodec.RetailFrame(bytes),token) is null)throw new InvalidDataException("Unsupported Retail map dimensions.");
        var receipt=new Receipt(id,url,PublicMapUpdates.Hash(bytes),response.Headers.ETag?.ToString(),
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(),atlas.Build,bytes);
        await Save(root,receipt,token);
    }

    private static async Task Save(string root, Receipt receipt, CancellationToken token)
    {
        var id = receipt.Id;
        var file=PathFor(root,id);
        var directory=Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        if(directory.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("Invalid artwork folder.");
        if(Read(root,id)?.Hash==receipt.Hash)return;
        var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp,JsonSerializer.SerializeToUtf8Bytes(receipt,Protocol.Json),token);
            token.ThrowIfCancellationRequested();
            if(File.Exists(file))File.Replace(temp,file,file+".previous");
            else File.Move(temp,file);
        }
        finally { File.Delete(temp); }
    }
}

internal sealed partial class MapForm
{
    private string retailDiagnostic="No Retail artwork check yet.";
    private async Task RetailUpdates(bool fetch)
    {
        if(character is null || maps.SelectedItem is not MapDefinition map || !updatePublicPois.Enabled)return;
        var atlas=RetailAtlas.For(character);
        var url=atlas.Artwork(map.Id);
        if(fetch && url!=null){await FetchRetailMaps([map.Id]);return;}
        var key=SqliteKnowledgeStore.ClientKey(character);
        if(key is null)return;
        using var form=new Form { Text="Retail · External updates",ClientSize=new Size(650,410),Padding=new Padding(16) };
        var detail=new TextBox { ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill };
        var actions=new FlowLayoutPanel { Dock=DockStyle.Bottom,Height=88,AutoSize=false };
        var check=new Button { Text="Check revisions",AutoSize=true };
        var collect=new Button { Text="Fetch updates",AutoSize=true,Enabled=false };
        var picture=new Button { Text="Fetch this map",AutoSize=true,Enabled=url!=null };
        var offline=new Button { Text="Fetch missing maps",AutoSize=true };
        var fish=new Button { Text="Fetch catch samples",AutoSize=true };
        var close=new Button { Text="Close",AutoSize=true };
        actions.Controls.AddRange([check,collect,picture,offline,fish,close]);
        form.Controls.AddRange([detail,actions]);
        WowTheme.Apply(form);
        RetailAtlas.Changes? pending=null;
        static bool HasIndexedArtwork(RetailAtlas atlas, MapDefinition map)
        {
            using var image = RetailMapImage.IndexedBackground(atlas, map);
            return image != null;
        }
        void Describe(string message)
        {
            detail.Text=($"Game {key}\nReference build {atlas.Build} · {atlas.WorldZones.Count} zone maps · {atlas.Floors.Count} instance floors\n"
                +$"Local search · {atlas.SearchAreas.Count()} named areas\n"
                +$"Wago Tools · https://wago.tools/db2/UiMap\n{atlas.TravelUrl}\n"
                +$"Fishing · {atlas.Fishing?.Total.ToString()??"no verified"} catches · {RetailAtlas.FishingUrl}\n"
                +$"Everything Quests · Retail 12.1.7 · source build unknown\n{QuestChainUpdates.Publisher(key)}\n{questUpdates.Status(key)}\n"
                +"Public crossings are conditional. Retail walking previews do not verify access.\n\n"
                +map.Name+"\n"+(HasIndexedArtwork(atlas,map) ? "Downloaded Retail map artwork" : url??"No unique unphased artwork. Schematic view available.")+"\n\n"+message).ReplaceLineEndings();
        }
        Describe(retailDiagnostic);
        check.Click+=async (_,_)=>{
            check.Enabled=collect.Enabled=false;
            pending=null;
            var chains=false;
            try
            {
                chains=await questUpdates.CheckAsync(key,publicPoiCancellation.Token);
                if(form.IsDisposed)return;
                using var http=PublicRevisionChecks.CreateClient();
                pending=await atlas.CheckAsync(http,key,publicPoiCancellation.Token,manual:true);
                if(!form.IsDisposed){Describe(retailDiagnostic=pending.Status);collect.Enabled=pending.Available||chains;}
            }
            catch(Exception e) when(e is IOException or HttpRequestException or OperationCanceledException or InvalidDataException)
            { if(!form.IsDisposed){Describe(e.Message);collect.Enabled=chains;} }
            finally { if(!form.IsDisposed)check.Enabled=true; }
        };
        collect.Enabled=questUpdates.Available(key);
        close.Click+=(_,_)=>form.Close();
        var artwork=false;
        var fetchChains=false;
        var allMaps=false;
        offline.Click+=(_,_)=>{allMaps=true;form.AcceptInside();};
        picture.Click+=(_,_)=>{artwork=true;form.AcceptInside();};
        fish.Click+=(_,_)=>{pending=new(null,null,true,"");form.AcceptInside();};
        collect.Click+=(_,_)=>{fetchChains=questUpdates.Available(key);form.AcceptInside();};
        if(await form.ShowInsideAsync(this)!=DialogResult.OK || character is null || SqliteKnowledgeStore.ClientKey(character)!=key)return;
        if(allMaps)await FetchRetailMaps([],prepareMissing:true);
        else if(artwork)await FetchRetailMaps([map.Id]);
        else if(pending?.Available==true||fetchChains)await FetchRetailMaps([],pending,chains:fetchChains);
    }

    private async Task CheckRetailStartup()
    {
        if(startupPublicResources is null || IsDisposed || !updatePublicPois.Enabled || character is null ||
            !startupPublicResources.StartRetail(character))return;
        var key=SqliteKnowledgeStore.ClientKey(character)!;
        RetailAtlas.Changes? updates=null;
        updatePublicPois.Enabled=false;
        var changed=new List<int>();
        var chains=questUpdates.CheckAsync(key,publicPoiCancellation.Token);
        try
        {
            using var http=PublicRevisionChecks.CreateClient();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(publicPoiCancellation.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            updates=await RetailAtlas.For(character).CheckAsync(http,key,timeout.Token);
            retailDiagnostic=updates.Status;
            retailDiagnostic+="\n"+await RetailMapImage.CheckRevisions(http,publicPoiDirectory,changed,
                () => !IsDisposed && character is not null && SqliteKnowledgeStore.ClientKey(character)==key,timeout.Token);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or HttpRequestException or OperationCanceledException)
        { retailDiagnostic="Retail revision check incomplete. Cached maps retained."; }
        finally { try { await chains; } catch(OperationCanceledException) { } if(!IsDisposed)updatePublicPois.Enabled=true; }
        if(IsDisposed || character is null || SqliteKnowledgeStore.ClientKey(character)!=key)return;
        if(changed.Count>0 || updates?.Available==true || questUpdates.Available(key))
            await FetchRetailMaps(changed,updates,chains:questUpdates.Available(key));
    }

    private async Task FetchRetailMaps(List<int> ids,RetailAtlas.Changes? updates=null,bool prepareMissing=false,bool chains=false)
    {
        if(character is null || !GameProduct.Retail(character) || !updatePublicPois.Enabled)return;
        var key=SqliteKnowledgeStore.ClientKey(character);
        if(key is null)return;
        bool SameClient()=>!IsDisposed && character is not null && SqliteKnowledgeStore.ClientKey(character)==key;
        updatePublicPois.Enabled=false;
        try
        {
            using var http=PublicRevisionChecks.CreateClient();
            var pending=new List<PublicComponentInfo>();
            void Add(PublicResourceComponent c,string name)=>pending.Add(new(c,name,"","",[],""));
            if(updates?.Build!=null)Add(PublicResourceComponent.MapTables,"Retail maps, encounters and flights");
            if(updates?.Commit!=null)Add(PublicResourceComponent.TerrainTransport,"Retail transport endpoints");
            if(updates?.Fishing==true)Add(PublicResourceComponent.FishingCatalogue,"Retail catch samples");
            if(prepareMissing || ids.Count>0)Add(PublicResourceComponent.WorldArtwork,"Retail world artwork");
            if(pending.Count==0&&!chains)return;
            string? coverage = null;
            using var dialog=new StartupUpdatesForm(pending,async (component,token)=>
            {
                if(component!=PublicResourceComponent.WorldArtwork)
                {
                    var selection=new RetailAtlas.Changes(component==PublicResourceComponent.MapTables?updates?.Build:null,
                        component==PublicResourceComponent.TerrainTransport?updates?.Commit:null,
                        component==PublicResourceComponent.FishingCatalogue,"");
                    try
                    {
                        var atlas=RetailAtlas.For(character);
                        await Task.Run(()=>atlas.RefreshAsync(http,publicPoiDirectory,selection,token),token);
                        if(SameClient()){RefreshAssetCatalogues();RefreshMap();}
                    }
                    catch(Exception error){retailDiagnostic=error.Message;throw;}
                    return;
                }
                if (prepareMissing)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromMinutes(10));
                    var result = await Task.Run(() => RetailMapImage.PrepareMissing(http,publicPoiDirectory,timeout.Token),token);
                    coverage = $"Retail artwork available for {result.Available} of {result.Total} candidate maps.";
                    if (SameClient()) ChangeMap();
                    return;
                }
                foreach(var id in ids)
                {
                    if(!SameClient())return;
                    await RetailMapImage.Fetch(http,publicPoiDirectory,id,token);
                    if(SameClient() && maps.SelectedItem is MapDefinition selected && selected.Id==id)ChangeMap();
                }
            },SameClient,QuestChainUpdates.Name(key),chains ? token=>questUpdates.FetchAsync(key,SameClient,token) : null);
            await dialog.ShowInsideAsync(this,modal:false);
            await dialog.Work;
            retailDiagnostic=dialog.Failed?"Previous valid data retained. "+retailDiagnostic:
                dialog.Skipped?"Update skipped.":coverage ?? "Retail references checked and updated.";
            if(SameClient())publicResourceStatus.Text=retailDiagnostic;
        }
        finally { if(!IsDisposed)updatePublicPois.Enabled=true; }
    }
}
