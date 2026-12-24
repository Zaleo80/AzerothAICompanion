using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed partial class MapCanvas
{
    private RetailRoads? roads;
    private string? roadOwner;
    private RetailRoads.Cell? startRoad;
    private List<RetailRoads.Cell> roadPath = [];
    private string roadHint = "";
    private Bitmap? roadLayer;
    private CancellationTokenSource? roadJob;
    internal bool RoadsVisible => roads != null;
    internal bool MatchesRoads(RetailRoads? value, string? owner) => roads == value && roadOwner == owner;

    private void ClearRoadLayer()
    {
        roadJob?.Cancel();
        roadJob?.Dispose();
        roadJob = null;
        roadLayer?.Dispose();
        roadLayer = null;
    }

    internal async void SetRoads(RetailRoads? value, string? owner)
    {
        ClearRoadLayer();
        roads = value;
        roadOwner = owner;
        roadPath.Clear();
        startRoad = null;
        roadHint = "Loading terrain…";
        Invalidate();
        if (value == null) return;
        roadJob = new();
        var token = roadJob.Token;
        const int width = 1536, height = 1024;
        try
        {
            var pixels = await Task.Run(() => value.Overlay(width,height,token),token);
            if (token.IsCancellationRequested) return;
            roadLayer = new Bitmap(width,height,PixelFormat.Format32bppArgb);
            var bits = roadLayer.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,roadLayer.PixelFormat);
            try { Marshal.Copy(pixels,0,bits.Scan0,pixels.Length); }
            finally { roadLayer.UnlockBits(bits); }
            roadHint = "Shift+click to start";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            if (token.IsCancellationRequested) return;
            roadHint = "Terrain unavailable";
        }
        Invalidate();
    }

    private async void SelectRoad(MapPoint point)
    {
        if (roadLayer == null || roads == null || roadJob == null) return;
        var map = roads;
        var cell = map.Nearest(point,true);
        if (cell == null) roadHint = "Select a marked point in one zone";
        else if (startRoad == null)
        {
            roadJob.Cancel();
            roadJob.Dispose();
            roadJob = new();
            startRoad = cell;
            roadPath = [cell];
            roadHint = "Shift+click the destination";
        }
        else
        {
            var from = startRoad;
            startRoad = null;
            var token = roadJob.Token;
            roadHint = "Searching…";
            Invalidate();
            try
            {
                var path = await Task.Run(() => map.Route(from,cell,true,token),token);
                if (token.IsCancellationRequested) return;
                roadPath = path;
                roadHint = (from.Region != cell.Region ? "Choose points in the same map region" :
                    path.Count == 0 ? "No continuous path found" :
                    path.Any(c=>c.Water) ? "Includes swimming" :
                    path.All(c => c.Painted) ? "Road" : "Includes open terrain") + " · Shift+click to restart";
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        }
        Invalidate();
    }

    private void DrawRoads(Graphics g, RectangleF rect)
    {
        if (roads == null) return;
        if (roadLayer != null) g.DrawImage(roadLayer,rect);
        if (roadPath.Count > 1)
        {
            using var pen = new Pen(Color.Gold, 4);
            g.DrawLines(pen, roadPath.Select(c => Project(c.Position)).ToArray());
        }
        if (roadPath.Count > 0)
            foreach (var cell in new[] { roadPath[0], roadPath[^1] })
            {
                var p = Project(cell.Position);
                g.FillEllipse(Brushes.Gold, p.X-5,p.Y-5,10,10);
            }
        TextRenderer.DrawText(g, "Retail preview · Blue roads · Green terrain · Access unverified",
            Font, new Point(8,Height-2*Font.Height-14), Color.White, Color.Black);
        TextRenderer.DrawText(g, roadHint, Font, new Point(8,Height-Font.Height-12), Color.Gold, Color.Black);
    }
}
