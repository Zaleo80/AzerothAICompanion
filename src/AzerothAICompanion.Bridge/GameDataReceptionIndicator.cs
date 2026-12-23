using System.Drawing.Drawing2D;

namespace AzerothAICompanion.Bridge;

/// <summary>Draws a font-sized reception light on the status text's vertical center.</summary>
internal sealed class GameDataReceptionIndicator : Label
{
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var diameter=Math.Min(Font.SizeInPoints*e.Graphics.DpiY/72f,
            Math.Min(ClientSize.Width-Padding.Horizontal,ClientSize.Height-Padding.Vertical));
        if(diameter<=0)return;
        var textHeight=TextRenderer.MeasureText(e.Graphics,"Mg",Font,Size.Empty,
            TextFormatFlags.SingleLine|TextFormatFlags.NoPadding).Height;
        var centerX=Padding.Left+(ClientSize.Width-Padding.Horizontal)/2f;
        var centerY=Padding.Top+textHeight/2f;
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using var brush=new SolidBrush(ForeColor);
        e.Graphics.FillEllipse(brush,centerX-diameter/2,centerY-diameter/2,diameter,diameter);
    }
}
