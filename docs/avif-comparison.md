# AVIF thumbnail comparison

## Fast texture experiment on 2026-12-13

Fast now applies the high-contrast quantizer above a luma standard deviation of 22 instead of 20 on 8 by 8 blocks. Reducing deblocking strength from 10 to 6 also preserved more texture. We kept two luma finalists. Evaluating a third on grainy blocks reduced mean detail error by only 0.3% in preliminary managed RGB tests.

We selected the settings on the five video frames below, then tested five separate USGS photographs. At Q60, detail error fell and both PSNR and SSIM rose on every photograph. Total size increased by 1.84%. The table sums bytes and averages the scores with equal weight per photo.

| Five photographs | Bytes | RGB PSNR (dB) | Luma SSIM | Detail MSE |
| --- | ---: | ---: | ---: | ---: |
| Previous Fast Q60 | 139,606 | 36.232 | 0.985175 | 83.76 |
| Revised Fast Q58 | 145,270 | 36.469 | 0.986277 | 71.59 |
| Revised Fast Q60 | 142,169 | 36.348 | 0.985659 | 75.94 |
| Revised Fast Q62 | 139,081 | 36.234 | 0.984997 | 80.78 |
| Revised Fast Q64 | 136,388 | 36.123 | 0.984310 | 85.27 |

We measured the other quantizers after validation to check the tradeoff at a similar size. At Q62, the revised encoder saved 525 bytes against the previous Q60 and reduced mean detail error by 3.56%. Mean SSIM fell by 0.000178.

| Photograph | Previous / revised Q60 bytes | Detail MSE before / after | Estimated libaom bytes at revised SSIM |
| --- | ---: | ---: | ---: |
| [Winter bison](https://www.usgs.gov/media/images/bison-yellowstone-national-park) | 16,260 / 16,327 | 42.91 / 41.65 | 14,153 |
| [Yellowstone bison](https://www.usgs.gov/media/images/bison-yellowstone-national-park-1) | 43,970 / 45,005 | 106.15 / 94.25 | 44,300 |
| [Joshua trees](https://www.usgs.gov/media/images/joshua-trees-inyo-mountains-above-eureka-valley-ca) | 38,159 / 38,902 | 99.08 / 88.46 | 38,739 |
| [Mountains, forest and plains](https://www.usgs.gov/media/images/mountains-forest-and-plains) | 18,750 / 18,968 | 67.59 / 64.77 | 17,254 |
| [California woodlands](https://www.usgs.gov/media/images/woodlands-and-forest-california) | 22,467 / 22,967 | 103.05 / 90.59 | 22,077 |

At matched luma SSIM, the estimated libaom total was 136,524 bytes. The Fast size gap went from 4.03% to 4.14%. At matched RGB PSNR it went from 6.30% to 5.83%. Mean detail MSE at matched SSIM was 73.27 for libaom and 75.94 for Fast. Five outdoor photos cannot establish performance across a whole photo library.

On the original video frames, revised Fast used 158,934 bytes against an estimated 154,734 for libaom at matched SSIM (+2.71%). Mean detail MSE fell from 94.48 to 85.56, close to libaom's estimated 85.46 at the new SSIM.

### Reproduce the photo comparison

USGS marks all five linked photos as public domain. Save each Original download outside the repository as the last part of the linked page URL plus `.jpg`. The script checks the original SHA-256 values in `scripts/photo-hashes.psd1`. FFmpeg scales each image with Lanczos to fit within 400 by 400 pixels, rounding to even dimensions. Use a fresh output directory outside the repository.

```powershell
./scripts/benchmark-thumbnails.ps1 -Encoder $cli -PhotoDirectory $photos -Output $output -Crfs 8,12,14,16,18,20,24 -ExtraFastQuantizers 58,62,64
$inputs = (Get-ChildItem -LiteralPath $photos -Filter '*.jpg').BaseName | ForEach-Object { Join-Path $output "$_.ppm" }
$env:DOTNET_TieredCompilation = '0'
& $cli --benchmark-thumbnails @inputs
```

The script records all settings in `scores.csv`. It matches Fast Q60 against libaom in `matched.csv` by luma SSIM and `matched-psnr.csv` by RGB PSNR. It skips unbracketed points with a warning. The decoder and metrics follow the method below. We used FFmpeg build 7070fe638e and .NET 10 Release on Windows x64. Each timing run warmed up once and measured the median of seven in-memory batches. Two runs in opposite order averaged 6.85 images/s before and 6.71 after (98% retained). The timings exclude file access and decoding.

## Previous Fast preset on public-domain frames, 2026-12-13

AV1Sharp Fast produced 156,546 bytes across five thumbnails. FFmpeg's libaom encoder would use an estimated 152,522 bytes at the same luma SSIM, a **2.64% size gap**. Fast had higher detail error on all five frames. The default preset used 150,715 bytes in total, with lower SSIM than Fast on four frames. These are single frames from five USGS videos. The sample is too small to generalise to photo libraries.

| Scene | Fast bytes | Estimated libaom bytes | Fast luma SSIM | RGB PSNR in dB, Fast / libaom | Detail MSE, Fast / libaom |
| --- | ---: | ---: | ---: | ---: | ---: |
| Lava | 40,225 | 40,527 | 0.99209 | 36.91 / 37.37 | 113.21 / 104.46 |
| Summit | 25,064 | 23,300 | 0.98199 | 37.26 / 37.28 | 80.24 / 75.37 |
| Westernport flood | 33,155 | 32,192 | 0.99128 | 36.95 / 37.14 | 106.08 / 102.03 |
| Gibbon River | 35,004 | 34,349 | 0.99016 | 36.63 / 36.92 | 101.11 / 97.35 |
| Steamboat Geyser | 23,098 | 22,154 | 0.98942 | 37.22 / 37.44 | 71.76 / 69.12 |

Use the [video benchmark](video-comparison.md) source links and preparation commands for the five 30-frame USGS clips. The script checks their SHA-256 hashes, then converts the first frame of each from limited-range BT.709 to a 400 by 246 RGB thumbnail with Lanczos scaling. All encoders receive those pixels. Use a fresh output directory.

```powershell
./scripts/benchmark-thumbnails.ps1 -Encoder $cli -CameraDirectory artifacts/camera -Output artifacts/thumbnails
```

The script uses the public Fast and default settings. FFmpeg encodes full-range BT.601 4:2:0 AVIF with libaom, one thread, CPU-used 6 and CRF 4, 8, 10, 12, 14, 16, 18, 20, 24 and 30. All RGB scores use the same dav1d decoding and colour conversion. The ten managed files also decoded to identical planes with AV1Sharp, dav1d and libaom.

`scores.csv` records measured values. `matched.csv` interpolates libaom size, PSNR and detail metrics linearly between the two SSIM measurements bracketing each Fast score. All libaom values in the table are estimates. Matching SSIM alone leaves visible detail and colour differences possible.

We average SSIM across complete 8 by 8 BT.601 luma blocks. Detail is four times the centre luma minus its four direct neighbours. Detail MSE measures the squared change in that value over interior pixels of blocks with source variance from 4 to 625. Lower is better. The energy ratio divides decoded detail energy by source detail energy. These results use a separate dataset and metric set from the historical comparison below.

## Historical photo comparison

Measured on 2026-12-12 with 242 photographs on Windows x64. These are sample results for AVIF still images. The comparison covers AV1Sharp and Magick.NET-Q8-AnyCPU 15.1.2 with HEIC speed 6 and alpha disabled.

**Magick.NET was fastest.** AV1Sharp Fast came closest in throughput. For the smallest total that passed all the per-image checks, AV1Sharp needed settings selected individually for these photographs. It saved 104,209 bytes (4.65%) against the matched Magick.NET output. The default produced an even smaller total, but only 81 photographs met all the quality and texture limits.

## Size, quality and time

| Encoder and settings | Total bytes | Mean KB | 95th percentile KB | Luma SSIM | RGB PSNR (dB) | Batch (s) | Passed / 242 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Magick.NET, matched | 2,242,528 | 9.27 | 17.06 | 0.987854 | 40.8818 | 2.43 | 242 |
| Magick.NET, quality 70 | 2,147,086 | 8.87 | 17.65 | 0.987724 | 40.8929 | 2.35 | 108 |
| Previous Fast, quantizer 60 | 2,507,206 | 10.36 | 21.33 | 0.985330 | 40.4953 | 2.85 | 33 |
| AV1Sharp Fast, base quantizer 60 | 2,356,857 | 9.74 | 21.01 | 0.987100 | 40.5634 | 2.78 | 68 |
| AV1Sharp default, quantizer 60 | 2,131,173 | 8.81 | 19.73 | 0.987414 | 40.8618 | 61.27 | 81 |
| AV1Sharp, individually tuned | 2,138,319 | 8.84 | 16.84 | 0.988276 | 40.8629 | 116.94 | 242 |

KB means 1,000 bytes. SSIM and PSNR are arithmetic means of the individual image scores. The matched row sets the per-image targets and passes by definition. Magick.NET quality and AV1Sharp quantizer use different scales.

The fixed settings give a more realistic comparison for a new thumbnail service. Magick.NET at quality 70 produced files averaging just 66 bytes more than AV1Sharp's default, with higher mean SSIM and PSNR. AV1Sharp Fast encoded the batch about 22 times faster than AV1Sharp's default at a cost of 10.6% more bytes.

## File sizes and texture

| Encoder | Smaller than matched | Smaller and passed | Box photo bytes | Box detail energy | Box detail error |
| --- | ---: | ---: | ---: | ---: | ---: |
| Magick.NET, matched | — | — | 16,515 | 100% | 100% |
| Magick.NET, quality 70 | 130 | 0 | 17,654 | 98.8% | 90.8% |
| Previous Fast | 104 | 0 | 23,708 | 90.3% | 88.3% |
| AV1Sharp Fast | 109 | 0 | 22,334 | 92.8% | 68.5% |
| AV1Sharp default | 148 | 7 | 20,170 | 71.4% | 84.9% |
| AV1Sharp, individually tuned | 188 | 188 | 17,193 | 90.9% | 81.4% |

The box crop measures the speckled surface of a cardboard package. The percentages compare each encode to matched Magick.NET. Lower error indicates a closer match to the original detail. Low energy can indicate smoothing even when the error is low. The default lost enough grain here to miss the 90% floor. Both measures are experimental and visual review remains important.

## Fast preset validation

The revised Fast preset reduced 207 of 242 files and saved 150,349 bytes (6.0%) overall against the previous preset. Of the 233 photographs with enough noisy pixels to score, 132 passed the noise checks, up from 84. Fast still produced 5.1% more bytes than matched Magick.NET. None of its 109 smaller files met every matched quality requirement.

We set aside every fourth photograph in the original sample order before selecting the new settings. This left 182 images for development and 60 for validation. The 60 were part of earlier experiments, so these results only test the changes in this round.

| Reserved 60 photographs | Previous Fast | Revised Fast |
| --- | ---: | ---: |
| Total bytes | 551,581 | 519,123 |
| Mean luma SSIM | 0.985510 | 0.987266 |
| Mean RGB PSNR (dB) | 40.908 | 41.006 |
| Passed noise checks | 20/57 | 29/57 |
| Passed all checks | 5/60 | 14/60 |

The new preset saved 5.9% on the reserved group. It reuses prediction buffers and selects a quantizer for each block using contrast and fine detail. The median of three batch times was 2.78 seconds versus 2.85 seconds previously. The ranges overlapped (2.76–3.30 and 2.84–3.32 seconds), so the timing evidence supports similar throughput. All three runs of each version reproduced the same files. AV1Sharp, dav1d and libaom agreed on every decoded plane for the revised set.

## What changed

The encoder reuses probability estimates within a tile, precomputes which coefficients affect their neighbours and avoids temporary heap arrays during transforms. It also stops comparing smaller blocks once their accumulated cost exceeds the larger block's cost. The Fast preset limits block sizes, ranks predictors before quantizing them and reduces the chroma search.

| Default encoder measurement | Before | After |
| --- | ---: | ---: |
| Batch wall time | 78.69 s | 61.27 s |
| Mean managed allocation per image | 607.55 MB | 276.20 MB |
| Total bytes | 2,131,173 | 2,131,173 |

The default encoded all 242 files byte for byte as before. The tuned outputs also reproduced the previous 242 files exactly. Allocation measures cumulative managed allocations on the encoding thread. It excludes native allocations and does not measure peak memory. Fast allocations fell from 24.81 MB to 17.80 MB per image in the median-time runs.

## How to interpret the results

- The private source set contains 242 JPEG photographs. The resize step preserved aspect ratio and capped the longest edge at 400 pixels without enlarging small images. All encoders received the same opaque pixels.
- The matched Magick.NET settings came from an earlier per-image search for the SSIM of a quality-82 JPEG. Quality 70 is a fixed control near the mean selected quality. AV1Sharp's tuned row replays a previous search against the matched images. No public preset reproduces that search on unseen photographs.
- A Release build ran three warmed batches for each Fast version and one for each other configuration, with up to eight concurrent encodes. The Magick.NET thread resource limit was two. Timings include encoding to memory and exclude input preparation, settings searches, decoding, scoring and file writes. Treat timings as indicative. Machine load and scheduling vary.
- Magick.NET decoded every file for scoring. SSIM uses 8 by 8 luma blocks. PSNR uses all RGB bytes. To pass, an image must meet the matched SSIM, lose at most 0.1 dB of PSNR and meet the texture checks below.
- Detail is four times the centre luma minus the sum of its four neighbours. The mean squared error in this quantity must not exceed the matched error in blocks with source variance from 4 to 625. For blocks with variance from 4 to 256 and mean squared source detail at least twice the variance, the test requires at least 64 qualifying pixels. It then requires at least 90% of the smaller source and matched detail energies and at most 103% of the matched error. The same two limits apply separately to a 62 by 46 pixel box crop.

The next useful test is a held-out set with fixed settings chosen before seeing any comparison scores.
