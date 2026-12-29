using System.Threading.Tasks;
using ImageMagick;

namespace GifProcessorApp
{
    // Applies a WindField displacement field to an image, one frame at a time. Per output pixel we
    // inverse-map to a displaced source position and bilinearly sample it, giving the sway look of wind
    // rolling over a field. Done with direct RGBA byte buffers + Parallel.For (no ImageMagick Drawables /
    // Q8 Displace map), edge-clamped at the borders.
    public static class WindRenderer
    {
        // Renders `source` displaced by the wind field at absolute time t (seconds). Returns a new image
        // the same size as the source; the caller owns it.
        public static MagickImage RenderFrame(IMagickImage<byte> source, double t, WindGust[] gusts, WindMedium medium)
        {
            uint w = source.Width;
            uint h = source.Height;
            int iw = (int)w;
            int ih = (int)h;

            byte[] src = RgbaPixels.Read(source);
            byte[] dst = new byte[src.Length];

            Parallel.For(0, ih, y =>
            {
                int rowBase = y * iw * 4;
                for (int x = 0; x < iw; x++)
                {
                    // (dx, dy) is how far the content moves, so this pixel comes from the opposite side.
                    var (dx, dy) = WindField.Displacement(x, y, t, gusts, medium);
                    RgbaPixels.SampleBilinear(src, iw, ih, x - dx, y - dy, dst, rowBase + x * 4);
                }
            });

            return RgbaPixels.ToImage(dst, w, h);
        }
    }
}
