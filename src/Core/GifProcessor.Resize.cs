using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FFMpegCore;
using ImageMagick;
using SteamGifCropper;
using SteamGifCropper.Properties;

namespace GifProcessorApp
{
    public static partial class GifProcessor
    {
        // Resizes a GIF to exactly width x height at `fps` without changing its playback speed. Uses FFmpeg
        // when it works and ImageMagick otherwise. The result is written next to the output and moved into
        // place at the end, so a failed or cancelled run leaves no partial file and output may equal input.
        internal static async Task ResizeAndRefps(GifToolMainForm mainForm, string input, string output,
            int width, int height, int fps, CancellationToken cancellation = default)
        {
            ImageInputValidator.ValidateGif(input);
            string endStatus = Resources.Status_Ready;
            string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output)), $"{Guid.NewGuid():N}.tmp.gif");
            try
            {
                try
                {
                    await ResizeWithFfmpeg(mainForm, input, temp, width, height, fps, cancellation);
                }
                catch (Exception ex) when (!cancellation.IsCancellationRequested)
                {
                    System.Diagnostics.Debug.WriteLine($"FFmpeg resize failed: {ex.Message}");
                    SetStatusText(mainForm, Resources.Status_FFmpegFallback);
                    await Task.Run(() => ResizeWithMagick(mainForm, input, temp, width, height, fps, cancellation), cancellation);
                }
                File.Move(temp, output, true);
                endStatus = Resources.Status_Done;
            }
            finally
            {
                File.Delete(temp);
                SetStatusText(mainForm, endStatus);
                SetProgressBar(mainForm?.pBarTaskStatus, 0, 100);
            }
        }

        private static async Task ResizeWithFfmpeg(GifToolMainForm mainForm, string input, string output,
            int width, int height, int fps, CancellationToken cancellation)
        {
            TimeSpan duration = TimeSpan.FromMilliseconds(GifInfo.Read(input).DurationCs * 10);
            SetStatusText(mainForm, Resources.Status_ConvertingVideo);

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(CreateFfmpegCancellationToken(), cancellation);
            await Task.Run(() => RunFfmpeg(FFMpegArguments
                .FromFileInput(input)
                .OutputToFile(output, true, options =>
                {
                    options.ForceFormat("gif")
                           .WithCustomArgument($"-filter_complex \"{FfmpegResizeFilter(width, height, fps)}\"")
                           .WithCustomArgument("-loop 0");
                    ApplyThreadLimit(options);
                })
                .NotifyOnPercentageProgress(p => SetProgressBar(mainForm?.pBarTaskStatus, (int)p, 100), duration), linked.Token), cancellation);
        }

        // A palette built from the clip itself; FFmpeg's default one degrades the colours badly.
        internal static string FfmpegResizeFilter(int width, int height, int fps) =>
            $"[0:v]fps={fps},scale={width}:{height}:flags=lanczos,split[a][b];[a]palettegen[p];[b][p]paletteuse";

        private static void ResizeWithMagick(GifToolMainForm mainForm, string input, string output,
            int width, int height, int fps, CancellationToken cancellation)
        {
            using var source = LoadCoalesceWithProgress(mainForm, input);
            SetStatusText(mainForm, Resources.Status_PreparingFrames);
            var size = new MagickGeometry((uint)width, (uint)height) { IgnoreAspectRatio = true };
            for (int i = 0; i < source.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                source[i].ResetPage();
                source[i].Resize(size);
                SetProgressBar(mainForm?.pBarTaskStatus, i + 1, source.Count);
            }

            int delay = GifTiming.DelayForFps(fps);
            using var result = new MagickImageCollection();
            foreach (int index in GifTiming.ResampleIndices(source.Select(f => (int)f.AnimationDelay).ToArray(), delay))
            {
                var frame = source[index].Clone();
                frame.AnimationDelay = (uint)delay;
                result.Add(frame);
            }
            result[0].AnimationIterations = 0;
            cancellation.ThrowIfCancellationRequested();
            OptimizeAndWriteWithProgress(mainForm, result, output);
        }
    }
}
