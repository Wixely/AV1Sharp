# Image and video benchmarks

## AVIF thumbnails

AV1Sharp Fast used 691 more bytes than libaom across five 400×246 thumbnails. The default preset saved 8,219 bytes over Fast but scored lower on average luma SSIM.

| Encoder | Images/s | Total AVIF bytes | Mean RGB PSNR (dB) | Mean luma SSIM |
| --- | ---: | ---: | ---: | ---: |
| AV1Sharp Fast Q60 | 5.21 | 158,934 | 37.147 | 0.989398 |
| AV1Sharp default Q60 | Untimed | 150,715 | 37.160 | 0.987640 |
| libaom cpu-used 6, CRF 14 | 6.42 | 158,243 | 37.531 | 0.990065 |

Each encoder read the same RGB image scaled from the first frame of a 30-frame USGS clip. FFmpeg ran libaom in single-threaded still-picture mode. We decoded each AVIF with dav1d to score it against the RGB input. AV1Sharp, dav1d and libaom produced identical planes for all ten AV1Sharp files.

For each encoder we divided five images by the sum of the five median times. Each [median](benchmarks/image-timings.csv) covers three separate command invocations per image, including file I/O. Each timed file matched its [scored output](benchmarks/images.csv) byte for byte. These rates include startup costs that the [in-process photo benchmark](avif-comparison.md) excludes.

## AV1 video

In the four-clip test, the basic AV1Sharp encoder used **1.68 times libaom's bytes at matched YUV PSNR**. The difference varied from 1.27 times on the lava clip to 3.09 times on the flood clip. Lava contributed 56% of AV1Sharp's total payload, so the pooled result is closer to its ratio than to the other three.

### Payload at comparable quality

Each ratio divides AV1Sharp's measured bytes by the other encoder's estimated bytes. A ratio above 1 means AV1Sharp needed more space. The two matches use independent quality targets.

| Encoder | Bytes at matched PSNR | Ratio | Bytes at matched SSIM | Ratio |
| --- | ---: | ---: | ---: | ---: |
| AV1Sharp | 4,728,945 | 1.00× | 4,728,945 | 1.00× |
| libaom | 2,815,216 | 1.68× | 2,619,581 | 1.81× |
| SVT-AV1 | 3,148,787 | 1.50× | 2,955,072 | 1.60× |
| rav1e | 3,482,829 | 1.36× | 3,237,299 | 1.46× |
| x264 | 3,588,829 | 1.32× | 3,373,572 | 1.40× |
| x265 | 3,601,382 | 1.31× | 3,369,923 | 1.40× |

### Differences between clips

Each column shows the AV1Sharp size ratio at matched YUV PSNR.

| Clip | AV1Sharp bytes | vs libaom | vs SVT-AV1 | vs rav1e | vs x264 | vs x265 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Flood | 509,459 | 3.09× | 2.78× | 2.08× | 1.69× | 1.84× |
| Lava | 2,662,582 | 1.27× | 1.13× | 1.10× | 1.11× | 1.04× |
| River | 482,308 | 2.80× | 2.58× | 1.62× | 1.78× | 1.79× |
| Summit | 1,074,596 | 2.86× | 2.51× | 2.10× | 1.75× | 2.19× |

### Measured encoding speed and quality

All rows below are actual timed runs. The quality settings differ. For example, SVT-AV1 at preset 8 and CRF 34 ran at 187.9 fps, but its mean PSNR was 1.76 dB below AV1Sharp Q70. The matched sizes above cannot be combined with these speeds to infer throughput at equal quality.

| Encoder | Format | Setting | Frames/s | Total payload bytes | Mean YUV PSNR (dB) | Mean luma SSIM |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| AV1Sharp | AV1 | Q70 | 56.9 | 4,728,945 | 39.762 | 0.975655 |
| libaom | AV1 | cpu-used 8, CRF 32 | 43.1 | 1,404,300 | 38.269 | 0.962712 |
| SVT-AV1 | AV1 | preset 8, CRF 34 | 187.9 | 1,541,690 | 38.005 | 0.961938 |
| rav1e | AV1 | speed 8, QP 80 | 19.6 | 1,928,840 | 37.267 | 0.961537 |
| x264 | H.264 | medium, CRF 23 | 260.2 | 1,707,190 | 37.069 | 0.958209 |
| x265 | HEVC | medium, CRF 25 | 136.5 | 1,388,737 | 36.607 | 0.951343 |
| H264Sharp | H.264 | CAVLC, QP 24 | 8.4 | 4,256,944 | 36.395 | 0.959520 |

### Decoding the same files

All three decoders wrote identical I420 bytes for all 480 pictures from the four AV1Sharp Q70 streams. The commands decoded to disk. FFmpeg used one decoder thread.

| Decoder | Frames/s |
| --- | ---: |
| dav1d | 811.3 |
| libaom | 495.0 |
| AV1Sharp | 346.9 |

### How to read the video results

The size comparison uses each clip's AV1Sharp Q70 reconstruction as its own target. For every other AV1 encoder, x264 and x265, the script varies quality until measured points surround that target. It interpolates payload bytes linearly between the closest scores on either side, once for YUV PSNR and separately for luma SSIM. It sums those estimates across clips before dividing. There is no extrapolation. Matching either metric does not guarantee that two pictures look alike.

The speed comparison uses actual files at the settings shown, so quality differs. For each clip the script times three fresh processes and takes the median, including startup, file I/O and shutdown. It divides 480 frames by the sum of those four medians. Hashing, probing and scoring run outside the timer. Repeated outputs must match byte for byte. Additional settings for the quality search run once and contribute no timing data to the comparison. The table reports the arithmetic mean of the four clip scores.

Each input contains 120 planar 8-bit 4:2:0 frames at 416×256 and 30 fps. The four USGS excerpts show a flood, a lava fountain, a river and a volcanic summit. FFprobe sums the compressed packet sizes, excluding IVF headers. FFmpeg decodes AV1 with dav1d, AVC with its H.264 decoder and HEVC with its HEVC decoder. It then scores the original and decoded raw planes on the same timeline. The script checks the decoded length and requires 120 PSNR and SSIM records per clip.

The AV1Sharp CLI uses its basic low-delay encoder with a key interval of 120. The FFmpeg encoders can use lookahead and reordering. They receive `-threads 1 -g 120`. SVT-AV1 also uses `lp=1`, x264 disables scene cuts, and x265 disables pools and scene cuts with one frame thread. These settings do not enforce equal CPU use or equal latency. On the flood clip, libaom inserted a second keyframe and rav1e used three. All other measured streams had one keyframe. The [measurements](benchmarks/scores.csv) include the actual counts. The [experimental compression results](video-comparison.md) use different encoder settings and clips.

H264Sharp uses its default CAVLC mode at QP 24. A separate flood-clip sweep gave 34.99 dB at QP 24 and 25.90 dB at QP 20 despite the larger file. At QP 20, FFmpeg measured 42.95 dB on the first frame and 22.85 dB on the last. The exploratory run at QP 1 failed to encode. The sweep did not establish a reliable quality bracket, so H264Sharp appears only in the measured table. The cause of the decline remains open.

## Reproduce the comparison

The run used Windows x64, an AMD Ryzen Threadripper 9960X, .NET 10 NativeAOT, [AV1Sharp 0.1.0 preview](https://github.com/Wixely/AV1Sharp/tree/v0.1.0-preview), [H264Sharp a048a7d](https://github.com/Wixely/H264Sharp/tree/a048a7d703b25ff157ec800cd7b0881d8da20855) and FFmpeg's Gyan full build `2026-09-17-git-7070fe638e`. Use the same FFmpeg build for preparation, encoding and scoring. Different builds can change the input hashes. Use trusted media and a new output directory. The script keeps intermediate streams and raw pictures for inspection.

From the repository root, prepare the four clips in Windows PowerShell 5.1. The script verifies their [SHA-256 hashes](../scripts/camera-hashes.psd1) before encoding.

```powershell
$media = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public/media/video'
$filter = 'fps=30,scale=416:256:force_original_aspect_ratio=increase:flags=lanczos,crop=416:256,format=yuv420p'
New-Item -ItemType Directory -Path artifacts/camera
ffmpeg -n -ss 19 -i "$media/multimediaFile-4266.mp4" -frames:v 120 -vf $filter -an artifacts/camera/lava120.yuv
ffmpeg -n -ss 9 -i "$media/20250116_0.mp4" -frames:v 120 -vf $filter -an artifacts/camera/summit120.yuv
ffmpeg -n -ss 41 -i "$media/OTR-WestMDFlood_%281%29.mp4" -frames:v 120 -vf $filter -an artifacts/camera/flood120.yuv
ffmpeg -n -ss 9 -i "$media/River%20at%20bridge%2030s.mp4" -frames:v 120 -vf $filter -an artifacts/camera/river120.yuv
```

[Publish the CLI](../README.md#build-and-run) and put FFmpeg and FFprobe on PATH. The optional `-H264Sharp` argument accepts the path to the sibling executable. Omit it to run only the AV1Sharp and FFmpeg tests.

```powershell
./scripts/compare-codecs.ps1 -Av1Sharp artifacts/cli/av1sharp.exe -CameraDirectory artifacts/camera -Output artifacts/codecs -H264Sharp path/to/h264sharp.exe
./scripts/summarize-codecs.ps1 artifacts/codecs | Format-Table -AutoSize
./scripts/summarize-codecs.ps1 artifacts/codecs -Decode
```

To inspect the recorded results without encoding, replace `artifacts/codecs` in the summary commands with `docs/benchmarks`. Add `-Scene flood120` to isolate one clip. In [scores.csv](benchmarks/scores.csv) the first row for each encoder and clip is the timed setting. The other rows supply quality brackets. [decode.csv](benchmarks/decode.csv) contains the decoder timings.

### Reproduce the thumbnail test

Use the same media URL and filter as above. The shorter clips begin one second later and include a fifth scene at Steamboat Geyser.

```powershell
ffmpeg -n -ss 20 -i "$media/multimediaFile-4266.mp4" -frames:v 30 -vf $filter -an artifacts/camera/lava.yuv
ffmpeg -n -ss 10 -i "$media/20250116_0.mp4" -frames:v 30 -vf $filter -an artifacts/camera/summit.yuv
ffmpeg -n -ss 42 -i "$media/OTR-WestMDFlood_%281%29.mp4" -frames:v 30 -vf $filter -an artifacts/camera/flood.yuv
ffmpeg -n -ss 10 -i "$media/River%20at%20bridge%2030s.mp4" -frames:v 30 -vf $filter -an artifacts/camera/river.yuv
ffmpeg -n -ss 12 -i "$media/Steamboat%2030s.mp4" -frames:v 30 -vf $filter -an artifacts/camera/geyser.yuv
dotnet publish tests/AV1Sharp.Checks -c Release -r win-x64 -p:PublishAot=true -p:NuGetLockFilePath=obj/native.lock.json -o artifacts/checks
./scripts/benchmark-thumbnails.ps1 -Encoder artifacts/checks/AV1Sharp.Checks.exe -CameraDirectory artifacts/camera -Output artifacts/stills -Crfs 6,10,14,18,22,26,30 -TimeCrf 14
```

The thumbnail script writes `scores.csv` and `timings.csv`. The repository stores them as `images.csv` and `image-timings.csv` to distinguish them from the video measurements.
