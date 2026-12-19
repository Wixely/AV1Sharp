# Using AV1Sharp alongside H264Sharp

Reviewed 2026-12-19 against [H264Sharp](https://github.com/Wixely/H264Sharp). Both tools use planar I420 for basic encoding. A single raw input can feed both encoders when its dimensions are multiples of 16 within AV1Sharp's 1920×1080 limit. Supply limited-range BT.709 for the AV1 encoder.

## Shared commands

| Task | H264Sharp | AV1Sharp |
| --- | --- | --- |
| Encode three frames | `h264sharp encode source.yuv out.h264 --size 320x240 --frames 3 --qp 22` | `av1sharp encode source.yuv out.ivf --size 320x240 --frames 3 --qp 60` |
| Inspect a file | `h264sharp --info h264.mp4` | `av1sharp --info av1.mp4` |
| Save the first picture | `h264sharp h264.mp4 a.png` | `av1sharp av1.mp4 b.png` |
| Select by time | `h264sharp h264.mp4 a.png --at 0:05.5` | `av1sharp av1.mp4 b.png --at 0:05.5` |
| Select by fraction | `h264sharp h264.mp4 a.png --at-pct 0.44` | `av1sharp av1.mp4 b.png --at-pct 0.44` |
| Extract a batch | `h264sharp h264.mp4 a --frames 5,10-15,20` | `av1sharp av1.mp4 b --frames 5,10-15,20` |

Both encoders default to one frame. The quantizers in the example are independent choices. H.264 uses 0–51 and AV1Sharp uses 1–255. Compare actual quality and size when choosing settings. CABAC and H.264 partition switches only apply to H264Sharp.

For timed output, AV1Sharp decodes in sequence and selects by presentation time relative to the first picture. Batch extraction writes each selected index once, including pictures displayed from stored references. The example creates `frame_00005.png`, six files for 10 through 15, and `frame_00020.png`. Use a fresh directory. Completed files remain if a later frame fails.

## Exchanging data

- Use `av1sharp decode clip.ivf frames.yuv` for the whole clip. The two-path form writes one picture. Check bit depth, subsampling and dimensions before passing raw planes to H264Sharp. Only 8-bit 4:2:0 matches its I420 encoder. Raw files carry no timing or colour metadata.
- MP4 identifies the container. Choose the executable according to the video codec inside. AV1Sharp reads a limited subset of non-fragmented MP4 and WebM and writes IVF. It does not transcode audio. See the [limits](../README.md#cli-usage).
- `AV1Sharp.Checks` retains its existing interface, including full-input encoding and the two-argument fixture runner. Use `av1sharp` for the commands above. Set `AV1_VERBOSE=1` for stack traces. The CLI returns 0 for success, 1 for usage, 2 for missing paths, 3 for media or I/O errors and 4 for invalid option values.

## C# equivalents

| H264Sharp | AV1Sharp |
| --- | --- |
| [H264FrameDecoder.DecodeFirstIFrame](https://github.com/Wixely/H264Sharp/blob/main/src/H264Sharp.Decoder/H264FrameDecoder.cs) | Open a path or byte buffer with `Av1Media.Open` and call `DecodeFirstFrame()` for the first displayed picture. |
| H264FrameDecoder.DecodeAllFrames | Iterate `media.DecodeFrames()` for display order. Each frame has `TimeSeconds`, `Image`, `ToRgba()` and `WritePng(stream)`. |
| [H264FrameEncoder.EncodeAnnexB](https://github.com/Wixely/H264Sharp/blob/main/src/H264Sharp.Encoder/H264FrameEncoder.cs) | `Av1Ivf.Encode(raw, new Av1VideoInfo(width, height, fps, count))` returns an IVF byte array. Supply exactly the declared number of frames. |
| Elementary streams | Choose low-overhead or AV1 Annex B framing explicitly with `Av1Elementary.DecodePictures`. H.264 Annex B has different framing. |

## Checks and releases

Run these commands from the repository root on Windows. The second command exercises the CLI without external codecs. Append `ffmpeg` to include MP4 and WebM remuxing and independent PNG decoding. On Linux omit the executable's `.exe` extension.

```powershell
dotnet build AV1Sharp.slnx -c Release
dotnet tests/AV1Sharp.Checks/bin/Release/net10.0/AV1Sharp.Checks.dll --cli-checks src/AV1Sharp.Cli/bin/Release/net10.0/AV1Sharp.Cli.exe
```

To test both codecs together, run `powershell -File scripts/test-h264sharp-interop.ps1 -H264SharpPath path\to\h264sharp.exe` after building AV1Sharp. This requires FFmpeg. The script exchanges raw pictures in both directions and remuxes each stream into MP4 for batch and midpoint selection. H264Sharp requires MP4 for those operations.

The [GitHub workflow](../.github/workflows/cli.yml) checks managed and NativeAOT commands on Windows and Linux. Both jobs download the SDK in `global.json` into a temporary directory. When updating the SDK, refresh the SHA-512 digests in `scripts/ci-sdk.ps1` and `scripts/ci-sdk.sh` from the [.NET release metadata](https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json) and regenerate the NuGet lock files with that SDK.

Publishing a GitHub Release with a tag such as `v0.1.0` triggers attachment of the tested binaries and a versioned NuGet package. The workflow does not create releases or push packages to registries.
