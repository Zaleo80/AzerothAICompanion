using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class ChatComposerTextBox : TextBox
{
    internal bool CanSend;
    internal string? Channel;
    internal string Command => Text.StartsWith('/') ? Text.Split((char[]?)null, 2)[0].ToLowerInvariant() : "";
    internal bool KeepNote => Channel == "/keep" || Channel is null && Command == "/keep";

    protected override void OnTextChanged(EventArgs e)
    {
        if (Channel is null && Command is "/keep" or "/say" or "/s" && TextLength > Command.Length)
        {
            Channel = Command;
            Text = Text[(Channel.Length + 1)..].TrimStart('\r', '\n');
            SelectionStart = TextLength;
            return;
        }
        base.OnTextChanged(e);
    }

    internal Func<Image?> ReadClipboardImage = Clipboard.GetImage;
    internal event Action<Image>? ImagePasted;
    internal event Action<string>? PasteFailed;
    internal event Action? CancelInput;

    private bool TryPasteImage()
    {
        try
        {
            using var image = ReadClipboardImage();
            if (image is null) return false;
            ImagePasted?.Invoke(image);
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException or ArgumentException
            or InvalidOperationException or ProtocolException or OutOfMemoryException)
        { PasteFailed?.Invoke(error is ProtocolException ? error.Message : "The clipboard image could not be pasted. Copy the image and try again."); }
        return true;
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keys)
    {
        // Consume Escape before the map's KeyPreview can exit full screen.
        if (keys == Keys.Escape && Focused && CancelInput is { } cancel)
        {
            cancel();
            return true;
        }
        if (keys is (Keys.Control | Keys.V) or (Keys.Shift | Keys.Insert) && TryPasteImage()) return true;
        return base.ProcessCmdKey(ref message, keys);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x302 && TryPasteImage()) return; // WM_PASTE, including the native Paste menu.
        base.WndProc(ref message);
    }
}

internal sealed class ChatImageAttachments : FlowLayoutPanel
{
    private readonly List<ChatImage> images = [];
    internal ChatImage[] Snapshot() => images.ToArray();

    internal ChatImageAttachments()
    {
        Name = "ChatImages"; Dock = DockStyle.Bottom; Height = 68;
        WrapContents = false; AutoScroll = true; Visible = false;
        AccessibleName = "Images attached to the next Chat message";
    }

    internal void AddImage(Image source)
    {
        if (images.Count >= ChatImages.MaximumCount) throw new ProtocolException("Attach up to four images per Chat message.");
        var scale = Math.Min(1d, (double)ChatImages.MaximumDimension / Math.Max(source.Width, source.Height));
        using var normalized = new Bitmap(Math.Max(1, (int)Math.Round(source.Width * scale)), Math.Max(1, (int)Math.Round(source.Height * scale)), PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(normalized))
        {
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(source, new Rectangle(0, 0, normalized.Width, normalized.Height));
        }
        using var stream = new MemoryStream();
        normalized.Save(stream, ImageFormat.Png);
        if (stream.Length > ChatImages.MaximumImageBytes)
            throw new ProtocolException("Each pasted image allows up to 4 MB. Paste a smaller image or crop it first.");
        var image = new ChatImage(Convert.ToBase64String(stream.ToArray()), normalized.Width, normalized.Height);
        var captured = ChatImages.Capture([.. images, image], true);
        Restore(captured);
    }

    internal void Restore(IReadOnlyList<ChatImage> attachments)
    {
        ClearImages();
        images.AddRange(attachments);
        foreach (var image in images)
        {
            var tile = new ChatSurface { Width = 104, Height = 54, Margin = new Padding(0, 0, 6, 0) };
            using var stream = new MemoryStream(Convert.FromBase64String(image.PngBase64));
            using var full = Image.FromStream(stream);
            var thumbnail = new Bitmap(72, 50);
            using (var graphics = Graphics.FromImage(thumbnail))
            {
                var scale = Math.Min(72d / full.Width, 50d / full.Height);
                var width = Math.Max(1, (int)(full.Width * scale)); var height = Math.Max(1, (int)(full.Height * scale));
                graphics.DrawImage(full, new Rectangle((72 - width) / 2, (50 - height) / 2, width, height));
            }
            var preview = new PictureBox { Dock = DockStyle.Fill, Image = thumbnail, SizeMode = PictureBoxSizeMode.CenterImage,
                AccessibleName = $"Attached image {images.IndexOf(image) + 1}, {image.Width} by {image.Height} pixels" };
            preview.Disposed += (_, _) => thumbnail.Dispose();
            var remove = new Button { Name = "RemoveChatImage", Text = "×", Dock = DockStyle.Right, Width = 28,
                AccessibleName = "Remove attached image" };
            remove.Click += (_, _) => Restore(images.Where(candidate => !ReferenceEquals(candidate, image)).ToArray());
            tile.Controls.Add(preview); tile.Controls.Add(remove); Controls.Add(tile);
        }
        Visible = images.Count > 0;
    }

    internal void ClearImages()
    {
        foreach (var control in Controls.Cast<Control>().ToArray()) control.Dispose();
        Controls.Clear(); images.Clear(); Visible = false;
    }
}
