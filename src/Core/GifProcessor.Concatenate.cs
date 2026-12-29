using ImageMagick;
using SteamGifCropper;
using SteamGifCropper.Properties;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GifProcessorApp
{
    public static partial class GifProcessor
    {
        public static async Task ConcatenateGifs(GifToolMainForm mainForm, GifConcatenationSettings settings)
        {
            if (settings.GifFilePaths == null || settings.GifFilePaths.Count < 2)
            {
                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                    Resources.ConcatenateDialog_RequireMinGifs,
                    Resources.Title_Error,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // Validate all files are genuine GIFs
            ImageInputValidator.ValidateGifs(settings.GifFilePaths);

            // Validate all files exist
            foreach (string filePath in settings.GifFilePaths)
            {
                if (!File.Exists(filePath))
                {
                    WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                        string.Format(Resources.MergeDialog_FileNotFound, Path.GetFileName(filePath)),
                        Resources.Title_Error,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }

            // gifsicle gates on the dialog's own flag, not chkGifsicle, but still honors the shared
            // size threshold + lossy/palette/optimize/dither controls.
            var gifsicle = CaptureGifsicleSnapshot(mainForm, settings.UseGifsicleOptimization, true);
            mainForm.Enabled = false;
            try
            {
                SetProgressRange(mainForm, 0, 100);
                SetProgressBar(mainForm.pBarTaskStatus, 0, 100);
                SetStatusText(mainForm, Resources.Status_Loading);

                bool finished = await Task.Run(async () =>
                {
                    if (!ConcatenateClips(mainForm, settings)) return false;
                    await OptimizeWithGifsicleIfEnabled(mainForm, gifsicle, settings.OutputFilePath);
                    SetProgressBar(mainForm.pBarTaskStatus, 100, 100);
                    return true;
                });
                if (!finished)
                {
                    SetStatusText(mainForm, Resources.Status_Ready);
                    return;
                }

                SetStatusText(mainForm, Resources.Status_Done);

                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                    string.Format("GIF concatenation completed successfully!\nSaved as: {0}", settings.OutputFilePath),
                    Resources.Title_Success,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                SetStatusText(mainForm, Resources.Status_Error);
                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                    string.Format(Resources.Error_Occurred, ex.Message),
                    Resources.Title_Error,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                mainForm.Enabled = true;
                SetProgressBar(mainForm.pBarTaskStatus, 0, 100);
            }
        }

        // Returns false if the user declines the large-memory warning.
        private static bool ConcatenateClips(GifToolMainForm mainForm, GifConcatenationSettings settings)
        {
            var clips = new List<MagickImageCollection>();
            try
            {
                foreach (string path in settings.GifFilePaths)
                {
                    clips.Add(LoadCoalesceWithProgress(mainForm, path));
                }

                uint width = clips.Max(c => c[0].Width);
                uint height = clips.Max(c => c[0].Height);
                if (settings.UnifyDimensions)
                {
                    SetStatusText(mainForm, Resources.Status_PreparingFrames);
                    foreach (var clip in clips.Where(c => c[0].Width != width || c[0].Height != height))
                    {
                        foreach (var frame in clip) frame.Resize(width, height); // keeps the aspect ratio
                    }
                }

                int delayCs = DetermineTargetDelay(settings, clips);
                var sourceFrames = clips.Select(c => ResampleToDelay(c, delayCs)).ToArray();

                using var palette = settings.PaletteMode == PaletteUnificationMode.UseReference
                    ? BuildReferencePalette(clips, settings.ReferencePaletteGifIndex, settings.UseStrongPaletteWeighting)
                    : null;

                using var result = JoinClips(mainForm, clips, sourceFrames, settings, delayCs, width, height);
                if (result == null) return false;
                foreach (var clip in clips) clip.Dispose(); // free the sources before the palette pass

                if (palette != null)
                {
                    RunMagickWithProgress(mainForm, result, Resources.Status_MappingSharedPalette,
                        () => result.Remap(palette, CreatePaletteSettings()));
                }
                else
                {
                    QuantizeToSharedPalette(mainForm, result);
                }

                result[0].AnimationIterations = 0; // loop forever, even if the first clip plays only once
                OptimizeAndWriteWithProgress(mainForm, result, settings.OutputFilePath);
                return true;
            }
            finally
            {
                foreach (var clip in clips) clip.Dispose();
            }
        }

        private static int DetermineTargetDelay(GifConcatenationSettings settings, List<MagickImageCollection> clips)
        {
            if (settings.FpsMode == FpsUnificationMode.Custom) return GifTiming.DelayForFps(settings.CustomFps);

            int reference = settings.ReferenceFpsGifIndex;
            if (settings.FpsMode == FpsUnificationMode.UseReference && reference >= 0 && reference < clips.Count)
            {
                return TypicalDelay(clips[reference]);
            }
            // A still picture has no frame rate of its own.
            var animated = clips.Where(c => c.Count > 1).ToList();
            return (animated.Count > 0 ? animated : clips).Min(TypicalDelay);
        }

        // The median, so that one long-held frame doesn't make a smooth clip look slow.
        private static int TypicalDelay(MagickImageCollection clip)
        {
            int[] delays = GetDelaysCs(clip).OrderBy(d => d).ToArray();
            return Math.Max(GifTiming.MinDelayCs, delays[delays.Length / 2]);
        }

        // Gives every frame the same delay by repeating or dropping frames, so the clip keeps its speed.
        // Returns the original frame index of every new frame.
        private static int[] ResampleToDelay(MagickImageCollection clip, int delayCs)
        {
            using var source = new MagickImageCollection();
            int[] indices = GifTiming.ResampleIndices(GetDelaysCs(clip), delayCs);
            while (clip.Count > 0)
            {
                var frame = clip[0];
                clip.RemoveAt(0);
                source.Add(frame);
            }

            foreach (int index in indices)
            {
                var frame = source[index].Clone();
                frame.AnimationDelay = (uint)delayCs;
                frame.AnimationTicksPerSecond = 100;
                clip.Add(frame);
            }
            return indices;
        }

        // A palette taken from the reference clip. With weak weighting the other clips contribute a few
        // samples too, so colours the reference lacks are not lost completely.
        private static MagickImage BuildReferencePalette(List<MagickImageCollection> clips, int referenceIndex, bool strong)
        {
            const int referenceSamples = 8;
            const int otherSamples = 2;

            if (referenceIndex < 0 || referenceIndex >= clips.Count) referenceIndex = 0;

            using var samples = new MagickImageCollection();
            for (int i = 0; i < clips.Count; i++)
            {
                int wanted = i == referenceIndex ? referenceSamples : strong ? 0 : otherSamples;
                int count = Math.Min(wanted, clips[i].Count);
                for (int s = 0; s < count; s++)
                {
                    var sample = clips[i][s * clips[i].Count / count].Clone();
                    sample.ResetPage();
                    samples.Add(sample);
                }
            }

            using var colors = samples.AppendVertically();
            colors.Quantize(CreatePaletteSettings(255));

            // Keep one palette entry for transparency; without it transparent areas would turn opaque.
            using var palette = new MagickImageCollection
            {
                colors.Clone(),
                new MagickImage(MagickColors.Transparent, colors.Width, 1)
            };
            return (MagickImage)palette.AppendVertically();
        }

        // Returns null if the user declines the large-memory warning.
        private static MagickImageCollection JoinClips(GifToolMainForm mainForm, List<MagickImageCollection> clips,
            int[][] sourceFrames, GifConcatenationSettings settings, int delayCs, uint width, uint height)
        {
            // Frames shared by clip i and clip i+1. They are trimmed from both clips and shown once, as the
            // transition, so each overlap shortens the total length.
            int[] overlaps = settings.Transition == TransitionType.None
                ? new int[clips.Count - 1]
                : TransitionGenerator.GetFrameCounts(settings.TransitionDuration, delayCs, clips.Select(c => c.Count).ToArray());
            int Start(int clip) => clip > 0 ? overlaps[clip - 1] : 0;
            int End(int clip) => clips[clip].Count - (clip < overlaps.Length ? overlaps[clip] : 0);
            // Resampling repeats frames; outside the transitions a repeated frame is one longer frame.
            bool IsRepeat(int clip, int frame) =>
                frame > Start(clip) && sourceFrames[clip][frame] == sourceFrames[clip][frame - 1];

            int total = overlaps.Sum() + Enumerable.Range(0, clips.Count)
                .Sum(c => Enumerable.Range(Start(c), Math.Max(0, End(c) - Start(c))).Count(f => !IsRepeat(c, f)));
            if (!ConfirmLargeCanvas(mainForm, total, width, height)) return null;

            var result = new MagickImageCollection();
            try
            {
                SetStatusText(mainForm, Resources.Status_PreparingFrames);
                for (int i = 0; i < clips.Count; i++)
                {
                    for (int f = Start(i); f < End(i); f++)
                    {
                        if (IsRepeat(i, f))
                        {
                            result[^1].AnimationDelay += (uint)delayCs;
                            continue;
                        }
                        result.Add(TransitionGenerator.Normalize(clips[i][f], (int)width, (int)height));
                        UpdateFrameProgress(mainForm, result.Count, total);
                    }

                    if (i < overlaps.Length)
                    {
                        foreach (var frame in TransitionGenerator.RenderTransition(clips[i], clips[i + 1],
                            settings.Transition, overlaps[i], delayCs, (int)width, (int)height))
                        {
                            result.Add(frame);
                            UpdateFrameProgress(mainForm, result.Count, total);
                        }
                    }
                }

                // Optimize rejects frames whose virtual canvases differ.
                foreach (var frame in result) frame.Page = new MagickGeometry(0, 0, width, height);
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }
    }
}
