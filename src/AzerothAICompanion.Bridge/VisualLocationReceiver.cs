using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using AzerothAICompanion.Core;
using Microsoft.Extensions.Hosting;

namespace AzerothAICompanion.Bridge;

internal readonly record struct VisibleGame(string Directory, bool Foreground);

internal interface IVisualLocationCapture
{
    IReadOnlyList<VisibleGame> VisibleGames() => [];
    (Bitmap? Image, string Status) Read(string gameDirectory);
    void ObserveDecodedFrame(bool decoded) { }
    void ObserveStripWidth(int width) { }
}

/// <summary>Small visible game-window region only. No game memory, input, screenshots on disk or network.</summary>
internal sealed class DesktopVisualLocationCapture : IVisualLocationCapture
{
    private int expansion=1,missedFrames;
    private int stripWidth;
    public void ObserveStripWidth(int width) => stripWidth=Math.Clamp(width,0,2048);
    internal Size RegionFor(int clientWidth,int clientHeight,uint dpi) =>
        WithStripWidth(CaptureSize(clientWidth,clientHeight,dpi,expansion),clientWidth);
    private Size WithStripWidth(Size size,int clientWidth) =>
        new(Math.Min(clientWidth,Math.Max(size.Width,stripWidth)),size.Height);
    public void ObserveDecodedFrame(bool decoded)
    {
        if(decoded){missedFrames=0;return;}
        if(++missedFrames>=4){expansion=Math.Min(4,expansion*2);missedFrames=0;}
    }
    public (Bitmap? Image, string Status) Read(string gameDirectory)
    {
        // Keep window coordinates and screen pixels in the same physical coordinate space,
        // including a game window moved between monitors with different DPI settings.
        var previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try { return ReadVisible(gameDirectory); }
        finally { if(previous!=IntPtr.Zero)SetThreadDpiAwarenessContext(previous); }
    }
    internal static Size CaptureSize(int clientWidth,int clientHeight,uint dpi,int expansion=1)
    {
        var scale=Math.Max(1,dpi/96d);
        return new(Math.Min(clientWidth,(int)Math.Clamp(Math.Max(600,Math.Ceiling((20+2*VisualBinaryStrip.CorpseColumns)*scale))*expansion,1,2048)),
            Math.Min(clientHeight,(int)Math.Clamp(Math.Max(200,Math.Ceiling(75*scale))*expansion,1,640)));
    }
    internal (Size Size,int Expansion)? VisibleRegion(int clientWidth,int clientHeight,uint dpi,Func<int,int,bool> visible)
    {
        bool Clear(Size size)
        {
            if(size.Width<150 || size.Height<20)return false;
            foreach(var x in new[]{1,size.Width/2,size.Width-2})
                foreach(var y in new[]{1,size.Height/2,size.Height-2})
                    if(!visible(x,y))return false;
            return true;
        }
        // Discovery growth must not make an otherwise readable strip depend on unrelated
        // pixels under another window. Retry smaller regions before refusing capture.
        for(var factor=expansion;factor>=1;factor/=2)
        {
            var size=WithStripWidth(CaptureSize(clientWidth,clientHeight,dpi,factor),clientWidth);
            if(Clear(size)){if(expansion!=factor)missedFrames=0;expansion=factor;return(size,factor);}
        }
        // A previous monitor's measured width must not block a smaller visible banner.
        if (stripWidth>0)
        {
            stripWidth=0;
            return VisibleRegion(clientWidth,clientHeight,dpi,visible);
        }
        // The identity-bearing location rows can remain visible above a covered context
        // area. Keep trying the full region on every tick so context resumes immediately.
        foreach (var height in new[] { 75, 20 })
        foreach (var width in new[] { CaptureSize(clientWidth,clientHeight,dpi).Width,
            20 + 2 * VisualBinaryStrip.CorpseColumns, 20 + 2 * VisualBinaryStrip.LocationColumns })
        {
            var strip = new Size(Math.Min(clientWidth,width),Math.Min(clientHeight,height));
            if(Clear(strip))return (strip,1);
        }
        return null;
    }
    public IReadOnlyList<VisibleGame> VisibleGames()
    {
        var foreground = GetForegroundWindow();
        return GameWindows().Select(w => new VisibleGame(w.Directory, w.Window == foreground)).ToArray();
    }

    private static List<(string Directory, IntPtr Window)> GameWindows()
    {
        var games = new List<(string, IntPtr)>();
        foreach (var process in Process.GetProcessesByName("Wow"))
        {
            using (process)
            try
            {
                var handle = OpenProcess(0x1000, false, process.Id); // Query image metadata only; never request VM_READ.
                if (handle == IntPtr.Zero) continue;
                string? directory = null;
                try
                {
                    var length = 32768; var path = new StringBuilder(length);
                    if (QueryFullProcessImageName(handle, 0, path, ref length)
                        && Path.GetFileName(path.ToString()).Equals("Wow.exe", StringComparison.OrdinalIgnoreCase))
                        directory = Path.GetDirectoryName(Path.GetFullPath(path.ToString()));
                }
                finally { CloseHandle(handle); }
                if (directory is null) continue;
                var window = process.MainWindowHandle;
                if (window != IntPtr.Zero && IsWindowVisible(window) && !IsIconic(window))
                    games.Add((directory, window));
            }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
            { /* The process may exit during discovery. */ }
        }
        return games;
    }

    // Probe only fixed-size markers before reading a folded stripe or moved original.
    internal static Bitmap? ReadPlaced(int width,int height,Func<int,int,bool> visible,Func<Rectangle,Bitmap> copy)
    {
        bool Clear(Rectangle area)
        {
            if(area.Left<0 || area.Top<0 || area.Right>width || area.Bottom>height)return false;
            for(int y=0;y<area.Height;y+=area.Height<=3?1:16)
            {
                int row=area.Y+y;
                for(int x=0;x<area.Width;x+=area.Width<=3?1:32)if(!visible(area.X+x,row))return false;
                if(!visible(area.Right-1,row))return false;
            }
            return visible(area.Left,area.Bottom-1) && visible(area.Right-1,area.Bottom-1);
        }
        Bitmap? Folded(int x,int y,bool vertical,int run,int count)
        {
            var area=new Rectangle(x,y,vertical?count:run,vertical?run:count);
            if(!Clear(area))return null;
            using var source=copy(area);
            var line=new Bitmap(1920,1);
            for(int i=0;i<1920;i++)
                line.SetPixel(i,0,vertical?source.GetPixel(i/run,i%run):source.GetPixel(i%run,i/run));
            line.SetPixel(0,0,Color.Magenta);
            if(VisualRow.Matches(new VisualPixels(line),0))return line;
            line.Dispose();
            return null;
        }
        if(width<16 || height<6)return null;
        static bool Lit(Color c,int bits) =>
            ((bits&1)!=0?c.R>160:c.R<90) && ((bits&2)!=0?c.G>160:c.G<90) && ((bits&4)!=0?c.B>160:c.B<90);
        static bool Prefix(Bitmap b,int[] pattern)
        {
            for(int i=0;i<pattern.Length;i++)
                if(!Lit(b.GetPixel(i,0),pattern[i]))return false;
            return true;
        }
        if(Enumerable.Range(0,16).All(x=>visible(x,0)))
        {
            using var probe=copy(new Rectangle(0,0,16,1));
            if(Prefix(probe,[1,2,4,6,5,3]))
            {
                int n=0;
                for(int i=15;i>=6;i--)
                {
                    var c=probe.GetPixel(i,0);
                    n=n*8+(c.R>127?1:0)+(c.G>127?2:0)+(c.B>127?4:0);
                }
                var block=new Rectangle(n%32768,n/32768,260,56);
                return Clear(block)?copy(block):null;
            }
        }
        Bitmap? Edge(bool vertical,bool far)
        {
            int length=vertical?height:width;
            if(length<640)return null;
            int edge=far?(vertical?width:height)-3:0;
            int size=Math.Min(262,length-640+6);
            var area=vertical?new Rectangle(edge,0,3,size):new Rectangle(0,edge,size,3);
            // Split partially covered probes so an occluded corner does not hide an inset stripe.
            Bitmap? Search(Rectangle band)
            {
                if(!Clear(band))
                {
                    int span=vertical?band.Height:band.Width;
                    if(span<=16)return null;
                    int half=span/2;
                    var first=band;
                    if(vertical){first.Height=half+5;band.Y+=half;band.Height-=half;}
                    else{first.Width=half+5;band.X+=half;band.Width-=half;}
                    return Search(first)??Search(band);
                }
                using var strip=copy(band);
                for(int count=1;count<=3;count++)
                {
                    int cross=far?3-count:0;
                    int[] colors=[count==1?5:count==2?2:7,6,3,4,1,2];
                    for(int i=0;i+6<=(vertical?band.Height:band.Width);i++)
                    {
                        bool match=true;
                        for(int k=0;k<6;k++)
                        {
                            var color=vertical?strip.GetPixel(cross,i+k):strip.GetPixel(i+k,cross);
                            if(!Lit(color,colors[k])){match=false;break;}
                        }
                        if(!match)continue;
                        int start=(vertical?band.Y:band.X)+i;
                        int x=vertical?edge+cross:start,y=vertical?start:edge+cross;
                        if(count>1)return Folded(x,y,vertical,1920/count,count);
                        if(VisualRow.Depth(length-start)==0)continue;
                        var line=vertical?new Rectangle(x,y,1,length-start):new Rectangle(x,y,length-start,1);
                        if(!Clear(line))continue;
                        var result=copy(line);
                        if(vertical)result.RotateFlip(RotateFlipType.Rotate270FlipNone);
                        return result;
                    }
                }
                return null;
            }
            return Search(area);
        }
        return Edge(false,false)??Edge(true,false)??Edge(false,true)??Edge(true,true);
    }

    private int rowHint = -1;
    private int columnHint = -1;
    private long nextDiscovery;

    internal Bitmap? ReadRow(int width, int height, Func<int,int,bool> visible, Func<Rectangle,Bitmap> copy)
    {
        if (width <= 0 || height <= 0) return null;
        Bitmap? TryColumn(int x)
        {
            if (VisualRow.Depth(height) == 0 || (x != 0 && x != width - 1)) return null;
            bool Clear(int y) => visible(x,y);
            if (!Clear(0) || !Clear(height-1)) return null;
            for (int y=1; y<VisualRow.MarkerWidth; y++) if (!Clear(y)) return null;
            using var marker = copy(new Rectangle(x,0,1,VisualRow.MarkerWidth));
            marker.RotateFlip(RotateFlipType.Rotate270FlipNone);
            if (!VisualRow.Matches(new VisualPixels(marker),0)) return null;
            for (int y=64; y<height; y+=64) if (!Clear(y)) return null;
            var column = copy(new Rectangle(x,0,1,height));
            column.RotateFlip(RotateFlipType.Rotate270FlipNone);
            if (VisualRow.Matches(new VisualPixels(column),0))
            {
                columnHint = x;
                return column;
            }
            column.Dispose();
            return null;
        }
        Bitmap? TryRow(int y)
        {
            if (y < 0 || y >= height || !visible(width - 1,y)) return null;
            for (int x = 0; x < width; x += 64)
                if (!visible(x,y)) return null;
            var row = copy(new Rectangle(0,y,width,1));
            if (VisualRow.Matches(new VisualPixels(row),0)) return row;
            row.Dispose();
            return null;
        }
        if (columnHint >= 0 && TryColumn(columnHint) is { } vertical) return vertical;
        if (VisualRow.Depth(width) > 0 && TryRow(rowHint) is { } cached) return cached;
        if (columnHint < 0 && rowHint < 0 && Environment.TickCount64 < nextDiscovery) return null;
        columnHint = rowHint = -1;
        nextDiscovery = Environment.TickCount64 + 500;
        if ((TryColumn(0) ?? TryColumn(width-1)) is { } edge) return edge;
        if (VisualRow.Depth(width) == 0) return null;
        // Search only the marker columns. Split partially covered bands so an
        // unrelated window at the top does not hide a stripe further down.
        Bitmap? Search(int top, int size)
        {
            bool Clear(int y) => visible(0,y) && visible(VisualRow.MarkerWidth - 1,y);
            bool first = Clear(top), middle = Clear(top + size / 2), last = Clear(top + size - 1);
            if (size == 1 && (!first || !middle || !last)) return null;
            if (!first && !middle && !last) return null;
            if (!first || !middle || !last)
                return Search(top,size / 2) ?? Search(top + size / 2,size - size / 2);
            using var band = copy(new Rectangle(0,top,VisualRow.MarkerWidth,size));
            var pixels = new VisualPixels(band);
            for (int y = 0; y < size; y++)
                if (VisualRow.Matches(pixels,y) && TryRow(top + y) is { } found)
                {
                    rowHint = top + y;
                    return found;
                }
            return null;
        }
        for (int top = 0; top < height; top += 256)
            if (Search(top,Math.Min(256,height - top)) is { } found) return found;
        return null;
    }

    private (Bitmap? Image, string Status) ReadVisible(string gameDirectory)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory)) return (null, "Choose the game folder first.");
        var expected = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameDirectory));
        var foreground = GetForegroundWindow();
        foreach (var (directory, window) in GameWindows().OrderByDescending(w => w.Window == foreground))
        {
            if (!directory.Equals(expected, StringComparison.OrdinalIgnoreCase)) continue;
            if (!GetClientRect(window, out var rect)) return (null, "Game region unavailable.");
            var origin = new NativePoint();
            if (!ClientToScreen(window, ref origin)) return (null, "Game region unavailable.");
            if(rect.Right<150 || rect.Bottom<20)return(null,"Game region too small.");
            bool Visible(int x,int y) => GetAncestor(WindowFromPoint(new(){X=origin.X+x,Y=origin.Y+y}),2)==window;
            Bitmap Copy(Rectangle area)
            {
                var image = new Bitmap(area.Width,area.Height);
                try
                {
                    using var graphics = Graphics.FromImage(image);
                    graphics.CopyFromScreen(origin.X+area.X,origin.Y+area.Y,0,0,image.Size,CopyPixelOperation.SourceCopy);
                    return image;
                }
                catch { image.Dispose(); throw; }
            }
            if (ReadPlaced(rect.Right,rect.Bottom,Visible,Copy) is { } placed)
                return (placed,"Reading the positioned visual display locally.");
            if (ReadRow(rect.Right,rect.Bottom,Visible,Copy) is { } row)
                return (row,"Reading the visible single-pixel stripe locally.");
            var region=VisibleRegion(rect.Right,rect.Bottom,GetDpiForWindow(window),Visible);
            if(region is null)return(null,"The top-left game region is covered; saved position is used.");
            var width=region.Value.Size.Width;var height=region.Value.Size.Height;
            return (Copy(new Rectangle(0,0,width,height)), "Reading the visible location strip locally.");
        }
        return (null, "No visible game window found for this installation.");
    }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr handle, uint flags, StringBuilder path, ref int size);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
}

internal sealed record VisualReceptionStatistics(int FramesPerSecond = 0, int Page = 0, int PageCount = 0,
    int ReceivedContextPages = 0, int TotalContextPages = 0)
{
    internal string Display => $"FPS: {FramesPerSecond} - Page: {(PageCount > 0 ? $"{Page}/{PageCount}" : "--/--")}";
}

internal sealed class VisualLocationReceiver : BackgroundService
{
    // Sample multiple times per one-second display frame so equal-frequency clocks cannot skip pages.
    internal static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
    private readonly RuntimeSettings settings;
    private readonly Func<IReadOnlyCollection<string>> knownCharacters;
    private readonly IVisualLocationCapture capture;
    private readonly VisualLocationCache cache;
    private readonly VisualContextAssembler context;
    private readonly TimeProvider clock;
    private readonly Action<ObservationExport>? contextReceived;
    private readonly Action<PriorityEventNotice>? priorityReceived;
    private readonly Action<string, bool, long>? blockedReceived;
    private PriorityEventNotice? lastNotice;
    private sealed record CharacterPresence(string Id, long EmittedAt, bool RequiresContextImport);
    private CharacterPresence? activeCharacter;
    private readonly Action<string>? diagnostics;
    private readonly Func<IReadOnlyList<string>>? savedContext;
    private IReadOnlyList<string>? seededSnapshot;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,long> contextFrames = new();
    private sealed record Reception(int Rate, long EmittedAt, int Page = 0, int PageCount = 0, long PageEmittedAt = 0,
        int ReceivedContextPages = 0, int TotalContextPages = 0);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,Reception> reception = new();
    private long lastDiagnosticAt;
    private int acceptedLocationFrames,movementSamples;
    private int updatesPerSecond=1;
    private long lastRateAt;
    private bool rateObservedThisTick;
    private int missedRateSamples;
    private VisualGrid? locationGrid,eventGrid,changesGrid,recoveryGrid;
    internal TimeSpan CurrentPollInterval => settings.Current.EnableVisualLocationCapture
        ? missedRateSamples>=4 && missedRateSamples%4==0
            ? TimeSpan.FromTicks(PollInterval.Ticks/updatesPerSecond*9/10) : TimeSpan.FromTicks(PollInterval.Ticks/updatesPerSecond) : PollInterval;

    private void ObserveRate(uint characterHash, int rate, IReadOnlyCollection<string> characters,long? contextEmittedAt=null, long? locationObservedAt=null)
    {
        var matches=characters.Where(id=>VisualLocationPacket.HashCharacter(id)==characterHash).Take(2).ToArray();
        if (matches.Length!=1) return;
        updatesPerSecond=rate; lastRateAt=clock.GetUtcNow().ToUnixTimeSeconds(); rateObservedThisTick=true; missedRateSamples=0;
        var emittedAt = contextEmittedAt ?? locationObservedAt ?? lastRateAt;
        reception.AddOrUpdate(matches[0], new Reception(rate, emittedAt), (_, previous) =>
            emittedAt >= previous.EmittedAt ? previous with { Rate = rate, EmittedAt = emittedAt } : previous);
        if(contextEmittedAt is {} at)contextFrames.AddOrUpdate(matches[0],at,(_,previous)=>Math.Max(previous,at));
    }
    private void ObservePage(VisualContextPacket page, IReadOnlyCollection<string> characters)
    {
        var matches = characters.Where(id => VisualLocationPacket.HashCharacter(id) == page.CharacterHash).Take(2).ToArray();
        if (matches.Length != 1) return;
        reception.AddOrUpdate(matches[0], new Reception(page.UpdatesPerSecond, page.EmittedAt, page.PageIndex + 1, page.PageCount, page.EmittedAt),
            (_, previous) => page.EmittedAt >= previous.PageEmittedAt
                ? previous with { Page = page.PageIndex + 1, PageCount = page.PageCount, PageEmittedAt = page.EmittedAt,
                    ReceivedContextPages=context.RecoveryReceivedPages,TotalContextPages=context.RecoveryPageCount } : previous);
    }
    internal VisualReceptionStatistics ReadReception(string id)
    {
        if (!settings.Current.EnableVisualLocationCapture || !reception.TryGetValue(id, out var value)) return new();
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        var rate = ReceivingGameData(id) && now - value.EmittedAt is >= -2 and <= 3 ? value.Rate : 0;
        return settings.Current.EnableVisualContextImport && now - value.PageEmittedAt is >= -2 and <= 3
            ? new(rate, value.Page, value.PageCount,value.ReceivedContextPages,value.TotalContextPages) : new(rate);
    }
    internal string Status { get; private set; } = "Visual prototype disabled. No screen capture.";
    private readonly Func<bool>? allowDiscovery;
    internal VisualLocationReceiver(RuntimeSettings settings, Func<IReadOnlyCollection<string>> knownCharacters,
        IVisualLocationCapture capture, TimeProvider clock, Action<ObservationExport>? contextReceived = null,
        Action<string, bool, long>? blockedReceived = null, Action<PriorityEventNotice>? priorityReceived = null,
        Action<string>? diagnostics = null, Func<IReadOnlyList<string>>? savedContext = null, Func<bool>? allowDiscovery = null)
    {
        this.settings = settings; this.knownCharacters = knownCharacters; this.capture = capture; cache = new(clock);
        this.diagnostics = diagnostics; this.priorityReceived = priorityReceived; this.clock = clock; context = new(clock); this.contextReceived = contextReceived; this.blockedReceived = blockedReceived;
        this.savedContext = savedContext;
        this.allowDiscovery = allowDiscovery;
    }
    internal VisualLocationPacket? Read(string id) => settings.Current.EnableVisualLocationCapture
        && settings.Current.GameDirectory == captureDirectory ? cache.Read(id) : null;
    internal string? ActiveCharacterId
    {
        get
        {
            var presence = Volatile.Read(ref activeCharacter);
            var current = settings.Current;
            return current.EnableVisualLocationCapture && presence is not null && current.GameDirectory == captureDirectory
                && (!presence.RequiresContextImport || current.EnableVisualContextImport)
                && clock.GetUtcNow().ToUnixTimeSeconds() - presence.EmittedAt is >= -2 and <= 3
                ? presence.Id : null;
        }
    }
    private void ObserveActiveCharacter(string id, long emittedAt, bool requiresContextImport)
    {
        if (activeCharacter is { } previous && emittedAt < previous.EmittedAt) return;
        Volatile.Write(ref activeCharacter, new(id, emittedAt, requiresContextImport));
    }
    internal bool ReceivingGameData(string id) => settings.Current.EnableVisualLocationCapture && settings.Current.GameDirectory == captureDirectory
        && (cache.Read(id) is not null || settings.Current.EnableVisualContextImport && contextFrames.TryGetValue(id,out var at)
            && clock.GetUtcNow().ToUnixTimeSeconds()-at is >=-2 and <=3);
    private string? captureDirectory;
    private string? captureProduct;
    private long? lastDiscovery;
    internal void Tick()
    {
        var current = settings.Current;
        var second = clock.GetUtcNow().ToUnixTimeSeconds();
        if (current.EnableVisualLocationCapture && current.GameDirectory.Length > 0 && lastDiscovery != second)
        {
            lastDiscovery = second;
            try { settings.FollowVisibleGame(current, capture.VisibleGames()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                or System.ComponentModel.Win32Exception or InvalidOperationException)
            { /* Retain the configured connection if Windows cannot identify the active client. */ }
            current = settings.Current;
        }
        if (captureDirectory != current.GameDirectory)
        {
            captureDirectory = current.GameDirectory;
            captureProduct = BundledAssets.Product(captureDirectory);
            cache.Clear(); context.Clear(); seededSnapshot = null; contextFrames.Clear(); lastNotice = null;
            Volatile.Write(ref activeCharacter, null); reception.Clear();
            locationGrid = eventGrid = changesGrid = recoveryGrid = null;
        }
        rateObservedThisTick=false;
        if (clock.GetUtcNow().ToUnixTimeSeconds()-lastRateAt>3) updatesPerSecond=1;
        if (!current.EnableVisualLocationCapture)
        { cache.Clear(); context.Clear(); seededSnapshot=null; contextFrames.Clear(); lastNotice=null; Volatile.Write(ref activeCharacter, null); updatesPerSecond=1; lastRateAt=0; missedRateSamples=0;acceptedLocationFrames=movementSamples=0;
            locationGrid=eventGrid=changesGrid=recoveryGrid=null; reception.Clear();
            Status = "Visual prototype disabled. No screen capture."; return; }
        if (capture is DesktopVisualLocationCapture && captureProduct is null)
        {
            Status = "Select a supported game installation to capture observations.";
            return;
        }
        if (!current.EnableVisualContextImport) { context.Clear(); seededSnapshot=null; contextFrames.Clear(); lastNotice=null; }
        var characters = knownCharacters().Where(id => GameProduct.IsPlayer(id) && (captureProduct is null || BridgeSettings.MatchesId(id, captureProduct))).ToArray();
        bool Allowed(uint hash) => allowDiscovery?.Invoke() != false || characters.Any(id => VisualLocationPacket.HashCharacter(id)==hash);
        if (characters.Length == 0 && !current.EnableVisualContextImport)
        { cache.Clear(); contextFrames.Clear(); Status = "Import a character snapshot or enable visual context import to discover characters."; return; }
        try
        {
            if(current.EnableVisualContextImport && savedContext?.Invoke() is { } saved && !ReferenceEquals(saved,seededSnapshot))
            {
                context.ClearSavedSnapshots();
                foreach (var json in saved)
                {
                    try
                    {
                        if(context.SeedSavedSnapshot(json) is { } restored) contextReceived?.Invoke(restored);
                    }
                    catch(Exception error) when(error is ProtocolException or System.Text.Json.JsonException) { }
                }
                seededSnapshot=saved;
            }
            var result = capture.Read(current.GameDirectory);
            using var frame = result.Image;
            if (frame is null) { Status = result.Status; return; }
            var pixels = new VisualPixels(frame);
            var row = VisualRow.Decode(pixels);
            if (pixels.Height == 1 && row is null)
            {
                Status = "Stripe could not be decoded. Use /acc legacy for the original display.";
                capture.ObserveDecodedFrame(false);
                return;
            }
            var packet = row is null ? VisualStripCodec.Find(pixels,ref locationGrid) : row.Location;
            var decodedFrame=packet is not null;
            VisualGrid? contextGrid=null;
            if (packet?.Fresh(clock.GetUtcNow().ToUnixTimeSeconds())==true) ObserveRate(packet.CharacterHash,packet.UpdatesPerSecond,characters,locationObservedAt:packet.ObservedAt);
            var previous=packet is null?null:characters.Where(id=>VisualLocationPacket.HashCharacter(id)==packet.CharacterHash).Select(cache.Read).FirstOrDefault();
            var accepted=packet is not null && cache.Accept(packet,characters);
            if(accepted)
            {
                ObserveActiveCharacter(characters.Single(id => VisualLocationPacket.HashCharacter(id) == packet!.CharacterHash), packet!.ObservedAt, false);
                acceptedLocationFrames++;
                if(previous is not null && (previous.MapId!=packet!.MapId || previous.X!=packet.X || previous.Y!=packet.Y))movementSamples++;
            }
            Status = accepted
                ? "Visual prototype: fresh validated location packet."
                : "No new valid strip packet. Check /acc visual on; saved location is used after 3 seconds.";
            if (current.EnableVisualContextImport)
            {
                var noticePage = row is null ? VisualContextStripCodec.Find(pixels, VisualContextChannel.Event,ref eventGrid) : row.Event;
                if (noticePage is not null)
                {
                    decodedFrame=true;
                    contextGrid=eventGrid;
                    try
                    {
                        var notice = PriorityEventNotice.Read(noticePage, clock.GetUtcNow().ToUnixTimeSeconds());
                        if (noticePage.Fresh(clock.GetUtcNow().ToUnixTimeSeconds())) ObserveRate(noticePage.CharacterHash,noticePage.UpdatesPerSecond,characters,noticePage.EmittedAt);
                        if (characters.Contains(notice.CharacterId))
                        {
                            ObserveActiveCharacter(notice.CharacterId, noticePage.EmittedAt, true);
                            if (notice != lastNotice) { priorityReceived?.Invoke(notice); lastNotice=notice; }
                        }
                    }
                    catch (Exception error) when (error is ProtocolException or System.Text.Json.JsonException) { }
                }
                var changedPage = row is null ? VisualContextStripCodec.Find(pixels, VisualContextChannel.Changes,ref changesGrid) : row.Changes;
                if (changedPage is not null && !Allowed(changedPage.CharacterHash)) changedPage = null;
                decodedFrame|=changedPage is not null;
                if(changedPage is not null)contextGrid=changesGrid;
                if (changedPage is { IsDelta: true } && changedPage.Fresh(clock.GetUtcNow().ToUnixTimeSeconds()))
                {
                    ObserveRate(changedPage.CharacterHash,changedPage.UpdatesPerSecond,characters,changedPage.EmittedAt);
                    var matches = characters.Where(id => VisualLocationPacket.HashCharacter(id) == changedPage.CharacterHash).Take(2).ToArray();
                    if(matches.Length==1) blockedReceived?.Invoke(matches[0],changedPage.Blocked,changedPage.EmittedAt);
                    var changedExport = context.Accept(changedPage, characters);
                    if (changedExport is not null && (captureProduct is null || BridgeSettings.MatchesId(changedExport.CharacterId, captureProduct)))
                    {
                        ObserveActiveCharacter(changedExport.CharacterId, changedPage.EmittedAt, true);
                        contextReceived?.Invoke(changedExport);
                    }
                }
                var page = row is null ? VisualContextStripCodec.Find(pixels,VisualContextChannel.Recovery,ref recoveryGrid) : row.Recovery;
                if (page is not null && !Allowed(page.CharacterHash)) page = null;
                decodedFrame|=page is not null;
                if(page is not null)contextGrid=recoveryGrid;
                if (page is not null && page.Fresh(clock.GetUtcNow().ToUnixTimeSeconds()))
                {
                    var matches = characters.Where(id => VisualLocationPacket.HashCharacter(id) == page.CharacterHash).Take(2).ToArray();
                    if (matches.Length == 1)
                    {
                        ObserveRate(page.CharacterHash,page.UpdatesPerSecond,characters,page.EmittedAt);
                        ObservePage(page, characters);
                        blockedReceived?.Invoke(matches[0], page.Blocked, page.EmittedAt);
                    }
                    var export = context.Accept(page, characters,recoveryChannel:true);
                    if(matches.Length==1)ObservePage(page,characters);
                    if (export is not null && (captureProduct is null || BridgeSettings.MatchesId(export.CharacterId, captureProduct)))
                    {
                        // The assembler has now validated the full identity, not just its hash.
                        ObserveRate(page.CharacterHash,page.UpdatesPerSecond,[export.CharacterId],page.EmittedAt);
                        ObservePage(page, [export.CharacterId]);
                        ObserveActiveCharacter(export.CharacterId, page.EmittedAt, true);
                        if(matches.Length==0) blockedReceived?.Invoke(export.CharacterId,page.Blocked,page.EmittedAt);
                        contextReceived?.Invoke(export);
                    }
                    Status += lastNotice is null ? "" : $" Event: {lastNotice.Kind}; waiting context is shown in the advice status.";
                    Status += export is null ? " "+context.RecoveryProgress : " Complete visual context queued for local import.";
                    if(context.LastRejection.Length>0)Status+=" "+context.LastRejection;
                }
                else if(page is not null)
                    Status += $" Context packet rejected: source age {clock.GetUtcNow().ToUnixTimeSeconds()-page.ObservedAt}s; emitted age {clock.GetUtcNow().ToUnixTimeSeconds()-page.EmittedAt}s.";
                else Status += " No context page decoded; position reception does not establish context reception.";
            }
            Status += $" Display: {updatesPerSecond} updates/sec (automatic).";
            // Location cells are twice the context cell size. A valid context page can
            // fit even when the extended position row is cut off at the capture edge.
            if (row is not null) Status += " Single-pixel stripe.";
            else if (packet is not null && locationGrid is { Binary:true } location)
                capture.ObserveStripWidth((int)Math.Ceiling(location.Left + VisualBinaryStrip.CorpseColumns*location.Cell + 2));
            else if (packet is null && decodedFrame && contextGrid is { Binary:true } measured)
                capture.ObserveStripWidth((int)Math.Ceiling(measured.Left + 2*VisualBinaryStrip.CorpseColumns*measured.Cell + 2));
            capture.ObserveDecodedFrame(decodedFrame);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or ExternalException or IOException)
        { Status = "Visual capture unavailable; saved location is used. No input or bypass was attempted."; }
        finally
        {
            // Shift discovery phase occasionally, so a 4 Hz display cannot alias a 250 ms lost-frame boundary forever.
            if(!rateObservedThisTick) missedRateSamples=missedRateSamples>=1000000?1:missedRateSamples+1;
            var now = clock.GetUtcNow().ToUnixTimeSeconds();
            if (now - lastDiagnosticAt >= 10)
            {
                lastDiagnosticAt = now;
                diagnostics?.Invoke(Status+$" Validated location frames: {acceptedLocationFrames}; movement samples: {movementSamples}.");
                acceptedLocationFrames=movementSamples=0;
            }
        }
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var timer = new PeriodicTimer(PollInterval);
            do { Tick(); timer.Period=CurrentPollInterval; } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally { cache.Clear(); contextFrames.Clear(); reception.Clear(); Volatile.Write(ref activeCharacter, null); }
    }
}
