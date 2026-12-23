namespace AzerothAICompanion.Bridge;

internal readonly record struct VisualGrid(double Left,double Top,double Cell,bool Binary=false,bool Compact=false);

/// <summary>Fits a square pixel grid to the three visible header blocks after display scaling.</summary>
internal static class VisualStripSampling
{
    internal static bool Matches(VisualPixels image,VisualGrid grid,Color[] header,int columns,int rows,bool binary=false)
    {
        if (grid.Cell<=0 || grid.Left<0 || grid.Top<0 || grid.Left+columns*grid.Cell>image.Width
            || grid.Top+rows*grid.Cell>image.Height) return false;
        for(var i=0;i<header.Length;i++)
            if(!Near(image.GetPixel((int)(grid.Left+(i+.5)*grid.Cell),(int)(grid.Top+.5*grid.Cell)),header[i],binary)) return false;
        return true;
    }
    internal static bool Near(Color a, Color b,bool binary=false)
    {
        if (!binary) return Math.Abs(a.R-b.R)<=5 && Math.Abs(a.G-b.G)<=5 && Math.Abs(a.B-b.B)<=5;
        // Uniform brightness/gamma changes preserve the ordering of primary/complement colors.
        var low=Math.Min(a.R,Math.Min(a.G,a.B));var high=Math.Max(a.R,Math.Max(a.G,a.B));
        return high-low>=24 && (b.R==255?high-a.R:a.R-low)<=12
            && (b.G==255?high-a.G:a.G-low)<=12 && (b.B==255?high-a.B:a.B-low)<=12;
    }

    internal static IEnumerable<(double Left, double Top, double Cell)> Grids(VisualPixels image,
        int x, int y, Color[] header, int columns, int rows, double maximumCell,bool binary=false)
    {
        if (!Near(image.GetPixel(x, y), header[0],binary)
            || x > 0 && Near(image.GetPixel(x - 1, y), header[0],binary)) yield break;
        // Packed channels have no blank separator: the preceding payload can end in
        // the first header color. Fit every candidate row and let full packet validation
        // reject wrong offsets instead of discarding that valid header before fitting.
        var right = x;
        foreach (var color in header)
        {
            var start = right;
            while (right < image.Width && Near(image.GetPixel(right, y), color,binary)) right++;
            if (right == start) yield break;
        }

        // Independently rounded texture edges can differ by a pixel. Fit the full grid at a
        // resolution whose accumulated error stays below a quarter pixel at the last column.
        var minimum = Math.Max(1, (right - x - 1) / (double)header.Length);
        var maximum = Math.Min(maximumCell, (right - x + 1) / (double)header.Length);
        var precision = columns * 4;
        for (var step = (int)Math.Ceiling(minimum * precision); step <= Math.Floor(maximum * precision); step++)
        {
            var cell = step / (double)precision;
            foreach (var dx in new[] { 0d, -.25, .25, -.5, .5 })
                foreach (var dy in new[] { 0d, -.25, .25, -.5, .5 })
                {
                    var left = x + dx; var top = y + dy;
                    if (left < 0 || top < 0 || left + columns * cell > image.Width
                        || top + rows * cell > image.Height) continue;
                    if (header.Select((color, index) => Near(image.GetPixel((int)(left + (index + .5) * cell),
                        (int)(top + .5 * cell)), color,binary)).All(match => match))
                        yield return (left, top, cell);
                }
        }
    }
}
