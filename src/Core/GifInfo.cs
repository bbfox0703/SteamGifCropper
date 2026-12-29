using System.Drawing;
using System.IO;
using System.Linq;
using ImageMagick;
using SteamGifCropper;

namespace GifProcessorApp
{
    // Dimensions and timing of a GIF, read without decoding its pixels.
    internal sealed class GifInfo
    {
        public Size Size { get; private init; }
        public int Frames { get; private init; }
        public long DurationCs { get; private init; }
        public double Fps => 100.0 * Frames / DurationCs;

        public static GifInfo Read(string path)
        {
            ImageInputValidator.ValidateGif(path);

            // Steam-ready files end in 0x21, which ImageMagick rejects.
            byte[] data = File.ReadAllBytes(path);
            if (data[^1] == 0x21) data[^1] = 0x3B;

            using var frames = new MagickImageCollection();
            frames.Ping(data);
            int[] delays = GifTiming.ToCentiseconds(frames
                .Select(f => ((long)f.AnimationDelay, (int)f.AnimationTicksPerSecond)).ToArray());
            return new GifInfo { Size = CanvasSize(frames[0]), Frames = delays.Length, DurationCs = delays.Sum(d => (long)d) };
        }

        // Size of the whole canvas: the first frame of an animation may cover only part of it.
        public static Size CanvasSize(IMagickImage frame) => new Size(
            (int)(frame.Page.Width > 0 ? frame.Page.Width : frame.Width),
            (int)(frame.Page.Height > 0 ? frame.Page.Height : frame.Height));
    }
}
