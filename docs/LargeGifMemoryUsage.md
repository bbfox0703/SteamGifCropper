# Large GIF Memory Usage

How the app keeps very large GIF files from exhausting memory.

## FFmpeg streaming

GIF reversal streams the file through FFmpeg with pipes, and MP4 conversion and resizing
let FFmpeg read and write the files itself, so the app never holds the whole animation.
(FFmpeg's `reverse` filter still buffers the decoded frames in its own process.)

```csharp
await FFMpegArguments
    .FromPipeInput(new StreamPipeSource(inputStream))
    .OutputToPipe(new StreamPipeSink(outputStream), options => options
        .ForceFormat("gif")
        // additional options
    )
    .ProcessAsynchronously();
```

## Magick.NET resource limits

Magick.NET respects configured `ResourceLimits`. The test
`LargeGif_RespectsResourceLimits` creates a large GIF while limiting memory to
8 MB, demonstrating that processing falls back to temporary disk storage.

Run the test (after building the test project) with:

```powershell
& .\SteamGifCropper.Tests\bin\Debug\net10.0-windows10.0.17763.0\SteamGifCropper.Tests.exe -class SteamGifCropper.Tests.LargeGifMemoryTests
```

## Warning before large jobs

Operations that must hold every frame (effects, merge, concatenate, scroll) estimate their peak
memory first. Above about 60% of `ResourceLimits.MemoryMB` (at least 512 MB) the app asks before
it starts; declining writes nothing.
