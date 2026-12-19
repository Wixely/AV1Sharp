# AV1Sharp

AV1Sharp is an experimental .NET 10 library for AV1 video and still or animated AVIF. The [MIT-licensed](LICENSE) C# implementation runs without native codecs. The [interoperability inventory](docs/interoperability.md) lists the stills and video streams tested against independent codecs.

AV1Sharp is a sister project to [H264Sharp](https://github.com/Wixely/H264Sharp). Both accept raw I420 input and use the same commands for posters, timed thumbnails and batch extraction. The [compatibility guide](docs/h264sharp-comparison.md) covers differences in timing, formats and encoding options.

## Performance

These tests ran on Windows x64 with a Ryzen Threadripper 9960X and .NET 10 NativeAOT. Timings include process startup and file I/O. The small inputs suit thumbnail and preview workloads. They don’t predict HD or 4K performance.

### AVIF images

On five 400×246 thumbnails, AV1Sharp Fast produced files within **0.5% of libaom’s total size**. libaom encoded faster and scored slightly higher on both quality metrics.

| Encoder | Images/s | Total bytes | RGB PSNR (dB) | Luma SSIM |
| --- | ---: | ---: | ---: | ---: |
| AV1Sharp Fast Q60 | 5.21 | 158,934 | 37.15 | 0.98940 |
| libaom CPU 6, CRF 14 | 6.42 | 158,243 | 37.53 | 0.99007 |

The [photo benchmarks](docs/avif-comparison.md) also cover texture detail and an earlier comparison with Magick.NET.

### AV1 video

AV1Sharp encoded four 416×256 clips at **56.9 fps**. At matched YUV PSNR, it used an estimated **68% more bytes than libaom** and **50% more than SVT-AV1**.

The speed and PSNR columns show measured runs at the listed settings. The last column estimates how much space each encoder needed to match AV1Sharp’s PSNR on each clip. H264Sharp didn’t reach a reliable match.

| Encoder | Timed setting | Frames/s | YUV PSNR (dB) | Total MB at matched PSNR |
| --- | --- | ---: | ---: | ---: |
| AV1Sharp | Q70 | 56.9 | 39.76 | 4.73 |
| libaom | CPU 8, CRF 32 | 43.1 | 38.27 | 2.82 |
| SVT-AV1 | preset 8, CRF 34 | 187.9 | 38.00 | 3.15 |
| rav1e | speed 8, QP 80 | 19.6 | 37.27 | 3.48 |
| x264 | medium, CRF 23 | 260.2 | 37.07 | 3.59 |
| x265 | medium, CRF 25 | 136.5 | 36.61 | 3.60 |
| H264Sharp | CAVLC, QP 24 | 8.4 | 36.39 | — |

**AV1Sharp decoded at 346.9 fps**, compared with 495.0 fps for libaom and 811.3 fps for dav1d. All three produced identical pixels for the same 480 AV1 frames.

See the [benchmark methods, per-clip results and raw data](docs/codec-benchmarks.md) to reproduce the tests.

## Build and run

Build with `dotnet build AV1Sharp.slnx -c Release`. Run `dotnet run --project src/AV1Sharp.Cli -c Release -- --help` or publish a standalone Windows executable with the .NET 10 SDK and Visual Studio C++ build tools.

```powershell
$env:Path = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$env:Path"
dotnet publish src/AV1Sharp.Cli -c Release -r win-x64 -p:PublishAot=true -p:NuGetLockFilePath=obj/native.lock.json -o artifacts/cli
./artifacts/cli/av1sharp.exe --help
```

For Linux x64, publish on Linux with `-r linux-x64`. The [checks project](tests/AV1Sharp.Checks) retains the experimental encoder options and fixture commands. Only the interoperability checks need FFmpeg.

## CLI usage

With the published binary on your PATH, try these commands. Choose new output paths. The CLI preserves existing files.

```sh
av1sharp encode input.yuv clip.ivf --size 320x240 --frames all --fps 30 --qp 60
av1sharp --info clip.ivf
av1sharp clip.ivf poster.png
av1sharp clip.ivf first.yuv
av1sharp decode clip.ivf complete.yuv
av1sharp clip.mp4 thumb.png --at 1:23.5
av1sharp clip.webm middle.png --at-pct 0.5
av1sharp clip.ivf frames --frames 5,10-15,20
av1sharp animation.avif images --frames all
```

Encoding defaults to one frame. Use `--frames N` to encode the first N pictures or `--frames all` for the whole file. Extraction uses zero-based display indices and inclusive ranges. Index 5 becomes `frame_00005.png`. A timestamp selects the picture on screen, with times past the end selecting the last picture. Percentages run from 0 to 1.

| Input | CLI and Av1Media support |
| --- | --- |
| AV1 IVF | Streaming decode, rational timestamps and unknown packet counts. The last interval estimates the final picture duration. |
| AV1 MP4 | Non-fragmented files with an `av01` video track, up to 512 samples and simple full-duration edits. |
| AV1 WebM | Known-size elements, unlaced AV1 blocks in display order, up to 100,000 blocks. |
| AVIF | Still images and one cycle of an animated sequence. PNG preserves alpha and applies display transforms. |

MP4, WebM and AVIF readers buffer up to 64 MiB. Still AVIF uses the tighter limits below. Video defaults to 1920×1080 and one displayed picture per packet. PNG converts SDR to eight-bit RGBA and assumes BT.709 for an unspecified matrix. PQ and HLG previews require tone mapping and are rejected. Raw output preserves coded planes, sampling and bit depth without alpha. Only eight-bit 4:2:0 output can feed the basic I420 encoder directly.

## Library usage

Reference [AV1Sharp.csproj](src/AV1Sharp/AV1Sharp.csproj) or create a local NuGet package with `dotnet pack src/AV1Sharp -c Release -o artifacts/packages`. The same assembly handles encoding, decoding and PNG output.

```csharp
using AV1Sharp;

byte[] raw = File.ReadAllBytes("three-frames.yuv");
byte[] ivf = Av1Ivf.Encode(raw, new Av1VideoInfo(320, 240, 30, 3));
using var media = Av1Media.Open(ivf); // Also accepts a file path.
using var poster = File.Open("poster.png", FileMode.CreateNew);
media.DecodeFirstFrame().WritePng(poster);
foreach (var frame in media.DecodeFrames())
    Console.WriteLine($"{frame.TimeSeconds} s, {frame.Image.Width}x{frame.Image.Height}");
```

Keep the reader open during enumeration. Each enumeration starts at the beginning. Finish one before starting another. Use the stream APIs below for large raw inputs.

The [improvement plan](docs/improvement-plan.md) prioritises smaller video files at matched quality, followed by support for AV1 and AVIF files from other encoders. It tracks decoding and encoding coverage separately.

## AV1 video

The low-delay video encoder accepts planar eight-bit YUV 4:2:0 (I420) in display order. Each frame contains a full Y plane followed by U and V planes at half width and half height, without row padding. Supply limited-range BT.709 samples. Width and height must be multiples of eight, up to 1920 by 1080. The fixed-rate IVF API accepts integer frame rates from 1 to 60 and requires a known positive frame count.

```csharp
using AV1Sharp;

var info = new Av1VideoInfo(320, 240, 30, 90);
using var video = new MemoryStream();
Av1Ivf.Encode(rawInput, video, info, quantizer: 60, keyFrameInterval: 30);
video.Position = 0;
foreach (Av1Picture frame in Av1Ivf.DecodeFrames(video))
    rawOutput.Write(frame.Pixels);
```

`rawInput` and `rawOutput` are caller-owned streams. `DecodeFrames` reads the header and yields one picture at a time. Each picture owns its pixels and exposes `Y`, `U`, `V`, `Index` and `IsKeyFrame`. From the beginning of an IVF stream, use `Av1Ivf.ReadHeader` to inspect its declared format, `DecodeFirstKeyFrame` to extract a poster frame or `Decode` to write the complete YUV stream. Rewind or reopen the stream between operations.

For packet transport, keep one encoder and one decoder per sequence. Each packet is an AV1 low-overhead temporal unit with one displayed frame. Buffered packets can also contain a hidden reference. The first frame and periodic keyframes include a sequence header. Keep packet boundaries and pass packets in order. Set `forceKeyFrame: true` to restart prediction in the packet encoder.

```csharp
var encoder = new Av1Encoder(320, 240);
var decoder = new Av1Decoder();
byte[] packet = encoder.EncodeFrame(yuv420);
byte[] reconstructed = decoder.DecodeFrame(packet);
```

The quantizer ranges from 1 to 255. Lower values retain more detail. A keyframe interval of 1 disables temporal prediction. The encoder uses DC intra prediction and DCT residuals. Each inter block selects one of seven shared translations using luma and chroma error. The encoder searches one-pixel offsets and even offsets up to eight pixels on either axis. For frames with widespread motion it also considers quarter-pixel steps within half a pixel of zero, using bilinear interpolation. A poor prediction splits a 16 by 16 block into four 8 by 8 blocks. When the prediction error falls within the quantizer's budget, the encoder skips the residual.

Keyframes use 8 by 8 blocks. Predicted blocks can use an identity transform for sparse changes. Motion scoring uses SSE2 when available and has a scalar fallback. The [video benchmark](docs/video-comparison.md) covers generated clips and public-domain camera footage. The current decoder reads earlier streams. Older AV1Sharp decoders may reject newer block layouts, skip flags or transforms. Upgrade the reader first.

The decoder reads tested multi-GOP streams from libaom, SVT-AV1 and rav1e, including hidden references, stored-picture display headers and tiled predicted pictures. `DecodeFrame` accepts a low-overhead temporal unit with one displayed picture. `DecodeAnnexBTemporalUnit` accepts the same supported syntax with Annex B length framing. `Av1Ivf.DecodeTimedFrames` returns the input timestamps and rational time base. Use trusted test data while malformed-stream testing continues.

`DecodeTemporalUnit` and `DecodeAnnexBPictures` return available pictures from a temporal unit at a fixed operating point. Each picture includes its temporal and spatial IDs, decoded and render dimensions, and `ColorInfo` with CICP and chroma sample position. `Av1Ivf.DecodeScalableTimedFrames` supplies IVF timing. The operating-point tests cover published L1T2, L2T1 and L2T2 streams. Use `new Av1Decoder(preserveNativePrecision: true, applyFilmGrain: false)` or the matching `DecodeNativeTimedFrames` option to inspect reconstruction before film grain. [Interoperability evidence](docs/interoperability.md#evidence)

Use `Av1Elementary.DecodePictures(source, Av1ElementaryFormat.LowOverhead)` for a stream of low-overhead temporal units, or pass `Av1ElementaryFormat.AnnexB` for Annex B framing. The reader yields native pictures, accepts a fixed operating point and decoded-picture limits, and leaves the source open.

`Av1Ivf.EncodeLossless` writes a keyframe for every picture from packed native planes. It accepts dimensions up to 1920 by 1080, a rational frame interval in `Av1IvfInfo`, 8-, 10- or 12-bit samples, and monochrome, 4:2:0, 4:2:2 or 4:4:4 layouts. Pack 10- and 12-bit samples as little-endian 16-bit integers. Round up the chroma width or height on an odd subsampled axis. Specify `maximumPacketBytes` to let the writer select an operating point from a packet budget. It rejects pictures that exceed that budget. `Av1Ivf.DecodeNativeTimedFrames` preserves the input sample depth and sampling layout. Use `new Av1Decoder(preserveNativePrecision: true)` for the packet equivalent.

`Av1Ivf.EncodeNativeIntra` encodes those layouts with a fixed quantizer in the range 1–255. `Av1Ivf.EncodeNativeInter` predicts from the previous reconstructed picture with a shared integer translation and accepts a keyframe interval in pictures. Both APIs support uniform or explicit tile spacing and preserve the rational IVF time base.

`Av1Ivf.TryEncodeToTargetBytes` searches for a constant quantizer that fits a whole IVF file within a byte budget. It rereads a seekable 8-bit 4:2:0 source and reports the quantizer used. If the search finds no fitting output, it returns `false` and restores the source position.

The native timed, scalable timed and packet readers accept explicit `Av1VideoDecodeLimits`. For UHD, pass `new Av1VideoDecodeLimits(3840, 2160)` to `DecodeNativeTimedFrames`. The default dimensions are 1920×1080. The explicit dimensions can reach 16,384×8,704, with an opt-in `MaximumDecodedPixels` of up to 35,651,584 per picture. A tested High 10 level 6.0 stream reached a 2.77 GB working set in Windows NativeAOT. [Video interoperability](docs/interoperability.md#evidence)

Pass `new Av1LosslessTileLayout(ColumnLog2: 1, RowLog2: 1)` to the tiled overload to request up to two uniform columns and rows. Tile boundaries align to 64-pixel superblocks. The layout accepts up to four tiles per axis, subject to the picture's dimensions.

### Buffered encoding

`Av1Ivf.EncodeBuffered(rawInput, video, info, quantizer: 60, keyFrameInterval: 30, groupSize: 2)` is an experimental stream-writing API. The group size ranges from 2 to 16. The encoder sends a future reference before the group's first displayed picture and later displays the stored reference. A run of identical input pictures can reuse the same encoded picture. For the CLI, add `--buffered-group 2` to `encode`.

A two-picture group can add one frame of input buffering, or 33 ms at 30 fps. The encoder reads the initial keyframe immediately. Use a decoder that supports buffered packets. The existing `Encode` and `EncodeFrame` methods retain the low-delay format. The measured size benefit was limited to repeated frames, so choose the buffered API explicitly. [Buffered benchmark](docs/video-comparison.md#buffered-forward-reference-experiment)

The checks CLI can combine buffering with `--single-local 3 --regular-filter 3 --optimize-inter 1 --deblock -1 --cdef -1`. Each block can use an earlier picture or the hidden future reference. This combination used more bytes than the low-delay encoder on the measured camera clips. [Buffered local-motion benchmark](docs/video-comparison.md#buffered-local-motion-with-current-coding-tools)

With `--texture-lookahead 1`, `--compare-lookahead 1` tries an alternate prediction structure per GOP. It keeps the smaller stream when the alternate loses at most 0.1 dB YUV PSNR or improves it. Use `--compare-lookahead 2` to also adjust the alternate quantizer using decoded quality measurements. The comparison needs extra encodes per tested GOP. [GOP comparison](docs/video-comparison.md#comparing-prediction-structures-per-gop)

Use `--buffered-group 2 --retain-anchors 1 --anchor-quantizer-delta -8` to keep both references across each two-picture group and code the future anchor at a finer quantizer. The experimental `--hierarchical-anchors 1` mode also holds midpoint pictures in longer groups. These streams require the current AV1Sharp decoder or an independent AV1 decoder. [Reference-anchor benchmark](docs/video-comparison.md#retained-and-recursive-reference-anchors)

Use `--rolling-leaf-references 1` with `--buffered-group 4 --retain-anchors 1 --compound-residual 6 --single-local 4 --regular-filter 4` to let a displayed picture use the previous displayed picture as well as the retained anchors. The encoder chooses the rolling reference when it reduces bytes without increasing that picture's squared error.

Add `--anchor-adaptive-quantization 12` to vary quantization across the hidden reference pictures according to estimated reuse. With `--compound-residual 6`, this works with rolling leaf references or hierarchical anchors. Displayed compound blocks continue to use their picture quantizer. The benchmark script exposes the same option through `-AnchorAdaptiveQuantization 12`.

Add `--anchor-reuse-lookahead 1` or `-AnchorReuseLookahead` in the benchmark script to include up to three pictures after the hidden reference in that estimate. The lookahead stays within the current GOP.

Add `--buffered-reference-qp 84 --references 2` to compare each GOP with a two-reference low-delay encode at Q84. The buffered trial uses the quantizer from `--qp` and both trials share the same keyframe quantizer. The encoder chooses buffered output when it decodes successfully, reduces bytes, keeps total squared error at or below the low-delay result and keeps every picture within 0.5 dB. It writes the low-delay GOP otherwise. Global warp, repeat reuse, similar-picture reuse, chroma coefficient optimization and CDF reuse apply to the low-delay encode. This option takes extra encoding and decoding work. Add `--parallel-gops 2` to process two GOPs at a time.

Add `--refine-hidden-anchors 1` or `-RefineHiddenAnchors` in the benchmark script to try finer quantization when a hidden reference would miss the picture quality limit at display.

Add `--reuse-buffered-pictures 1` or `-ReuseBufferedPictures` in the benchmark script to try displaying an existing reference when it meets the low-delay picture's error budget. A run of reusable pictures at the start of a group can be displayed before encoding the next hidden reference. The guarded trial can also use `--buffered-group 2` to place hidden references more frequently.

Add `--align-buffered-groups 1` or `-AlignBufferedGroups` in the benchmark script to end a rolling group when a sharp increase in luma change follows a quiet transition.

Use `--guard-report report.csv` to write the measured picture errors, GOP sizes and selection decision. Use `--buffered-picture-loss 35` or benchmark option `-BufferedPictureLoss 35` to give the buffered trial a 0.35 dB picture target and up to five quantizer refinements. The final GOP selection still checks the decoded output against the 0.5 dB limit.

Add `--alternate-anchor-delta -40` or `-AlternateAnchorDelta -40` in the benchmark script to try a second hidden-reference quantizer offset. The alternate must pass the low-delay quality checks. When the primary buffered encode also passes, the alternate must reduce bytes without increasing its total squared error. This adds an encode trial per tested GOP.

The checks CLI also has experimental compound prediction options for buffered encoding. `--compound-skip 1` permits skip with a two-reference average. `--compound-residual 1` permits coded residuals, `2` scores the rate and distortion of the candidates, `3` also tests shared fractional translations, and `4` searches for per-block vectors. Mode `5` also tries distance weighting. Mode `6` with `--regular-filter` tries both polarities of the AV1 difference-weighted mask. [Video comparison](docs/video-comparison.md)

Combine mode `6` with `--single-local 3` to let a buffered picture select single-reference or compound local motion per block. The benchmark script exposes the same choice through `-CompoundResidual 6 -RegularFilter -LargeLocalPartitions`. [Video comparison](docs/video-comparison.md#mixed-local-and-compound-motion)

For low-delay encoding with one reference, the checks CLI accepts `--single-local 1` to search per-block quarter-pixel vectors. Use the current decoder or an independent AV1 decoder for these streams. The public low-delay encoding methods use the established preset. [Single-reference benchmark](docs/video-comparison.md#single-reference-local-motion)

Use `--single-local 2` to also compare the estimated cost of a 16×16 block with four 8×8 blocks after local motion search. Both options use the same bitstream syntax. [Partition benchmark](docs/video-comparison.md#partition-decisions-after-local-motion)

Use `--single-local 3` to also try coded 32×32 inter blocks. This mode uses a 32×32 luma DCT and 16×16 chroma DCTs. Update the AV1Sharp decoder before using this setting. [32×32 benchmark](docs/video-comparison.md#coded-32-pixel-inter-blocks)

Use `--wide-local-motion 1` to search up to 32 pixels on 8×8 and 16×16 blocks with higher prediction error. This option enables local motion and requires the current decoder when the stream uses vectors beyond the earlier 16-pixel limit. [Wider-search benchmark](docs/video-comparison.md#wider-local-motion-search)

Use `--wide-local-motion 2` to extend the search to 64 pixels on those blocks. AV1Sharp versions that cap local vectors at 32 pixels may reject these files. The benchmark script exposes the mode as `-ExtendedLocalMotion`. [Wider-search benchmark](docs/video-comparison.md#64-pixel-motion-search)

Use `--wide-local-motion 3` for the experimental 128-pixel search in low-delay video. Add `--eighth-pel 2` to include 32×32 partitions, or use `-FarLocalMotion -RefineLargeMotion` in the benchmark script. Older AV1Sharp decoders may reject streams that use vectors beyond 64 pixels. [Lakebed benchmark](docs/video-comparison.md#eleventh-reserved-camera-set)

Use `--rate-distortion-skip 1` or `-RateDistortionSkip` to compare leaving out the residual with coding it. The option works with fractional local motion and uses the existing AV1 skip syntax. In guarded buffered mode it applies to displayed pictures in the buffered candidate. [Madeira and Hermann benchmarks](docs/video-comparison.md#eleventh-reserved-camera-set)

Use `--intra-block-refresh 1` or `-IntraBlockRefresh` to let the low-delay encoder compare intra prediction with motion compensation on individual blocks. The encoder tries intra prediction where sampled motion prediction error reaches four sample levels RMS. [Intra refresh measurements](docs/video-comparison.md#eleventh-reserved-camera-set)

The checks CLI can encode an experimental signalled super-resolution stream with `--encode-superres coded.yuv output.ivf 1280x720 10 72 63 30 2 --cdef`. This example takes 1024×720 I420 at 30 fps and writes 1280×720 IVF with inter Q72, key Q63, a 30-picture keyframe interval and two past references. The fixed coded width must be a multiple of eight. The optional reference count defaults to one. Add `--cdef` for directional filtering, `--intra-block-refresh` for selective intra prediction and `--reuse-video-cdfs` to carry entropy contexts between coded inter pictures. [Super-resolution measurements](docs/video-comparison.md#eleventh-reserved-camera-set)

Use `--chroma-deblock 12` to filter chroma block edges in predicted pictures. Strengths range from 0 to 63 and default to 0. If the selected luma level is zero, the encoder uses level 1 so the AV1 frame header can carry the chroma levels. [Chroma deblocking comparison](docs/video-comparison.md#chroma-deblocking)

Use `--local-warp 1` to try an affine prediction on low-delay local-motion blocks. It saved 5.25% at matched PSNR on the Moab survey and increased bytes on two other measured clips. Use the current AV1Sharp decoder, dav1d or libaom for these streams. [Warped-motion benchmark](docs/video-comparison.md#local-warped-prediction)

Use `--directional-key 1` to try the still-image intra predictor and larger partitions on low-delay video keyframes. This experimental mode requires the current AV1Sharp decoder or an independent AV1 decoder. [Directional keyframe benchmark](docs/video-comparison.md#directional-video-keyframes)

Add `--regular-filter 1` to use AV1's regular interpolation filter. Use `--regular-filter 2` to encode both filter candidates per inter frame or `--regular-filter 3` to choose from sampled motion blocks before encoding. These settings enable single-reference local motion if the command has no `--single-local` option. Use the current AV1Sharp decoder or an independent AV1 decoder. [Interpolation benchmark](docs/video-comparison.md#choosing-interpolation-from-sampled-blocks)

Use `--regular-filter 4` to compare regular, smooth and sharp interpolation on fractional local-motion blocks. Mode `5` uses that comparison on frames where the sampled test favours regular interpolation and uses bilinear for other frames. Use the current AV1Sharp decoder or an independent AV1 decoder. [Switchable interpolation benchmark](docs/video-comparison.md#switchable-local-interpolation)

Use `--video-chroma-delta N` to adjust the chroma quantizer relative to luma. Values range from −63 to 63. Keep zero when benchmarking the established settings.

Use `--reuse-repeats 1` to reuse a displayed inter picture when the next raw frame is byte-identical. Both low-delay reference layouts support reuse. The display frame count, timestamps and scheduled keyframes are preserved. [Repeated-frame benchmark](docs/video-comparison.md#exact-repeats-in-low-delay-video)

Set `Av1Encoder.EnableSimilarPictureReuse` to let the low-delay encoder reuse a stored picture when its reconstruction stays close to the newly coded candidate. The checks CLI exposes the option as `--reuse-similar-pictures 1`. Reuse preserves timestamps and keyframe placement. [Picture-reuse measurements](docs/video-comparison.md#clackamas-frame-structure)

Use `--optimize-inter 1` to estimate the bitrate cost of alternate luma DCT coefficient levels. It covers 8×8, 16×16 and 32×32 blocks and uses the established bitstream syntax. [Coefficient benchmark](docs/video-comparison.md#rate-based-inter-coefficients)

Use `--directional-inter 1` to compare asymmetric sine transforms with DCT and identity on 8×8 and 16×16 inter blocks. This option uses AV1's expanded transform alphabet and requires an updated AV1Sharp decoder. [Directional-transform benchmark](docs/video-comparison.md#directional-inter-transforms)

Use `--deblock -1` to select luma deblocking strength per picture, or pass a strength from 0 to 63. The encoder filters each reconstructed picture before using it as a reference. Enable this option only with a decoder that supports the new frame settings, such as the current AV1Sharp, dav1d or libaom.

Use `--cdef -1` to select a luma CDEF strength per picture, or pass a fixed strength from 1 to 15. Use 0 to disable the filter. The CDEF stream requires an updated AV1Sharp decoder. [CDEF benchmark](docs/video-comparison.md#adaptive-constrained-directional-enhancement)

Use `--chroma-cdef` with a value from 1 to 15 to filter chroma on predicted pictures. It defaults to 0 and works independently of the luma setting. Chroma CDEF streams require the updated decoder.

Use `--split-transforms 1` with `--single-local 3` to test four 16×16 luma transforms inside a single 32×32 inter block. The test stream requires an updated AV1Sharp decoder. [Transform-split benchmark](docs/video-comparison.md#separate-luma-transforms-inside-32-pixel-inter-blocks)

Both `--split-transforms` and `--directional-inter 1` work with buffered single-reference prediction. Use `--split-transforms 2` to test 16×16 splits as well.

Use `--both-partition-references 1` with `--buffered-group` or `--references 2` to compare both references and choose one for each 16×16 or 32×32 partition.

Use `--full-resolution-motion-cost 1` to score every luma sample during eighth-pixel motion refinement. It also enables eighth-pixel refinement.

Use `--full-resolution-motion-cost 2` to search up to two eighth-pixel steps in each direction during that refinement. Use `--optimize-inter 3` to account for how the luma coefficient probabilities adapt within each block. Use `--optimize-inter 5` to include chroma in the same trial, or combine `-AdaptInterCoefficientRates` and `-OptimizeInterChroma` in the benchmark script.

Use `--inter-deadzone 80` to test a wider dead zone for inter DCT coefficients. Strengths range from 50 to 100 and default to 70. Larger values initially round more weak coefficients to zero.

Use `--eighth-pel 1` to refine local vectors to eighth-pixel precision, `--overlap-motion 1` to test prediction blending across block edges, and `--global-warp 1` to test a frame-level affine model. Update AV1Sharp decoders before using these streams. The generated fixtures are also checked with dav1d and libaom. [Motion benchmarks](docs/video-comparison.md#eighth-pixel-search-and-overlapped-motion)

Use `--intra-only-refresh 1` to try an independently predicted picture at a scene change. In buffered encodes with single-reference blocks, it also ends the reference group before the cut. In low-delay local-warp encodes it can be combined with `--reuse-video-cdfs 1`. The encoder restarts the CDF context after each selected intra-only picture. The interval still determines the keyframe positions. Use `--key-quantizer-delta -24` to try finer quantization on the scheduled keyframes. [Refresh and keyframe benchmarks](docs/video-comparison.md#intra-only-refresh-and-keyframe-quantization)

Use `--intra-only-refresh 2` for a shorter mode search on intra-only pictures. Scheduled keyframes use the existing search setting. The benchmark script exposes this mode as `-FastIntraRefresh`. [Full-clip refresh results](docs/video-comparison.md#ninth-reserved-camera-set)

Use `Av1Ivf.EncodeWithCadenceQuantization` or `--cadence-quantization 1` to try redistributing bits when motion repeats every four pictures. This mode uses seekable raw input and keyframe intervals from 2 to 120. It keeps a trial only when it uses fewer bytes, preserves GOP PSNR and limits each picture's PSNR loss to 0.5 dB. It can encode a selected GOP up to three times. The benchmark script exposes it as `-CadenceQuantization`. [Cadence measurements](docs/video-comparison.md#biocrust-lookahead-and-reference-choices)

Use `--anchor-adaptive-quantization 16` with `--buffered-group` to give more precision to hidden reference regions that nearby pictures are likely to reuse. The setting accepts strengths from 0 to 32 and works with single-reference encoding, rolling leaf references and hierarchical difference-weighted prediction. The benchmark script exposes it as `-AnchorAdaptiveQuantization`. [Hidden-reference benchmark](docs/video-comparison.md#quantization-of-hidden-references)

Use `--motion-anchor-filter 2` to filter hidden references with motion-compensated neighbouring pictures. The setting accepts 0 to 8. Positive values select this filter when both anchor filter settings are present. The benchmark script exposes it as `-MotionAnchorFilter`.

### Optional second reference

By default, inter frames use only the last reconstructed picture. Pass `referenceFrames: 2` after the quantizer and keyframe interval in `Av1Ivf.Encode` or the `Av1Encoder` constructor, or add `--references 2` to the encode command. Upgrade older AV1Sharp readers before enabling this option.

Set `Av1Encoder.EnableWienerRestoration` when constructing the encoder to let predicted 8-bit 4:2:0 pictures use AV1 Wiener restoration. The checks CLI exposes the setting as `--wiener-restoration 1`. [Video size and quality measurements](docs/video-comparison.md#clackamas-frame-structure)

The encoder keeps one extra I420 picture and can use it for some of the seven translations. It skips the extra search on mostly stationary frames and clean pans. This helps when pictures alternate. On four [camera clips](docs/video-comparison.md) the combined saving was 0.36%, and two files grew slightly.

Combine `--references 2` with `--single-local 1` to test local motion against either reconstructed picture. The larger partition modes also test both pictures on eligible leaf blocks. Local blocks that use the older picture require a decoder that accepts this syntax, including the current AV1Sharp decoder, dav1d and libaom.

### Video commands

Run these commands from the repository root with a complete raw clip in the indicated directory. Each output path must be new. The CLI uses the same managed library and needs no external codec for these commands.

```powershell
$project = 'tests/AV1Sharp.Checks'
$dir = 'artifacts/video'
dotnet run --project $project -c Release -- encode "$dir/input.yuv" "$dir/output.ivf" --size 320x240 --fps 30 --qp 60 --keyint 30
dotnet run --project $project -c Release -- --info "$dir/output.ivf"
dotnet run --project $project -c Release -- decode "$dir/output.ivf" "$dir/reconstructed.yuv"
dotnet run --project $project -c Release -- --benchmark-decode "$dir/output.ivf"
```

The decode benchmark accepts one or more IVF paths. It loads each file into memory, warms up once and reports median frames per second and managed bytes allocated per frame over five runs. It measures `Av1Ivf.Decode` writing to `Stream.Null`. This streaming path reuses its output buffer. `DecodeFrame` and `DecodeFrames` still return independently owned pictures.

Run the video checks alone with `dotnet run --project tests/AV1Sharp.Checks -c Release -- --video-checks artifacts/video-checks ffmpeg`. The checks use FFmpeg's dav1d and libaom decoders to verify every output plane independently.

## AVIF images

Reference `src/AV1Sharp/AV1Sharp.csproj` and pass an opaque, eight-bit sRGB image.

```csharp
using AV1Sharp;

byte[] avif = AvifEncoder.EncodeRgb(rgb24, width, height);
byte[] preview = AvifEncoder.EncodeRgb(rgb24, width, height, AvifEncoderOptions.Fast);
DecodedImage decoded = AvifDecoder.DecodeRgb(avif);
byte[] packedRgb24 = decoded.Pixels;

byte[] tuned = AvifEncoder.EncodeRgb(rgb24, width, height, new AvifEncoderOptions
{
    Quantizer = 60,
    ChromaSubsampling = true,
    EnableFilters = true
});
```

Both dimensions must be between 1 and 512 inclusive. The input must contain exactly `width * height * 3` bytes, in RGB order. The encoder performs no file access, input decoding, resizing or orientation correction. Lower quantizers preserve more detail; valid values are 1 through 255. Chroma quantizer deltas range from -63 through 63. These controls are not interchangeable with another encoder's quality numbers.

Transform coding uses BT.601 colour components and declares the input's sRGB primaries/transfer. It supports 4:2:0 and 4:4:4 sampling, adaptive probabilities, 8/16/32-pixel blocks, directional/smooth/Paeth prediction, chroma-from-luma prediction and optional deblocking/CDEF. The options API searches DCT, asymmetric and identity transforms and refines directional angles by default. It refines quantized coefficients using estimated bit costs.

`EncodeRgba` accepts packed RGBA8 and codes the alpha plane losslessly. `DecodeRgba` returns straight alpha and applies supported crop, rotation and mirror properties to colour and alpha together. `AvifEncoderOptions.Metadata` accepts EXIF TIFF bytes, XMP, ICC and supported orientation properties. `DecodeRgb` and `DecodeRgba` use the signalled CICP matrix. `DecodeIccXyz` returns media-relative D50 XYZ triplets and optional straight alpha. It supports RGB matrix and tone curves and ICC A-to-B lookup tables with XYZ or Lab connection space. Applications can use the preserved ICC bytes for other profile types and rendering intents. `EncodeRgbGrid` stores a laid-out still image in multiple AV1 items within the same 512-pixel output limit.

`EncodeLosslessStereoPair` stores left and right views losslessly as two AVIF items. Either view can be the primary image for ordinary display. `ReadItemDirectory` exposes the ordered stereo and alternate item groups, and `DecodeNativeItem` decodes either view by ID.

`EncodeLosslessOverlay` stores up to eight native AVIF layers with signed offsets and a 16-bit RGBA canvas fill. The decoder composites them in order using linear colour and returns RGB, RGBA or native GBR planes. `AvifImageMetadata.PixelAspectRatio` records sample spacing for still images and sequences. Pixel dimensions and pixel aspect ratio are available separately.

`AvifEncoder.EncodeLossless` accepts native 8-, 10- and 12-bit planes and optional alpha. It also writes full-range 16-bit colour and alpha using an AVIF 1.2 sample transform with an 8-bit fallback. `AvifDecoder.DecodeSequence` reads animated AVIF with frame durations, repetition and synchronised alpha tracks. `DecodeSequenceFrame` seeks from the closest preceding sync sample. Both decoder methods default to 512 pixels per dimension and accept explicit `Av1VideoDecodeLimits` for larger animations. The decoder limits full-sequence buffers to 512 frames and 128 MiB of native samples. `EncodeLosslessSequence` writes all-keyframe animations with caller-supplied durations and supports larger native inputs with explicit tile spacing. Sequence frames expose their coded planes together with clean aperture, rotation and mirroring in `AvifImageMetadata`. The reader expresses reflected track matrices using left-to-right mirroring and the equivalent quarter turn.

The `EncodeLossless(image, tiles)` overload writes native 8-, 10- and 12-bit stills using an `Av1LosslessTileLayout`. The layout accepts either log₂ counts for uniform spacing or explicit column widths and row heights in 64-pixel superblocks. Use `DecodeNative(file, limits)` with `AvifNativeDecodeLimits` to read larger stills. Both APIs support dimensions up to 16,384 pixels and 35,651,584 decoded pixels. The decode budget includes retained grid tiles, transform inputs and auxiliary alpha. The native still file limit is 8 MiB.

`AvifEncoder.EncodeLossyNative(image, quantizer)` compresses the colour planes at their native precision and preserves alpha losslessly. Its tile overload also accepts larger inputs under the native still limits. `EncodeLossySequence` writes predicted colour pictures between sync samples and writes each alpha picture losslessly. Its tile overloads accept uniform or explicit tile spacing, with either all-keyframe output or a specified keyframe interval.

`ReadSequenceInfo` reads the dimensions, time base, frame count and repetition. Use `DecodeSequenceSamples` to enumerate decoded frames in coded sample order without buffering the whole animation. Each frame carries its presentation timestamp and duration.

`EncodeLosslessLayers` and `EncodeLossyLayers` write two to four spatial layers and preserve alpha losslessly. By default each layer is coded independently. Pass `predictEnhancementLayers: true` to `EncodeLossyLayers` to predict each enhancement from the preceding colour layer. `DecodeNativeLayer` accepts a spatial ID and `DecodeNative` returns the highest available layer.

`EncodeLosslessIdentity` stores native colour and alpha once and writes a derived image item for the displayed crop and orientation. Its presentation overload applies a second set of transforms to the source presentation geometry.

`ReadItemDirectory` returns the primary item ID and the item relationships in a still AVIF. Use `DecodeNativeItem` to select an image, thumbnail or depth item by ID. `EncodeLosslessCollection` writes up to eight 8-, 10- or 12-bit images with an explicit primary image and optional thumbnail or monochrome depth relationships.

`AvifImageMetadata.ContentLightLevel` and `MasteringDisplay` preserve HDR metadata in stills and sequences. `DecodeLinearRgb` applies supported CICP transfer and matrix functions in the declared primaries. It reports PQ in cd/m² and SDR or HLG in relative linear units. `DecodeGainMap` exposes the base and gain planes and their metadata. Use its `AvifNativeDecodeLimits` overload for larger files. The decoded-pixel budget includes the base, alpha and gain images and their tiles. `EncodeLosslessWithGainMap` preserves those planes. `DecodeGainMappedRgb` renders a requested display headroom in the signalled application space. Supported conversion between base and alternate primaries covers BT.709, BT.2020 and Display P3. Applications can apply ICC transforms separately.

Deblocking is enabled by default; CDEF strength defaults to zero to retain fine texture. Set `CdefStrength = -1` for the earlier quantizer-based heuristic, or use 0 through 15. `DeblockingStrength` accepts -1 for automatic strength or 0 through 63. `EnableFilters = false` disables both filters.

For further experiments, `AdaptiveQuantization` accepts 0 through 32; zero disables segmentation and positive values set the spacing between segment quantizers. `LumaDcQuantizerDelta` and `VChromaQuantizerDelta` allow separate luma-DC and V-component tuning; V otherwise shares `ChromaQuantizerDelta`. `RateDistortionStrength` accepts finite values from 0 through 2, defaulting to 0.1. `EnableAdaptiveRateEstimation` optionally simulates probability adaptation and measures prediction signals. These controls need evaluation against the caller's images and quality target.

`EncodeRgbPalette` retains the earlier RGB palette prototype for comparison. Its zero residual quantizer does not make palette selection lossless.

## Decoding thumbnails

`DecodeRgb` takes a `ReadOnlySpan<byte>` and returns tightly packed RGB24 `Pixels` in row order. It converts supported BT.601, BT.709 and BT.2020 nonconstant luminance matrix values and uses bilinear upsampling for subsampled chroma. Other viewers can use different interpolation and rounding.

`DecodeNative` returns coded dimensions, CICP values, sampling, alpha and metadata before display transforms. `Samples` contains Y, U and V in order, G, B and R for the identity matrix, or one plane for monochrome. Samples deeper than 8 bits use little-endian 16-bit integers. The primary-item reader accepts AV1 data inside file-relative, inline and item-relative extents. It limits input to 8 MiB and each dimension to 512 pixels. Unsupported coding tools and detected corruption raise `InvalidDataException`. Use trusted generated thumbnails during evaluation.

To decode a generated file to a new binary PPM without FFmpeg, run the following command from the repository root. The destination directory must exist. The command refuses to overwrite a file.

```powershell
dotnet run --project tests/AV1Sharp.Checks -c Release -- --decode artifacts/transforms/public-defaults.avif artifacts/decoded.ppm
```

## Choosing an encoding speed

Use the default settings when storage matters. For a quick preview, `AvifEncoderOptions.Fast` selects 8, 16 or 32-pixel blocks from local contrast and grain. It ranks luma predictions with a 2 by 2 Hadamard transform and fully evaluates the best two. It tests a small set of chroma predictions and skips alternative transforms and angle refinement.

Fast uses a base quantizer of 60. It lowers the luma quantizer to 46 for grain and raises it to 74 for high contrast. The chroma delta is -4 and the deblocking strength is 6. It enables adaptive rate estimation and coefficient optimisation. These settings apply in a single encode without a reference image or a search over files. Fast can still lose detail and produce larger files than the default.

For a smaller preview, try `AvifEncoderOptions.Fast with { Quantizer = 62 }`. On [five public-domain photographs](docs/avif-comparison.md), this saved 2.2% against Fast at Q60 with a slight drop in SSIM.

The preset is immutable. Use `AvifEncoderOptions.Fast with { Quantizer = 50 }` to change the quantizer for one call. Setting `ExtendedSearch = true` restores the full block and prediction search. Alternative transforms and angle refinement have their own switches.

See the [AVIF comparison with Magick.NET](docs/avif-comparison.md) for speed, size, quality and texture measurements.

## Searching for smaller files

Set `ExtendedSearch = true` to test offsets around all eight available directional modes when angle refinement is enabled. The encoder then compares up to six predictions in the transform search. This costs more CPU time. `ChromaRateScale` multiplies the weight given to estimated colour bits. Its default is 1 and its range is 0 through 8. Lower values favour colour fidelity.

Use `EncodeFilterVariants` when comparing several filter settings. It encodes the tile once and returns the unfiltered file first, followed by one file per requested pair in order. The pairs override the filter settings in the options. Each pair specifies deblocking strength and CDEF strength.

```csharp
var options = new AvifEncoderOptions
{
    Quantizer = 60,
    ExtendedSearch = true,
    EnableAdaptiveRateEstimation = true
};
byte[][] candidates = AvifEncoder.EncodeFilterVariants(rgb24, width, height, options,
    (-1, 0), (4, 0), (12, 0), (0, 2));
```

Compare decoded candidates against the source before choosing a file. The smallest candidate can lose texture. The encoder itself performs no decoding.

## Build and check

From the repository root:

```powershell
dotnet build AV1Sharp.slnx -c Release
powershell -File scripts/test-av1sharp.ps1 -FfmpegPath ffmpeg
powershell -File scripts/test-av1sharp.ps1 -FfmpegPath ffmpeg -NativeAot
```

FFmpeg is a test oracle only. The checks require its `libdav1d` and `libaom-av1` decoders. They exercise both coding paths, including odd dimensions, partial superblocks, quantizer extremes, signed chroma deltas and filters. Unfiltered decoded planes must match our reconstruction exactly; filtered outputs must agree across all three decoders. Palette checks also verify exact preservation of flat colours. Generated files stay under `artifacts`. NativeAOT publishing requires the existing Windows native build toolchain; the script does not install it.

VS Code includes **AV1Sharp image checks** and **AV1Sharp video checks**. Both use `ffmpeg` from PATH.

To encode an existing eight-bit binary PPM fixture during a check:

```powershell
dotnet run --project tests/AV1Sharp.Checks -c Release -- artifacts/manual ffmpeg artifacts/fixture.ppm
```

The checks write `input.avif` and a decoded RGB file in the output directory. Reserve that directory for generated validation files: existing fixture outputs there are replaced on reruns. Input and output files must be separate.

To compare the managed decoder, dav1d and libaom on every transform-coded file in a generated directory, run the following command.

```powershell
dotnet run --project tests/AV1Sharp.Checks -c Release -- artifacts/audit ffmpeg --verify-directory artifacts/transforms
```

To check our reconstructed planes against both decoders on a directory of private PPM fixtures:

```powershell
dotnet run --project tests/AV1Sharp.Checks -c Release -- artifacts/source-audit ffmpeg --verify-sources artifacts/natural-ppm
```

## Specification references

The implementation follows the [AV1 specification](https://aomediacodec.github.io/av1-spec/av1-spec.pdf), [AVIF 1.2.0](https://aomediacodec.github.io/av1-avif/v1.2.0.html) and [AV1 ISO Media File Format Binding 1.3.0](https://aomediacodec.github.io/av1-isobmff/v1.3.0.html). The numeric probability tables come from the specification. The standards retain their published notices.

The generated tables are checked in. To regenerate them, place sections 08, 09 and 10 from [the pinned AV1 revision](https://github.com/AOMediaCodec/av1-spec/tree/5e04f3f75e73a5898d7616c47c52f032144b8f80) in `artifacts/specs` under their original Markdown filenames. Put the full revision hash in `revision.txt` alongside them and run `powershell -File scripts/generate-avif-tables.ps1`.
