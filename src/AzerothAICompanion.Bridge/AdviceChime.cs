namespace AzerothAICompanion.Bridge;

internal static class AdviceChime
{
    // Two bright, rising strikes. The first is already decaying when the second rings out.
    internal static MemoryStream Create()
    {
        const int rate = 44100, frames = rate * 6 / 5, bytes = frames * 2;
        var wave = new MemoryStream(44 + bytes);
        using var writer = new BinaryWriter(wave, System.Text.Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(36 + bytes);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1); // PCM
        writer.Write((short)1); // mono
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(bytes);
        for (var i = 0; i < frames; i++)
        {
            var t = (double)i / rate;
            var envelope = Math.Min(1, (frames - 1 - i) / (.05 * rate));
            var tone = Strike(t, 1174.66) + Strike(t - .24, 1567.98);
            writer.Write((short)(short.MaxValue * envelope * tone));
        }
        wave.Position = 0;
        return wave;
    }

    private static double Strike(double t, double pitch)
    {
        if (t <= 0) return 0;
        var phase = Math.Tau * pitch * t;
        return Math.Min(1, t / .003) * (
            .46 * Math.Sin(phase) * Math.Exp(-4.8 * t)
          + .22 * Math.Sin(2.01 * phase) * Math.Exp(-8 * t)
          + .09 * Math.Sin(3.13 * phase) * Math.Exp(-15 * t));
    }
}
