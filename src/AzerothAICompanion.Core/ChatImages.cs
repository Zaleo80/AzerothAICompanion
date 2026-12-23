using System.Buffers.Binary;
using System.Text.Json.Serialization;

namespace AzerothAICompanion.Core;

/// <summary>Explicitly pasted, request-scoped PNG data. Never part of automatic context or saved notes.</summary>
public sealed record ChatImage(string PngBase64, int Width, int Height)
{
    [JsonIgnore] public string DataUrl => "data:image/png;base64," + PngBase64;
}

public static class ChatImages
{
    public const int MaximumCount = 4, MaximumImageBytes = 4_000_000, MaximumTotalBytes = 12_000_000,
        MaximumDimension = 4096;
    public const string ImageOnlyQuestion = "Help me understand the attached images using the supplied context.";

    public static ChatImage[] Capture(IReadOnlyList<ChatImage>? images, bool chat)
    {
        var result = images?.ToArray() ?? [];
        if (result.Length == 0) return result;
        if (!chat) throw new ProtocolException("Images can only be sent with an explicit Chat request.");
        if (result.Length > MaximumCount) throw new ProtocolException("Attach up to four images per Chat message.");
        var total = 0;
        foreach (var image in result)
        {
            if (image is null || string.IsNullOrEmpty(image.PngBase64)
                || image.PngBase64.Length > (MaximumImageBytes + 2) / 3 * 4)
                throw new ProtocolException("Each pasted image must be a PNG of at most 4 MB.");
            byte[] data;
            try { data = Convert.FromBase64String(image.PngBase64); }
            catch (FormatException) { throw new ProtocolException("Invalid pasted image data."); }
            if (data.Length is < 24 or > MaximumImageBytes || !data.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
                || !data.AsSpan(12, 4).SequenceEqual("IHDR"u8)
                || image.Width is < 1 or > MaximumDimension || image.Height is < 1 or > MaximumDimension
                || BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16, 4)) != image.Width
                || BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20, 4)) != image.Height)
                throw new ProtocolException("Invalid or oversized pasted PNG image.");
            total += data.Length;
        }
        if (total > MaximumTotalBytes) throw new ProtocolException("Pasted images allow up to 12 MB per Chat message.");
        return result;
    }
}
