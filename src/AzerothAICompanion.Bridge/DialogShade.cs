using System.Runtime.InteropServices;

namespace AzerothAICompanion.Bridge;

// Windows composites this child over the live map and chat. No snapshot or extra desktop window.
internal sealed class DialogShade : Control
{
    private const int Layered = 0x80000, Transparent = 0x20;
    private const uint Alpha = 2;

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(nint handle, uint key, byte opacity, uint flags);

    private DialogShade()
    {
        Name = "DialogShade";
        BackColor = Color.Black;
        TabStop = false;
        SetStyle(ControlStyles.Selectable, false);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            // Pass mouse input through to modeless views. Modal cards disable their siblings.
            parameters.ExStyle |= Layered | Transparent;
            return parameters;
        }
    }

    internal static void RefreshFor(Form shell)
    {
        var shade = shell.Controls.OfType<DialogShade>().SingleOrDefault();
        var cards = shell.Controls.OfType<DialogCard>().ToArray();
        if (cards.Length == 0)
        {
            shade?.Dispose();
            return;
        }

        if (shade is null)
        {
            shade = new DialogShade { Bounds = shell.ClientRectangle, Visible = false,
                Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom };
            shell.Controls.Add(shade);
        }
        // Keep a single layer across nested dialogs so the background never gets progressively darker.
        var modal = cards[0].IsModal;
        shell.Controls.SetChildIndex(shade, modal ? 1 : cards.Length);
        shade.opacity = modal ? (byte)130 : (byte)62;
        shade.Visible = true;
        if (shade.IsHandleCreated) shade.ApplyOpacity();
    }

    private byte opacity;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyOpacity();
    }

    private void ApplyOpacity()
    {
        if (!SetLayeredWindowAttributes(Handle, 0, opacity, Alpha))
            Visible = false;
    }
}
