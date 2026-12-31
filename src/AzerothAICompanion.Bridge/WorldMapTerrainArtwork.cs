using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal static class WorldMapTerrainArtwork
{
    private sealed record Layer(int MapId, string[] BaseHashes, int FrameWidth, int FrameHeight,
        int X, int Y, string Sha256, string? ClientKey);

    internal static void Apply(ZipArchive archive, int mapId, string baseHash, Bitmap frame, string? clientKey = null)
    {
        var stem = clientKey is null ? $"{mapId}" : $"{mapId}.terrain";
        try
        {
            if (archive.GetEntry($"{stem}.json") is not { Length: > 0 and <= 65536 } receipt ||
                archive.GetEntry($"{stem}.png") is not { Length: > 0 and <= 2097152 } picture) return;
            using var receiptStream = receipt.Open();
            var source = JsonSerializer.Deserialize<Layer>(receiptStream, Protocol.Json);
            if (source is null || source.MapId != mapId || source.ClientKey != clientKey ||
                source.BaseHashes?.Contains(baseHash, StringComparer.OrdinalIgnoreCase) != true ||
                source.FrameWidth != frame.Width || source.FrameHeight != frame.Height) return;

            using var encoded = picture.Open();
            using var bytes = new MemoryStream((int)picture.Length);
            encoded.CopyTo(bytes);
            if (!Convert.ToHexString(SHA256.HashData(bytes.GetBuffer().AsSpan(0, (int)bytes.Length)))
                    .Equals(source.Sha256, StringComparison.OrdinalIgnoreCase)) return;
            bytes.Position = 0;
            using var overlay = Image.FromStream(bytes);
            if (source.X < 0 || source.Y < 0 || source.X > frame.Width - overlay.Width ||
                source.Y > frame.Height - overlay.Height) return;
            using var graphics = Graphics.FromImage(frame);
            graphics.DrawImageUnscaled(overlay, source.X, source.Y);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            // Optional artwork cannot prevent the underlying map from opening.
        }
    }
}
