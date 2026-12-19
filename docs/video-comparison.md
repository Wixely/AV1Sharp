# AV1 video compression

## Combined low-delay settings

These runs combine wide local searches, a quarter-pixel refinement with regular interpolation, sampled switchable interpolation, directional keyframes, local warp, 32×32 partition trials, inter coefficient scoring, adaptive deblocking and adaptive CDEF. The comparison uses the same seven reserved 720p scenes, 120 frames per scene and a 30-frame keyframe interval. Each quality target comes from the earlier wider-search run. The ratios divide pooled AV1Sharp bytes by pooled normal libaom bytes, with sizes interpolated per scene at matching quality.

| Target from the wider-search run | YUV PSNR size ratio before | YUV PSNR size ratio after | Bytes saved | Luma SSIM size ratio before | Luma SSIM size ratio after | Bytes saved |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Q65 | 1.493× | 1.422× | 4.74% | 1.606× | 1.525× | 5.03% |
| Q70 | 1.516× | 1.441× | 4.97% | 1.648× | 1.562× | 5.22% |
| Q75 | 1.551× | 1.474× | 4.98% | 1.708× | 1.615× | 5.45% |
| Q80 | 1.589× | 1.506× | 5.19% | 1.760× | 1.661× | 5.62% |

At the Q70 comparison point, Moab saved 11.54% at matched PSNR and used 8,396,079 bytes, or 1.964× libaom. The other scene changes were 6.27% smaller on Kugururok, 3.22% smaller on the coastal scene, 2.19% smaller on boreholes, 2.08% smaller on avocets, 0.93% smaller on the salmon clip and 0.03% larger on caribou. Retaining a second past reference for six pictures brought Moab to 8,376,144 bytes, a further 0.24% saving at that point.

Run the combined settings with the options below and the same prepared seven-clip camera corpus used for the wider-search comparison. The script checks the prepared sources against the manifest and compares all decoded samples with dav1d and libaom.

```powershell
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/combined-moab `
    -CameraDirectory artifacts/local32-heldout -SourceManifest scripts/hd-camera-sources.psd1 `
    -Size 1280x720 -Frames 120 -Scenes moab -Quantizers 55,60,65,70,75 `
    -LargeLocalPartitions -WideLocalMotion -RefineRegularMotion -SampledFilter -SwitchableFilter `
    -OptimizeInter -DeblockingStrength -1 -CdefStrength -1 -DirectionalKey -LocalWarp -StreamChecks
```

### Fresh scene check

The four new scenes were selected before running the current encoder on them. They cover a forested river corridor, a fixed camera on a spouting pool, wildlife from a moving vehicle and an aerial survey sequence that crosses a cut. USGS lists each source as public domain. The [source manifest](../scripts/fresh-camera-sources.psd1) records the source pages, starting times and SHA-256 of each 120-frame I420 input.

| AV1Sharp quantizer | Pooled size vs. normal libaom at matched YUV PSNR | Pooled size vs. normal libaom at matched luma SSIM |
| --- | ---: | ---: |
| 60 | 1.750× | 2.032× |
| 70 | 1.813× | 2.037× |
| 80 | 1.877× | 2.070× |
| 90 | 1.907× | 2.093× |

At Q70, the matched-PSNR ratios were 1.356× on the bison clip, 1.554× at Biscuit Basin, 2.418× on the Cossatot River and 2.499× on the reservoir clip. All clips retained keyframes at 0, 30, 60 and 90. The reservoir source cut is at frame 64. The three decoders agreed on all AV1Sharp output planes.

The reservoir control with libaom lookahead and alternate references disabled used 1,984,356 bytes at the Q70 PSNR target and 1,940,514 bytes at the luma SSIM target. AV1Sharp used 1,934,253 bytes. Normal libaom used 773,990 and 779,180 bytes at those same targets. The normal libaom run remains the storage baseline.

On the reservoir, disabling only libaom's alternate references increased the estimate to 1,161,303 bytes at matched PSNR and 1,180,126 bytes at matched luma SSIM. An eight-picture lookahead used 1,205,323 and 1,191,960 bytes. Disabling only temporal filtering kept the measured points unchanged. These controls describe the tested FFmpeg and libaom build at these quality settings.

| Scene and managed mode | Bytes at the Q70 PSNR of the low-delay encode | Size change | Bytes at its luma SSIM | Size change |
| --- | ---: | ---: | ---: | ---: |
| Reservoir, low delay | 1,934,253 | | 1,934,253 | |
| Reservoir, intra-only refresh | 1,883,809 | −2.61% | 1,885,987 | −2.50% |
| Reservoir, six-picture lookahead | 1,597,953 | −17.39% | 1,588,360 | −17.88% |
| Cossatot, low delay | 3,949,886 | | 3,949,886 | |
| Cossatot, intra-only refresh | 3,960,880 | +0.28% | 3,968,198 | +0.46% |
| Cossatot, six-picture lookahead | 3,120,821 | −20.99% | 2,935,804 | −25.67% |

The lookahead rows use a −36 anchor quantizer delta and a −24 keyframe quantizer delta. They still use 2.065× and 1.911× normal libaom's bytes at matched PSNR respectively. Use the same camera and quality sweeps for these runs, with `-BufferedGroup 6 -HierarchicalAnchors -AnchorQuantizerDelta -36 -KeyQuantizerDelta -24 -GlobalWarp` for lookahead or `-IntraOnlyRefresh` for low-delay refresh.

Adding `-IntraOnlyRefresh` to the six-picture reservoir encode split the reference group at frame 64. It used 1,564,517 bytes at matched PSNR and 1,555,584 at matched luma SSIM, a further 2.09% and 2.06% saving respectively. The sixteen-picture trial with cut handling and deltas of −60 for anchors and −50 for keyframes used 1,532,701 and 1,522,964 bytes. Both settings kept the scheduled keyframes and matched both independent decoders. On Cossatot, adding cut handling to six-picture lookahead increased size by 0.33% at matched PSNR and 0.53% at matched luma SSIM.

Searching both references for 16×16 and 32×32 partitions in the sixteen-picture reservoir run reduced it to 1,422,081 bytes at the same PSNR and 1,410,214 at the same luma SSIM. Those are further savings of 7.22% and 7.40%. The PSNR result is 1.837× normal libaom's size. Three decoders agreed across all 120 displayed pictures. Use `-SearchBothPartitionReferences` with `-BufferedGroup 16 -HierarchicalAnchors -IntraOnlyRefresh -AnchorQuantizerDelta -60 -KeyQuantizerDelta -50` and the same motion and filtering options.

The same search in six-picture groups reduced Cossatot from 3,130,989 to 2,787,363 bytes at matched PSNR and from 2,951,278 to 2,599,411 at matched luma SSIM. Both variants use buffered cut handling. The resulting size is 1.706× normal libaom at matched PSNR and 2.035× at matched luma SSIM.

With full-luma motion scoring and an inter dead zone of 80, Cossatot used 2,602,361 bytes at matched PSNR and 2,417,060 at matched luma SSIM. The same additions on the sixteen-picture reservoir run used 1,377,744 and 1,367,871 bytes respectively. Their matched PSNR ratios against normal libaom are 1.593× and 1.780×.

For comparison, a low-delay encode with `-KeyFrameInterval 120` and the same reservoir input used 1,833,484 bytes at matched PSNR. Normal libaom used 616,248 bytes with the same interval. Both outputs had one keyframe. The fixed 30-frame benchmark remains the basis for the reported progress.

```powershell
$manifest = 'scripts/fresh-camera-sources.psd1'
$camera = 'artifacts/fresh-december-cameras'
New-Item -ItemType Directory -Force $camera | Out-Null
$entries = Import-PowerShellDataFile $manifest
$filter = 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,setsar=1,format=yuv420p'
foreach ($scene in $entries.Keys) {
    $item = $entries[$scene]
    ffmpeg -v error -nostdin -n -ss $item.StartSeconds -i $item.Source -frames:v $item.Frames `
        -vf $filter -pix_fmt yuv420p -f rawvideo (Join-Path $camera "$scene.yuv")
}
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/fresh-comparison `
    -CameraDirectory $camera -SourceManifest $manifest -Size 1280x720 -Frames 120 `
    -Scenes cossatot,biscuit,roosevelt,willowboat -Quantizers 60,70,80,90 -CompareLibaom -Crfs 10,14,18,22,26,30,34 `
    -LargeLocalPartitions -WideLocalMotion -RefineRegularMotion -RefineLargeMotion -SampledFilter -SwitchableFilter `
    -OptimizeInter -DeblockingStrength -1 -CdefStrength -1 -DirectionalKey -LocalWarp -OverlapMotion -StreamChecks
```

Extend libaom's bracket with CRF 38, 42 and 46 on Cossatot and the reservoir, and CRF 38, 42, 46, 50, 54 and 58 on Biscuit. Pass `-Quantizers @()` and `-CompareLibaom` to run only the reference encoder. Use a fresh output directory for each run.

## Retained and recursive reference anchors

The retained-anchor mode buffers a group and encodes its last picture before the intervening pictures. Those intervening pictures use the two anchors and leave both reference slots intact. The recursive mode also encodes midpoint anchors before the pictures that use them. It can hold several hidden pictures in the same temporal unit and later display each stored picture at its original timestamp. Both options can give an anchor a finer quantizer.

| Moab configuration | Bytes at 40.252 dB YUV PSNR | Change from current low delay | Size vs. normal libaom |
| --- | ---: | ---: | ---: |
| Low delay with directional keyframes, switchable interpolation and local warp | 8,772,153 | | 2.052× |
| Retain anchors over two pictures, anchor delta −8 | 8,518,618 | −2.89% | 1.993× |
| Retain anchors over four pictures, anchor delta −8 | 8,823,580 | +0.59% | 2.064× |
| Retain anchors over eight pictures, anchor delta −8 | 9,955,860 | +13.49% | 2.329× |
| Recursive anchors over eight pictures, anchor delta −24 | 8,614,394 | −1.80% | 2.015× |
| Recursive anchors over 16 pictures, anchor delta −24 | 9,107,082 | +3.82% | 2.131× |

The two-picture mode also saved 3.01% at the matched luma SSIM target of 0.977882. At 30 fps it buffers up to one additional input frame. The eight-picture and 16-picture groups can buffer up to seven and 15 additional input frames respectively. These experiments retain the same 30-frame keyframe cadence. Longer groups were attractive in the libaom controls, but the measured AV1Sharp result still favours the two-picture setup.

An additional direct search around the stationary vector on the farther anchor changed the tested Q75 recursive Moab sizes by less than 0.02% in both group sizes. The encoder retains its original search.

The regression checks compare all YUV samples with dav1d and libaom and verify the display order through multiple keyframes and a partial group. A separate check truncates a packet after three hidden anchors and retries the complete packet to verify that the failed decode left the reference state intact.

A prototype allowing both local single-reference prediction and compound averaging passed the three decoders on the first eight Moab frames. In the fixed regular-filter run it increased the two-reference low-delay file by 0.33% at nearly the same PSNR. In the eight-picture recursive run it increased size by 0.67% and raised PSNR by 0.016 dB. The prototype remains outside the library while the rate benefit is unproven.

## Global affine motion

The optional frame-level affine model uses local translations to estimate camera motion. It replaces the last global translation when its estimated prediction error is lower. The buffered encoder can fit the model to either anchor. The same model then predicts luma and chroma with AV1's warped interpolation.

On the 120-frame Moab clip at 40.252 dB, low-delay affine motion used 8,308,513 bytes, down 1.04% from the combined low-delay settings. The eight-picture recursive run with affine motion and the finer regular-interpolation search used 8,031,279 bytes, down 4.34%, or 1.879× normal libaom. Those settings are opt-in. The generated affine fixture verifies the bitstream and reconstructed planes with dav1d and libaom.

Use `--global-warp 1` in the checks CLI or `-GlobalWarp` in the benchmark script. [AV1 specification, global motion parameters and block warp](https://aomediacodec.github.io/av1-spec/)

## Intra-only refresh and keyframe quantization

The low-delay encoder can try an intra-only picture when the current source differs sharply from its reference. It compares compressed bytes and reconstruction error with the predicted picture, then keeps the lower-cost result. An intra-only picture can refresh a reference slot while preserving the scheduled keyframes.

With buffered single-reference prediction, the same option detects a sharp change in the input pictures before selecting a future anchor. It ends the current group at the last picture before the cut and tries intra-only coding on the next picture. The buffer remains limited to the configured group size.

On an eight-frame diagnostic assembled from public-domain Moab and boreholes footage, the cut was at frame 4. Intra-only refresh reduced size from 476,083 to 388,076 bytes and increased YUV PSNR from 40.846 to 41.132 dB. Frame 4 became intra-only and frame 0 remained the sole keyframe. The three decoders agreed on all sample values. The uncut eight-frame Moab control produced identical streams.

Setting the keyframe quantizer 24 lower than the inter quantizer, with the wider eighth-pixel refinement and overlap, used 7,127,115 bytes on the full Moab clip at 40.252 dB. This saved 1.19% against the same settings with a fixed quantizer. The −40 setting saved 0.48%. The keyframe intervals were the same. In the shorter check the finer keyframe could raise overall PSNR while reducing the minimum PSNR among predicted pictures.

Use `--intra-only-refresh 1` and `--key-quantizer-delta -24` in the checks CLI or `-IntraOnlyRefresh` and `-KeyQuantizerDelta -24` in the benchmark script. [AV1 specification, uncompressed frame header](https://aomediacodec.github.io/av1-spec/)

## Eighth-pixel search and overlapped motion

The eighth-pixel encoder adds horizontal and vertical refinement for local motion on 8×8 and 16×16 blocks. It signals the higher motion precision in the frame and uses the matching luma and chroma interpolation phases. Overlapped motion can also blend the translated prediction with scaled contributions from blocks above and to the left. The encoder weighs its estimated prediction benefit against the motion-mode symbol cost.

On the first eight Moab frames at Q75, adding eighth-pixel search to a fixed switchable-filter and local-warp run changed size from 567,715 to 505,543 bytes. PSNR moved from 38.776 to 38.753 dB. With the combined low-delay settings and eighth-pixel search, adding overlapped motion changed size from 495,771 to 493,392 bytes and PSNR from 38.929 to 38.933 dB. These are short fixed-quantizer tests. The full runs measure held-out size at matched quality.

Across all 120 Moab frames, eighth-pixel motion reduced size from 8,396,079 to 7,383,712 bytes at 40.252 dB YUV PSNR, a 12.06% saving and 1.728× normal libaom's size. At a luma SSIM of 0.977882, size fell 11.92% to 7,068,799 bytes. The quality points are interpolated between encodes with the same four keyframe positions and identical source samples.

Adding overlapped motion used 7,347,499 bytes at the same PSNR, a further 0.49% saving. Testing the fractional refinement on 32×32 blocks used 7,253,342 bytes, a further 1.77% saving over the original eighth-pixel run. Combining both options used 7,212,784 bytes at matched PSNR and 6,872,080 bytes at matched luma SSIM. Use `--eighth-pel 2` or `-RefineLargeMotion` for the larger blocks.

The eight-picture recursive run with global affine motion, eighth-pixel search on blocks up to 16×16 and overlap used 7,132,234 bytes at 40.252 dB, or 1.669× normal libaom. At a luma SSIM of 0.977882 it used 6,759,482 bytes. It buffers up to seven extra input pictures. The recursive run and the larger-block refinement have separate measurements.

Six-picture recursive groups with a −36 anchor quantizer delta, eighth-pixel refinement through 32×32, affine motion and overlap used 6,497,303 bytes at 40.252 dB on Moab. That is 1.520× normal libaom. The six-picture mode buffers up to five extra pictures. The low-delay mode reached 1.667× with a −24 keyframe quantizer delta and the same PSNR target.

Adding the −24 keyframe delta to the six-picture mode used 6,274,359 bytes at 40.252 dB, or 1.468× normal libaom with the dedicated Moab quality bracket. Compared with the seven-scene sweep's coarser libaom bracket it used 1.419×. At that sweep's Moab Q70 luma SSIM of 0.978891, size fell 17.88% from 7,315,656 to 6,007,469 bytes. This setting stays optional. At the Q70 PSNR targets the thermal and salmon clips grew 8.39% and 13.54% compared with the eighth-pixel low-delay option.

Allowing 32×32 and 16×16 luma transform splits in those six-picture groups reduced Moab to 6,211,185 bytes at 40.252 dB, another 1.01% saving and 1.453× normal libaom with the dedicated bracket. At a luma SSIM of 0.978891 it used 5,945,434 bytes, another 1.03% saving. Both estimates use the Q75, Q79 and Q83 sweep. All three decoders agreed on the reconstructed planes.

Adding a search of both references for 16×16 and 32×32 partitions reduced Moab to 5,624,526 bytes at 40.252 dB and 5,411,039 bytes at 0.978891 luma SSIM. That saved another 9.45% and 8.99% respectively. The PSNR result is 1.316× normal libaom with the dedicated bracket. The full Q79 CLI encode took 243 seconds with the expanded search compared with 185 seconds for the transform-split run. These are individual timings. The full-plane checks passed with AV1Sharp, dav1d and libaom.

Scoring every luma sample during eighth-pixel refinement saved another 4.82% at 40.252 dB and 4.74% at 0.978891 luma SSIM. The resulting 5,353,171 bytes at matched PSNR are 1.252× normal libaom. At matched luma SSIM the file size was 5,154,424 bytes. Use `-FullResolutionMotionCost` with `-SearchBothPartitionReferences` and the six-picture settings above to reproduce the sweep.

On the first eight Moab frames at Q79, five warmed Windows x64 NativeAOT encodes took a median of 14.86 seconds with transform splitting, 18.79 seconds with both-reference partition search, and 19.79 seconds with full-luma motion scoring as well. These in-memory runs held 0.54, 0.43 and 0.40 fps. Encoding-thread allocations were 463.2, 468.5 and 466.7 MB per run. Each variant ran in its own process. Their measured peak working sets were 235.8, 173.9 and 203.7 MB respectively.

Increasing the inter DCT dead zone from 70 to 80 reduced Moab to 5,159,605 bytes at 40.252 dB, a further 3.62% saving and 1.207× libaom. At 0.978891 luma SSIM it used 4,926,964 bytes, a further 4.41% saving. The quality points are bracketed by the managed Q75 and Q79 encodes. Use `-InterDeadZone 80` with the full-luma and both-reference settings.

Setting the dead zone to 90 reduced Moab to 5,045,523 bytes at matched PSNR and 4,792,974 at matched luma SSIM. Those are another 2.21% and 2.72% fewer bytes. At 40.252 dB the matched size was 1.180× normal libaom.

### Seven-scene compression checkpoint

The 2026-12-14 comparison uses seven 120-frame camera clips and the same scene targets and libaom brackets as the earlier low-delay comparison. For each clip and quality target, each setting had to bracket the target on its own. The table sums the smallest eligible sizes after measuring all settings, including one- and two-reference low delay and buffered encoding. A fixed or automatically selected preset still needs validation. The moving caribou excerpt was used throughout.

To compare a single preset with fixed targets, run `scripts/match-video-quality.ps1` with that preset's `-Scores`, the baseline `-TargetScores` and the libaom `-ReferenceScores`. Supply the corresponding benchmark CSVs. The script records both sets of quality brackets, checks input hashes and frame counts, and reports keyframe agreement. Benchmark runs now write command, input and packet metadata for managed-only sweeps as well as paired sweeps.

| Target | Eighth-pixel PSNR ratio | Best measured PSNR ratio | Eighth-pixel luma SSIM ratio | Best measured luma SSIM ratio |
| --- | ---: | ---: | ---: | ---: |
| Q65 | 1.372× | 1.240× | 1.466× | 1.269× |
| Q70 | 1.391× | 1.215× | 1.503× | 1.288× |
| Q75 | 1.423× | 1.229× | 1.556× | 1.320× |
| Q80 | 1.456× | 1.245× | 1.602× | 1.363× |

The best measured settings met the 1.25× PSNR target at all four points. Each scene and quality target uses a bracket from a single configuration, selected after measuring several configurations. Subsequent tuning used results from these originally reserved scenes. Replay the individual production settings and validate any universal preset on fresh scenes before quoting its expected advantage.

### 64-pixel motion search

The opt-in search checks coarse candidates between 32 and 64 pixels when an 8×8 or 16×16 block still has high prediction error. It refines the new vector locally before the usual fractional search. The 120-frame moving-caribou benchmark used two references, full-luma motion scoring and an inter dead zone of 90. The three decoders agreed on all output planes. Use `-ExtendedLocalMotion` with `-References 2`, `-SearchBothPartitionReferences`, `-FullResolutionMotionCost` and `-InterDeadZone 90`.

| Quantizer | 32-pixel search, bytes | 64-pixel search, bytes | Bytes saved | YUV PSNR, 32 → 64 | Luma SSIM, 32 → 64 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Q62 | 7,546,296 | 7,142,104 | 5.36% | 43.506 → 43.506 dB | 0.987417 → 0.987444 |
| Q70 | 6,898,592 | 6,514,679 | 5.57% | 42.842 → 42.845 dB | 0.985671 → 0.985736 |
| Q78 | 6,363,874 | 6,011,938 | 5.53% | 42.210 → 42.212 dB | 0.983799 → 0.983885 |
| Q88 | 5,802,939 | 5,475,986 | 5.63% | 41.511 → 41.506 dB | 0.981382 → 0.981471 |

These are direct comparisons at fixed quantizer. The short California excerpt saved 0.10% with a 0.004 dB PSNR increase. Keep the option off for typical encodes until more scenes establish where the larger search pays.

On the first eight moving-caribou frames at Q70, median in-memory Windows x64 NativeAOT encode time across five warmed runs was 14.56 seconds with the 32-pixel search and 16.31 seconds with the 64-pixel search, up 12.0%. The corresponding throughput was 0.55 and 0.49 fps. Median encoding-thread allocations were 404.2 and 405.9 MB. The processes peaked at 218.7 and 206.6 MB of working set respectively.

### Chroma deblocking

The opt-in `--chroma-deblock 12` setting applies the AV1 chroma loop filter before a reconstructed predicted picture can be used as a reference. Each pair below encodes the same 30 frames at the same quantizer, with a luma deblocking level of 12. AV1Sharp, dav1d and libaom matched every output plane. [AV1 specification, section 7.14](https://aomediacodec.github.io/av1-spec/av1-spec.pdf)

| Scene | Bytes, off → on | YUV PSNR, off → on | Luma SSIM, off → on |
| --- | ---: | ---: | ---: |
| Avocets, Q80 | 368,930 → 367,330 | 45.694 → 45.885 dB | 0.989894 → 0.989923 |
| Thermal flyover, Q78 | 398,378 → 396,649 | 44.358 → 44.521 dB | 0.984267 → 0.984250 |

Use `-ChromaDeblockingStrength 12` in the benchmark script. These fixed-quantizer results describe changes to reconstructed quality. The longer sweeps compare bytes at matched quality.

On the full 120-frame clips, the combined low-delay settings with chroma deblocking used 1,518,404 bytes at 46.031 dB on avocets and 1,824,043 bytes at 44.869 dB on the thermal flyover. Those are 12.13% and 7.04% below the earlier eighth-pixel encodes at the same PSNR. This comparison also includes the changes in reference selection, keyframe quantization and CDEF settings.

With chroma CDEF strength 4, the production Windows NativeAOT avocet encode at Q77 used 1,514,582 bytes at 46.070 dB and 0.990165 luma SSIM. Use `-ChromaCdefStrength 4` with the combined settings, luma CDEF `-2`, two references, a keyframe quantizer delta of −12 and an inter dead zone of 90. The three decoders agreed across all 120 displayed pictures.

### Wider fractional search and adaptive coefficient estimates

The wider fine search evaluates a radius of two eighth-pixel steps around the current vector. Adaptive coefficient estimates account for how the luma probabilities change while coding a block. Both are opt-in. Use `-WiderFineMotionSearch` and `-AdaptInterCoefficientRates` in the benchmark script.

With both options and chroma deblocking enabled, the 120-frame California Q72 file used 5,945,144 bytes at 40.578 dB and 0.972031 luma SSIM. The production encode reproduced the trial file byte for byte. All three decoders agreed on its output planes.

On the first eight California frames, with chroma deblocking held at 12, the median of five warmed Windows x64 NativeAOT runs rose from 12.35 to 13.66 seconds when both options were enabled. That is a 10.5% increase, with throughput of 0.65 and 0.59 fps respectively. Median encoding-thread allocations were 418.9 and 417.7 MB per run. The two processes peaked at 224.4 and 231.5 MB of working set.

On Moab, raising the inter dead zone from 90 at Q86 to 100 at Q84 cut the file from 4,052,947 to 3,960,754 bytes, with PSNR moving from 39.405 to 39.398 dB and luma SSIM from 0.975378 to 0.975379. Gradient error rose from 4.671 to 4.690 RMSE and temporal error from 4.139 to 4.149 RMSE. The frame 72 crop retained gravel and shrub detail in both outputs.

### Original eighth-pixel comparison

The original eighth-pixel option saved 3.36–3.56% across the seven reserved clips at matched YUV PSNR. Each row uses the same scene targets and libaom quality brackets as the combined low-delay comparison. The dedicated Moab comparison uses a closer libaom bracket around 40.252 dB.

| Target | Quarter-pixel PSNR size ratio | Eighth-pixel PSNR size ratio | Bytes saved | Quarter-pixel SSIM size ratio | Eighth-pixel SSIM size ratio | Bytes saved |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Q65 | 1.422× | 1.372× | 3.56% | 1.525× | 1.466× | 3.85% |
| Q70 | 1.441× | 1.391× | 3.45% | 1.562× | 1.503× | 3.81% |
| Q75 | 1.474× | 1.423× | 3.40% | 1.615× | 1.556× | 3.65% |
| Q80 | 1.506× | 1.456× | 3.36% | 1.661× | 1.602× | 3.59% |

At the Q70 point, the coastal and Kugururok clips saved 1.19% and 2.92% respectively. The other four scenes increased by 0.03–0.70%. The AV1Sharp option stays explicit because the gain varies by clip.

The direct near-matched encodes below use all 120 frames. Gradient RMSE measures luma edge error. Temporal RMSE measures frame-to-frame changes in the reconstruction error. The inspected frame 72 crop showed similar gravel and shrub detail in the two AV1Sharp outputs.

| Moab encode | Bytes | YUV PSNR (dB) | Luma SSIM | Mean gradient RMSE | Mean temporal RMSE |
| --- | ---: | ---: | ---: | ---: | ---: |
| Quarter-pixel, Q60 | 8,492,278 | 40.319 | 0.979488 | 4.096 | 3.623 |
| Eighth-pixel, Q60 | 7,407,646 | 40.272 | 0.979267 | 4.126 | 3.617 |
| Buffered with both references and full-luma motion scoring, Q80 | 5,369,005 | 40.268 | 0.979957 | 4.191 | 3.774 |
| Same buffered settings with a dead zone of 90, Q77 | 4,990,084 | 40.210 | 0.979813 | 4.238 | 3.804 |
| libaom, CRF 19 | 4,227,006 | 40.223 | 0.981283 | 4.326 | 3.953 |

In the frame 72 crop, the buffered encode retained the visible gravel and shrub texture. Its mean gradient and temporal error were higher than the earlier low-delay encode and lower than the libaom encode at these direct quality points.

The direct buffered Q80 encode spent 1,036,171 bytes on keyframe packets and 4,331,362 on inter packets, including hidden references. At CRF 19 libaom spent 1,188,181 and 3,037,353 bytes respectively. Each file also contains 1,472 bytes of IVF framing.

Use `--eighth-pel 1` and `--overlap-motion 1` in the checks CLI. The corresponding script options are `-EighthPel` and `-OverlapMotion`. Generated fixtures exercise bilinear and switchable interpolation with fine vectors and combine overlapped motion with local warp and split-transform syntax. The managed decoder, dav1d and libaom match all native samples. [AV1 specification, block inter prediction and overlapped motion compensation](https://aomediacodec.github.io/av1-spec/)

Vectorizing the regular eighth-pixel filter kept the output byte-for-byte identical and reduced the median Windows x64 NativeAOT encode time from 15.69 to 14.66 seconds on the eight-frame Moab check. This uses five timed encodes after warm-up with the two builds alternated. In the fixed 120-frame Moab Q60 decode, reusing block and motion grids cut managed allocations from about 1,011,000 to 337,000 bytes per decoded picture.

## Switchable local interpolation

The encoder can choose regular, smooth or sharp interpolation on fractional local-motion blocks. It scores luma prediction error and the AV1 filter symbol cost. Mode `5` keeps the sampled frame decision and enables block-level choices on frames that favour regular interpolation. The measured low-delay runs use one reference and the same wide search, partition trials, coefficient scoring, deblocking, CDEF and keyframe schedule.

On Moab, the sampled switchable mode used 8,955,785 bytes at 40.252 dB, down 5.64% from the fixed-filter trials. At a luma SSIM of 0.977882 it used 8,454,180 bytes, down 7.48%. The matched-PSNR result is 2.095× normal libaom's size. The measured bear-collar, boreholes and Izembek salmon points retained their baseline scores and sizes because the sampled mode kept bilinear interpolation.

The rotation fixture combines filter switching, local warp, two references and a negative chroma quantizer delta. The three decoders matched all YUV samples. Use `--regular-filter 5` in the checks CLI or `-SampledFilter -SwitchableFilter` in the benchmark script. [AV1 specification, sections 5.11.24 and 7.11.3.4](https://aomediacodec.github.io/av1-spec/av1-spec.pdf)

## Directional video keyframes

The opt-in keyframe encoder reuses the AVIF intra predictor and its partition search. It reads planar YUV without an RGB conversion. The video decoder uses the same intra tile reader for both encoder modes. Tiles retain the supported square partitions and reduced transform alphabet.

| 120-frame clip | YUV PSNR target | DC keyframe mode bytes | Directional keyframe mode bytes | Change at matched PSNR | Change at matched luma SSIM |
| --- | ---: | ---: | ---: | ---: | ---: |
| Moab field survey | 40.252 dB | 9,491,293 | 9,369,512 | −1.28% | −0.97% |
| Bear collar camera | 42.890 dB | 5,967,684 | 5,899,998 | −1.13% | −1.02% |
| Boreholes thermal flyover | 44.869 dB | 2,005,461 | 1,926,595 | −3.93% | −3.30% |

These are whole-file sizes, including the predicted pictures that use the reconstructed keyframes. Both modes use one reference, wide local search, sampled interpolation, 32×32 inter partition trials, coefficient scoring, adaptive deblocking and adaptive CDEF. Keyframes stay at 0, 30, 60 and 90. Use `--directional-key 1` in the checks CLI or `-DirectionalKey` in the benchmark script.

## Local warped prediction

The low-delay encoder can fit an affine motion model from neighbouring blocks that use the same reference picture. The decoder derives the fit from the transmitted motion vectors and applies AV1's warped interpolation filter. The encoder tries warp on non-skipped local-motion blocks. It selects it when the luma prediction error drops enough to pay for the motion-mode symbol. The option remains experimental because the result varies by scene. [AV1 specification, sections 7.10.4 and 7.11.3](https://aomediacodec.github.io/av1-spec/av1-spec.pdf)

| 120-frame clip | YUV PSNR target | Translation bytes | Warp bytes | Change at matched PSNR | Change at matched luma SSIM |
| --- | ---: | ---: | ---: | ---: | ---: |
| Moab field survey | 40.252 dB | 9,491,293 | 8,992,877 | −5.25% | −5.74% |
| Bear collar camera | 42.890 dB | 5,967,684 | 6,017,411 | +0.83% | +0.45% |
| Boreholes thermal flyover | 44.869 dB | 2,005,461 | 2,044,415 | +1.94% | +1.37% |

Both settings use one reference, wide local search, 32×32 partition trials, sampled interpolation, coefficient scoring, adaptive deblocking and adaptive CDEF. Each uses the same fixed keyframe positions. At the Moab PSNR target, warp reduced the ratio against normal libaom from 2.221× to 2.104×. The Q55 Moab encode chose warp on 151,444 blocks. The tested reconstruction-and-rate score used more bytes at nearly the same quality on the eight-frame Moab diagnostic.

| Original quality point | Translation vs. libaom at matched PSNR | Warp vs. libaom at matched PSNR | Translation vs. libaom at matched SSIM | Warp vs. libaom at matched SSIM |
| --- | ---: | ---: | ---: | ---: |
| Q65 | 1.493× | 1.473× | 1.606× | 1.577× |
| Q70 | 1.516× | 1.494× | 1.648× | 1.617× |
| Q75 | 1.551× | 1.528× | 1.708× | 1.673× |
| Q80 | 1.589× | 1.564× | 1.760× | 1.724× |

Summed bytes on the seven-scene set fell by 1.30–1.57% at matched PSNR and 1.81–2.09% at matched luma SSIM.

On Moab at Q60, the warp file used 9,069,471 bytes at 40.303 dB. The translation file used 9,616,098 bytes at 40.333 dB. Across frames 65 to 84, mean luma gradient RMSE was 4.104 versus 4.098 sample levels, and mean temporal-change RMSE was 3.629 versus 3.621. The shrubs and rocky texture looked similar in the inspected frame 72 crop.

The rotating-texture fixture encodes partial superblocks and two keyframe intervals with two references and transform splitting enabled. AV1Sharp, dav1d and libaom produced identical YUV planes on the fixture and the measured camera streams. Older AV1Sharp builds require an update to decode these streams. Use `--local-warp 1` in the checks CLI or `-LocalWarp` in the benchmark script.

## Wider local motion search

With `--wide-local-motion 1`, the encoder searches up to 32 pixels from the current block when the initial 8×8 or 16×16 prediction has enough error to justify a wider trial. It searches at two-pixel intervals and refines the best wide candidate at quarter-pixel precision. The decoder applies AV1's spatial predictor clamps at picture edges. [AV1 specification, section 7.10.2.14](https://aomediacodec.github.io/av1-spec/av1-spec.pdf)

| Original quality point | Narrow search vs. libaom at matched PSNR | Wide search vs. libaom at matched PSNR | Narrow search vs. libaom at matched SSIM | Wide search vs. libaom at matched SSIM |
| --- | ---: | ---: | ---: | ---: |
| Q65 | 1.538× | 1.493× | 1.654× | 1.606× |
| Q70 | 1.562× | 1.516× | 1.699× | 1.648× |
| Q75 | 1.601× | 1.551× | 1.763× | 1.708× |
| Q80 | 1.639× | 1.589× | 1.819× | 1.760× |

These are summed bytes on the seven-scene comparison set at the established quality targets. Both encoders use sampled interpolation, 32×32 partition trials, inter coefficient scoring, adaptive deblocking and adaptive CDEF. The wider search saved 2.92–3.10% at matched PSNR and 2.90–3.21% at matched SSIM. On the individual comparison points it saved 11.42% on the caribou collar camera and 6.75% at Izembek. Moab and the California coast grew by 0.07% and 0.10% respectively.

The fresh bear-collar footage saved 10.14% at 42.890 dB and 8.61% at a luma SSIM of 0.981948. At those respective targets it used 1.40× and 1.33× libaom's bytes. This clip starts at 37 seconds in the public-domain USGS video and shows the camera moving over a mudflat. Its prepared I420 hash is in the manifest. [USGS brown bear footage](https://www.usgs.gov/media/videos/arctic-brown-bear-pov-b-roll)

On the full caribou clip at Q70, bytes fell from 8,303,888 to 7,357,893 while PSNR moved from 43.241 to 43.256 dB and luma SSIM from 0.986663 to 0.986761. Mean luma gradient error fell from 1.566 to 1.558 sample levels and temporal change error from 1.685 to 1.681. Grass and fur in the inspected crop looked similar. On the first 30 frames, 38,706 blocks used wide vectors. Estimated luma coefficient bits fell by 1.99 million while estimated motion bits rose by about 250,000.

The first 30 caribou frames at Q70 took a median of 25.71 seconds with the narrow setting and 29.76 seconds with the wider setting across five alternating warmed Release runs. The encoding thread allocated 1,167 MB and 1,211 MB respectively. The wider setting stays opt-in. The regression fixture exercises vectors beyond 16 pixels and matches dav1d and libaom plane by plane. Release, scalar Release and Windows x64 NativeAOT generated the same fixture.

```powershell
ffmpeg -v error -n -ss 37 -i $bearSource -frames:v 120 -vf 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,format=yuv420p' -an "$root/bear-collar.yuv"
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/bear-wide -CameraDirectory $root -SourceManifest scripts/hd-camera-sources.psd1 -Scenes bear-collar -Size 1280x720 -Frames 120 -Quantizers 65,70,75,80,85 -LargeLocalPartitions -SampledFilter -OptimizeInter -DeblockingStrength -1 -CdefStrength -1 -WideLocalMotion -CompareLibaom -Crfs 12,20,28,36,44,52 -StreamChecks
```

## What contributes to the Moab gap

A denser libaom sweep at CRF 16, 20 and 24 brackets the 40.252 dB YUV PSNR target on the 120-frame Moab field survey. Each run uses one thread, CPU-used 8, zero target bitrate and keyframes at 0, 30, 60 and 90. The two configurations in the first two rows differ by `-lag-in-frames 0 -auto-alt-ref 0`. The remaining controls start from that low-delay configuration. [FFmpeg libaom options](https://ffmpeg.org/ffmpeg-codecs.html#libaom_002dav1)

| libaom configuration | Estimated bytes at 40.252 dB | Size vs. libaom low delay | AV1Sharp size vs. this configuration |
| --- | ---: | ---: | ---: |
| Normal | 4,274,215 | 0.640× | 2.221× |
| Low delay | 6,680,719 | 1.000× | 1.421× |
| Low delay with square partitions, reduced transform types and sizes bounded to 8–32 pixels | 6,838,062 | 1.024× | 1.388× |
| Low delay with loop restoration disabled | 6,684,560 | 1.001× | 1.420× |
| Low delay with local warped motion disabled | 7,848,984 | 1.175× | 1.209× |
| Low delay with temporal motion-vector prediction disabled | 6,856,957 | 1.026× | 1.384× |
| Low delay with restricted motion and reference tools | 8,172,930 | 1.223× | 1.161× |

The motion restriction disables global and warped motion, temporal motion-vector prediction, overlapped motion, dual interpolation filters, masked compound prediction and inter-intra compound prediction. Disabling global motion alone had a change below 0.1%. The overlapped-motion, dual-filter and compound controls each gave the same result as the low-delay baseline at the two measured CRFs. These controls can interact through encoder decisions. The normal libaom result remains the storage benchmark. Use `-LibaomOptions` to record extra reference-encoder arguments alongside the existing benchmark metadata and commands.

Additional controls start from normal libaom. Limiting lag to eight pictures raised matched bytes by 28.94%. Limiting it to 16 raised them by 4.28%. Disabling alternate references raised bytes by 34.95%. Disabling distance-weighted, masked and inter-intra compound modes together left the match unchanged. Disabling the tested alternate-reference noise reduction lowered bytes by 2.78%, and disabling temporal dependency modelling lowered them by 3.64%. These results apply to the Moab clip at 40.252 dB.

## Buffered local motion with current coding tools

Buffered single-reference blocks can now use a local vector against either an earlier displayed picture or a hidden future reference. The same coefficient scoring, sampled interpolation, 32×32 partition trials, adaptive deblocking and adaptive CDEF run in both encoders tested here. The hidden picture is filtered before later blocks use it and before it appears in display order.

| 120-frame clip | Target YUV PSNR | Low-delay bytes | Two-picture buffer bytes | Change at matched PSNR | Change at matched luma SSIM |
| --- | ---: | ---: | ---: | ---: | ---: |
| Moab field survey | 40.141 dB | 9,314,576 | 9,473,848 | +1.71% | +1.98% |
| California coastline | 41.063 dB | 7,174,017 | 7,632,484 | +6.39% | +6.46% |
| Kugururok River | 41.643 dB | 6,685,987 | 7,144,346 | +6.86% | +7.05% |
| Anatok Creek | 41.543 dB | 11,014,747 | 11,650,268 | +5.77% | +5.46% |

Four-picture buffering on Moab increased the size by 4.24% at matched PSNR and 4.67% at matched SSIM. A two-picture group can add one input frame of latency, or 33 ms at 30 fps. A four-picture group can add three frames, or 100 ms. The two-picture setting remains experimental.

The buffered fixture preserves keyframe positions and display order across two full intervals and a partial interval. Both reference decoders matched the managed planes. Windows Release, scalar Release and x64 NativeAOT generated the same fixture, and all 138 earlier IVF and AVIF fixtures retained their hashes. The preceding and current builds reached medians of 398 and 395 fps on the fixed 480-frame decode suite across three alternating runs.

## Separate luma transforms inside 32-pixel inter blocks

The `--split-transforms 1` option lets a 32×32 inter block keep its motion vector and use four 16×16 luma DCTs. The trial compares reconstruction error and estimated coefficient bits, then codes the selected AV1 transform tree. Chroma retains a 16×16 transform. Deblocking uses the resulting luma transform edges. The supported split is one level deep. [AV1 specification, section 5.11.17](https://aomediacodec.github.io/av1-spec/av1-spec.pdf)

| 120-frame clip | Target YUV PSNR | Unsplit bytes | Selectable transform bytes | Change at matched PSNR | Change at matched luma SSIM |
| --- | ---: | ---: | ---: | ---: | ---: |
| Drone flood | 44.882 dB | 586,140 | 586,781 | +0.11% | −0.32% |
| Moab field survey | 40.141 dB | 9,314,576 | 9,341,077 | +0.28% | +0.39% |
| Caribou collar camera | 42.851 dB | 7,927,615 | 7,910,261 | −0.22% | −0.16% |
| Ash Meadows avocets | 46.231 dB | 1,846,128 | 1,846,459 | +0.02% | −0.51% |

Both settings use one reference, 32×32 partition trials, sampled interpolation, coefficient scoring, adaptive deblocking and adaptive CDEF. The synthetic detail clip used 196 split transforms at Q75 across 36 frames. In five alternating warmed Release runs on 30 drone frames at Q75, the median encode rose from 8.08 to 9.10 seconds and thread allocations rose from 620 MB to 714 MB. The camera savings were small, so the mode remains experimental.

On avocets at Q75, the encoder split 18,002 transform blocks. Its estimated luma coefficient rate fell by 139,564 bits and partition signalling rose by 65,028 bits. Predicted packets used 1,703,873 bytes, down from 1,713,986 bytes. The table shows the result after matching quality.

A separate change lets the 32×32 forward DCT use the runtime's vector width. On 30 drone frames at Q75, five alternating Windows x64 NativeAOT CLI runs took a median of 10.19 seconds before and 10.02 seconds after the change. Every file had the same hash.

Release, scalar Release and Windows x64 NativeAOT generated the same fixture. AV1Sharp, dav1d and libaom matched on the fixture and the measured files. All 136 earlier IVF and AVIF fixtures retained their hashes.

## Adaptive constrained directional enhancement

The `--cdef -1` option samples luma reconstruction error to select one constrained directional enhancement filter (CDEF) strength per picture. Candidates are 0, 2, 4, 6, 8 and 12. CDEF runs after deblocking and leaves blocks marked as inter skip unfiltered. Both settings below use adaptive deblocking, one reference, 32×32 partition trials, sampled interpolation and rate-based luma coefficients. [AV1 specification, section 7.15](https://aomediacodec.github.io/av1-spec/av1-spec.pdf)

| Original quality point | Deblocking vs. libaom at matched PSNR | With CDEF vs. libaom at matched PSNR | Deblocking vs. libaom at matched SSIM | With CDEF vs. libaom at matched SSIM |
| --- | ---: | ---: | ---: | ---: |
| Q65 | 1.577× | 1.538× | 1.781× | 1.654× |
| Q70 | 1.602× | 1.562× | 1.827× | 1.699× |
| Q75 | 1.643× | 1.601× | 1.901× | 1.763× |
| Q80 | 1.683× | 1.639× | 1.958× | 1.819× |

These are summed bytes on the seven reserved clips at the same per-clip targets as the coefficient comparison. Adaptive CDEF saved 2.48–2.62% at matched PSNR and 6.98–7.26% at matched luma SSIM compared with deblocking alone. Anatok Creek saved a further 1.55% at matched PSNR and 6.69% at matched SSIM, reaching 1.27× and 1.45× libaom respectively. A fixed strength of six increased the Moab file by 9.03% at matched PSNR and 13.29% at matched SSIM. Adaptive CDEF kept the Moab file within 0.1% of the deblocked file at the measured PSNR point near 40 dB.

On the avocet clip, adaptive CDEF at Q77 used 1,806,002 bytes at 46.137 dB. The deblocked Q72 file used 1,931,719 bytes at 46.148 dB. Luma SSIM rose from 0.988662 to 0.990425. Mean luma gradient error fell from 0.679 to 0.668 sample levels, while temporal change error rose from 0.969 to 0.991. The sampled feather outlines remained visible in both encodes. The SSIM-only comparisons can use a substantially lower PSNR point, so these texture checks use the near-matched PSNR pair.

On the same CDEF stream, the 128-bit vector implementation raised median Windows x64 NativeAOT decode throughput from 12.55 to 29.33 fps across three alternating warmed measurements. Managed allocations remained about 858 KB per frame. The scalar implementation handles image edges and platforms without hardware vector support.

The benchmark script accepts `-CdefStrength -1` with `-DeblockingStrength -1`. Reuse the same input hashes and quantizer brackets as the deblocking comparison. With `-StreamChecks`, the script hashes decoded planes and measures quality without storing decoded copies of the input. The AV1Sharp, dav1d and libaom reconstructions matched plane by plane.

## Adaptive in-loop deblocking

The `--deblock -1` option compares luma filter levels 0, 4, 8, 16, 24 and 32 per picture. It minimizes squared luma error with an allowance for the extra frame-header bits. Predictions use the filtered reconstructed pictures. Both encoders in the comparison use one reference, 32×32 partition trials, sampled interpolation and rate-based luma coefficients.

| 120-frame clip | Target YUV PSNR | Unfiltered bytes | Adaptive deblocking bytes | Change at matched PSNR | Change at matched luma SSIM |
| --- | ---: | ---: | ---: | ---: | ---: |
| Drone flood | 44.886 dB | 660,327 | 619,557 | −6.17% | −13.53% |
| Thermal flyover | 44.549 dB | 2,103,734 | 1,993,933 | −5.22% | −14.24% |
| California coastline | 40.922 dB | 7,276,100 | 7,182,420 | −1.29% | −3.12% |
| Kugururok River | 41.443 dB | 6,886,887 | 6,715,260 | −2.49% | −5.63% |
| Moab field survey | 40.141 dB | 9,338,477 | 9,315,515 | −0.25% | −1.19% |
| Izembek salmon | 46.495 dB | 3,253,370 | 3,162,405 | −2.80% | −4.22% |
| Caribou collar camera | 42.815 dB | 8,376,598 | 8,187,518 | −2.26% | −8.63% |
| Ash Meadows avocets | 46.104 dB | 2,111,972 | 1,932,980 | −8.48% | −22.48% |
| Anatok Creek | 41.322 dB | 11,211,396 | 10,972,940 | −2.13% | −6.81% |

| Original quality point | Unfiltered vs. libaom at matched PSNR | Deblocked vs. libaom at matched PSNR | Unfiltered vs. libaom at matched SSIM | Deblocked vs. libaom at matched SSIM |
| --- | ---: | ---: | ---: | ---: |
| Q65 | 1.611× | 1.577× | 1.892× | 1.781× |
| Q70 | 1.642× | 1.602× | 1.955× | 1.827× |
| Q75 | 1.682× | 1.643× | 2.030× | 1.901× |
| Q80 | 1.727× | 1.683× | 2.106× | 1.958× |

The aggregate uses the seven original reserved clips at the same per-clip targets as the coefficient comparison. Across the four points, adaptive deblocking saved 2.14–2.56% at matched PSNR and 5.90–7.01% at matched SSIM. On the freshly reserved Anatok Creek clip, the deblocked file used 1.29× libaom's bytes at matched PSNR and 1.55× at matched SSIM. Both encoders placed keyframes at frames 0, 30, 60 and 90.

On the avocet clip, adaptive Q72 used 1,931,719 bytes at 46.148 dB. The unfiltered Q65 file used 2,111,972 bytes at 46.104 dB. The mean absolute luma gradient error fell from 0.734 to 0.679 sample levels, and the mean frame-to-frame change error fell from 1.025 to 0.969. Mean gradient magnitude moved from 109.0% of the source to 103.8%. A crop at 2.4 seconds showed similar feather outlines with less fine speckling in the out-of-focus background.

The first 30 drone frames at Q75 took a median of 8.14 seconds without deblocking and 9.66 seconds with adaptive deblocking across five alternating warmed Release runs. The encoding thread allocated 643 MB and 665 MB respectively. AV1Sharp, dav1d and libaom matched on the measured streams. Release, scalar Release and Windows x64 NativeAOT generated the same fixture, and all 133 earlier IVF and AVIF fixtures retained their hashes.

The Anatok Creek input is a four-second extract starting at 24 seconds. The USGS marks the footage as public domain. The prepared I420 hash is in the source manifest. Use separate output directories and omit `-DeblockingStrength` for the unfiltered run. [USGS Anatok Creek footage](https://www.usgs.gov/media/videos/rusting-rivers-b-roll-anatok-creek-alaska)

```powershell
ffmpeg -v error -n -ss 24 -i $anatokSource -frames:v 120 -vf 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,format=yuv420p' -an "$root/anatok.yuv"
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/anatok-deblock -CameraDirectory $root -SourceManifest scripts/hd-camera-sources.psd1 -Scenes anatok -Size 1280x720 -Frames 120 -Quantizers 65,70,75,80,85 -LargeLocalPartitions -SampledFilter -OptimizeInter -DeblockingStrength -1 -CompareLibaom -Crfs 12,20,28,36,44,52 -DiscardDecoded
```

## Directional inter transforms

The `--directional-inter 1` option compares the established DCT and identity transforms with ADST–ADST, ADST–DCT and DCT–ADST on coded 8×8 and 16×16 luma blocks. It ranks candidates by luma squared error and estimated coefficient and transform bits. Chroma uses the selected luma transform where AV1 calls for it. The stream uses the expanded inter transform alphabet, and some symbols in that alphabet still fall outside the decoder's supported subset. [AV1 specification, section 5.11.47](https://aomediacodec.github.io/av1-spec/av1-spec.pdf)

| 120-frame clip | Target YUV PSNR | Reduced transforms bytes | Directional transforms bytes | Change at matched PSNR | Change at matched luma SSIM |
| --- | ---: | ---: | ---: | ---: | ---: |
| Drone flood | 44.593 dB | 614,778 | 615,012 | +0.04% | +0.06% |
| Moab field survey | 40.141 dB | 9,338,477 | 9,345,328 | +0.07% | −0.05% |
| Caribou collar camera | 42.815 dB | 8,376,598 | 8,375,221 | −0.02% | +0.06% |
| Ash Meadows avocets | 46.104 dB | 2,111,972 | 2,071,304 | −1.93% | −1.36% |

Both settings use one reference, 32×32 partition trials, sampled interpolation and rate-based luma coefficients. Across the four synthetic scenes, the matched-PSNR change ranged from a 0.24% saving on moving detail to a 0.23% increase on synthetic motion. The camera results leave the mode experimental.

On the first 30 drone frames at Q75, the median of five alternating warmed Release runs rose from 7.42 to 7.68 seconds. Thread allocations rose from 643 MB to 705 MB. All measured streams matched dav1d and libaom plane by plane. Release, scalar Release and Windows x64 NativeAOT generated the same fixture, and all 132 earlier IVF and AVIF fixtures retained their hashes.

## Local motion with two past pictures

With `--references 2` and local motion enabled, the encoder can use either of the two reconstructed pictures for an explicit local vector. The frame maps LAST and LAST2 to their respective slots. The tile codes the chosen reference and derives its vector predictor from spatial neighbours. Partition trials that introduce a 16×16 or 32×32 parent still search the most recent picture. [AV1 specification, sections 5.11.25 and 8.3](https://aomediacodec.github.io/av1-spec/av1-spec.pdf)

| 120-frame clip | Target YUV PSNR | One reference bytes | Two reference bytes | Change at matched PSNR | Change at matched luma SSIM |
| --- | ---: | ---: | ---: | ---: | ---: |
| Drone flood | 44.886 dB | 660,327 | 656,612 | −0.56% | −0.73% |
| Thermal flyover | 44.549 dB | 2,103,734 | 2,106,167 | +0.12% | +0.24% |
| California coastline | 40.922 dB | 7,276,100 | 7,242,093 | −0.47% | −0.64% |
| Kugururok River | 41.443 dB | 6,886,887 | 6,858,897 | −0.41% | −0.47% |
| Moab field survey | 40.141 dB | 9,338,477 | 9,293,819 | −0.48% | −0.55% |
| Izembek salmon | 46.495 dB | 3,253,370 | 3,239,778 | −0.42% | −0.50% |
| Caribou collar camera | 42.815 dB | 8,376,598 | 8,363,664 | −0.15% | −0.24% |
| Ash Meadows avocets | 46.104 dB | 2,111,972 | 2,088,757 | −1.10% | −1.69% |

Both settings use 32×32 partition trials, sampled interpolation and rate-based luma coefficients. Targets come from the single-reference Q70 results, except avocets at Q65 and Moab at the earlier 40.141 dB comparison point. Matched bytes are interpolated within measured brackets for each clip.

| Original quality point | One reference vs. libaom at matched PSNR | Two references vs. libaom at matched PSNR | One reference vs. libaom at matched SSIM | Two references vs. libaom at matched SSIM |
| --- | ---: | ---: | ---: | ---: |
| Q65 | 1.611× | 1.608× | 1.892× | 1.889× |
| Q70 | 1.642× | 1.636× | 1.955× | 1.946× |
| Q75 | 1.682× | 1.675× | 2.030× | 2.020× |
| Q80 | 1.727× | 1.721× | 2.106× | 2.096× |

These are summed bytes on the seven reserved clips at the same per-clip targets as the coefficient comparison. The extra reference saved 0.20–0.38% at matched PSNR and 0.20–0.50% at matched SSIM.

On the 36-frame synthetic sequence that alternates between two pictures, two references with local motion used 39,010 bytes at matched PSNR and 39,357 at matched luma SSIM, compared with 49,376 bytes for two references with global translations. The respective savings were 20.99% and 20.29%. At matched PSNR, the synthetic slow pan saved 3.91% against the single-reference local encoder. Camera footage showed smaller savings.

Five alternating warmed Windows Release runs on the first 30 drone frames at Q75 took a median of 7.15 seconds with one reference and 7.85 seconds with two, about 4.19 and 3.82 frames per second. The encoding thread allocated 642 MB and 659 MB respectively. The second reference retains an additional 1,382,400 bytes of reconstructed I420 samples at 1280×720. The setting remains opt-in.

The generated fixture uses the older picture for local vectors before and after a keyframe boundary. AV1Sharp, dav1d and libaom matched on the fixture and the measured files. Release, scalar Release and Windows x64 NativeAOT generated the same fixture, and all 131 earlier IVF and AVIF fixtures retained their hashes. On the fixed 480-frame suite, the previous and current NativeAOT builds reached medians of 425 and 422 frames per second across three alternating runs.

Add `-References 2` to the benchmark command below to reproduce the two-reference results. Use the same sources and quantizer brackets for both modes.

## Rate-based inter coefficients

The low-delay encoder can estimate the cost of alternate quantized luma levels in 8×8, 16×16 and 32×32 inter DCT blocks. It uses the tile's current coefficient probabilities and includes the inter transform symbol when the last nonzero level changes. The selected levels update the reconstructed reference picture. Keyframe and chroma coding use the established choices. The checks CLI uses `--optimize-inter 1`, and the benchmark script uses `-OptimizeInter`.

| 120-frame clip | Target YUV PSNR | Previous bytes | Optimized bytes | Change at matched PSNR | Change at matched luma SSIM |
| --- | ---: | ---: | ---: | ---: | ---: |
| Drone flood | 44.631 dB | 662,724 | 620,643 | −6.35% | −10.35% |
| Thermal flyover | 43.149 dB | 1,635,259 | 1,622,738 | −0.77% | +1.27% |
| California coastline | 41.307 dB | 7,823,817 | 7,753,176 | −0.90% | −0.63% |
| Kugururok River | 41.493 dB | 7,158,971 | 6,950,210 | −2.92% | −1.72% |
| Moab field survey | 40.141 dB | 9,180,198 | 9,338,477 | +1.72% | +2.21% |
| Izembek salmon | 46.731 dB | 3,474,020 | 3,392,743 | −2.34% | −1.12% |
| Caribou collar camera | 42.942 dB | 8,917,538 | 8,514,296 | −4.52% | −3.41% |
| Ash Meadows avocets | 46.031 dB | 2,166,223 | 2,081,565 | −3.91% | −5.25% |

The previous results use sampled interpolation. The first seven targets carry over from that comparison, and the avocet targets come from the preceding encoder at Q70. Bytes are interpolated within measured brackets. A lower rate penalty saved 2.52% at matched drone SSIM and 1.49% on the thermal flyover. Moab still grew by 1.48% at matched PSNR and 1.67% at matched SSIM with the lower penalty. The measured savings and the scene-to-scene spread make this an opt-in setting.

| Previous quantizer | Previous size vs. libaom at matched PSNR | Optimized size vs. libaom at matched PSNR | Previous size vs. libaom at matched SSIM | Optimized size vs. libaom at matched SSIM |
| --- | ---: | ---: | ---: | ---: |
| Q65 | 1.645× | 1.611× | 1.920× | 1.892× |
| Q70 | 1.664× | 1.642× | 1.969× | 1.955× |
| Q75 | 1.720× | 1.682× | 2.062× | 2.030× |
| Q80 | 1.753× | 1.727× | 2.121× | 2.106× |

The totals cover all seven reserved clips and exclude the earlier drone sequence. Each row uses the previous encoder's measured per-scene targets at that quantizer for both encoders and libaom. Across the four points, optimization saved 1.31–2.24% at matched PSNR and 0.68–1.57% at matched SSIM.

On the five short camera clips, the combined bytes fell 0.10% at the earlier Q70 PSNR and rose 0.31% at matched luma SSIM. The Westernport flood clip saved 3.63% at matched PSNR, while the river clip grew 1.67%.

On the avocet clip, Q65 optimization produced 2,111,972 bytes at 46.104 dB, compared with 2,166,223 bytes and 46.031 dB at the previous Q70 setting. The luma coefficient rate estimate fell by about 105 KB. The encoder optimized 32,021 8×8, 35,363 16×16 and 63,355 32×32 luma DCT blocks in that file. Mean luma gradient error fell from 0.758 to 0.734 sample levels, and mean frame-to-frame change error fell from 1.047 to 1.025. Minimum frame PSNR rose from 45.83 to 45.91 dB. Feather outlines and ripples looked similar in a crop at 2.4 seconds.

On the first 30 drone frames at Q75, the established encoder took 3.94 seconds, compared with 7.49 seconds for coefficient scoring. These are medians of five alternating Windows Release runs after warm-up with in-memory input. Measured thread allocations were 691 MB and 642 MB respectively. The first implementation took 7.81 seconds before caching unchanged coefficient costs and simplifying the position calculations.

The measured files decoded identically with AV1Sharp, dav1d and libaom. Release with SIMD, scalar Release and Windows x64 NativeAOT produced the same new fixture. The 130 earlier IVF and AVIF fixtures retained their hashes. The optimized avocet file at Q65 kept its hash across the rate-model speed changes and when statistics were enabled. The previous and current NativeAOT decoders reached median rates of 423 and 421 fps on the fixed 480-frame suite. The individual runs ranged from 419 to 428 fps.

The independent avocet scene is a four-second extract starting at eight seconds, with moving water, feathers and shallow depth of field. Its prepared I420 hash is in the source manifest. Use separate output directories and omit `-OptimizeInter` for the preceding sampled-filter encoder. [USGS avocet footage](https://www.usgs.gov/media/videos/american-avocets-ash-meadows-national-wildlife-refuge)

```powershell
ffmpeg -v error -n -ss 8 -i $avocetSource -frames:v 120 -vf 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,format=yuv420p' -an "$root/avocets.yuv"
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/avocets-inter-rate -CameraDirectory $root -SourceManifest scripts/hd-camera-sources.psd1 -Scenes avocets -Size 1280x720 -Frames 120 -Quantizers 60,65,70,75,80 -LargeLocalPartitions -SampledFilter -OptimizeInter -CompareLibaom -Crfs 12,20,28,36,44,52 -DiscardDecoded
```

## Choosing interpolation from sampled blocks

The sampled mode searches for a local vector in one block per three-block span on each axis. It evaluates the two predictions at that vector using the quantized residual, estimated coefficient bits and reconstructed error. It uses the lower summed cost to choose one filter for the inter frame. This reuses the established bitstream syntax and encodes the frame once. Use `--regular-filter 3` in the checks CLI or `-SampledFilter` in the benchmark script.

| 120-frame clip | Matched YUV PSNR | Two-encode bytes | Sampled bytes | PSNR-matched size change | SSIM-matched size change |
| --- | ---: | ---: | ---: | ---: | ---: |
| Drone flood | 44.631 dB | 660,954 | 662,724 | +0.27% | −0.21% |
| Thermal flyover | 43.149 dB | 1,635,305 | 1,635,259 | <0.01% | −0.02% |
| California coastline | 41.307 dB | 7,835,632 | 7,823,817 | −0.15% | −0.96% |
| Kugururok River | 41.493 dB | 7,180,993 | 7,158,971 | −0.31% | −1.72% |
| Moab field survey | 40.141 dB | 9,180,198 | 9,180,198 | 0.00% | 0.00% |
| Izembek salmon | 46.731 dB | 3,474,020 | 3,474,020 | 0.00% | 0.00% |
| Caribou collar camera | 42.942 dB | 8,917,538 | 8,917,538 | 0.00% | 0.00% |

The existing targets carry over from the previous filter comparison. The caribou targets come from the two-encode Q70 output. Values between measured points use within-clip interpolation. At Q70, both encoders chose the same filter on all 116 Moab, Izembek and collar-camera inter frames, 114 thermal frames, 103 drone frames, 87 California frames and 93 Kugururok frames. The minimum per-frame PSNR and luma SSIM held or improved on all seven clips at that quantizer.

| Quantizer | Two encodes vs. libaom at matched PSNR | Sampled vs. libaom at matched PSNR | Sampled vs. libaom at matched luma SSIM |
| --- | ---: | ---: | ---: |
| Q65 | 1.622× | 1.618× | 1.868× |
| Q70 | 1.642× | 1.637× | 1.917× |
| Q75 | 1.698× | 1.694× | 2.010× |
| Q80 | 1.731× | 1.727× | 2.068× |

The totals cover the six reserved camera scenes, including the new collar-camera footage. Each ratio divides summed AV1Sharp bytes by summed interpolated libaom bytes at that mode's measured quality. On the same five scenes as the previous comparison, sampled selection ranged from 1.629× to 1.760× at matched PSNR.

On the first 30 drone frames at Q75, the sampled mode took 3.66 seconds versus 6.31 seconds for two encodes and 3.33 seconds for fixed bilinear. These are medians of five alternating Windows Release runs after warm-up, with in-memory input. Sampled selection allocated 0.69 GB per encode versus 1.34 GB for two encodes.

On the separately reserved collar-camera footage, both encodes produced byte-identical files at each of the four quantizers. At Q70 the result used 8,917,538 bytes at 42.942 dB. The observed CLI time was 39.54 seconds for sampled selection and 73.47 seconds for two encodes. The sampled file used 1.59× normal libaom's bytes and 1.45× libaom low-delay bytes at matched PSNR.

On that clip, the arithmetic coder attributed about 8.28 MB of the 8.54 MB in predicted packets to coefficients, about 97%. The four keyframes used 377,035 bytes. The sample-selection statistics pass reproduced the timed file byte for byte.

Prepare the new collar-camera clip from the USGS video starting at 14 seconds. The source manifest verifies the 120-frame I420 input. Use a fresh output directory with `-AdaptiveFilter` to reproduce the two-encode comparison. [USGS caribou footage](https://www.usgs.gov/media/videos/barren-ground-caribou-eating-tussock-cottongrass-flowerheads)

```powershell
ffmpeg -v error -n -ss 14 -i $caribouSource -frames:v 120 -vf 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,format=yuv420p' -an "$root/caribou-motion.yuv"
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/caribou-sampled-filter -CameraDirectory $root -SourceManifest scripts/hd-camera-sources.psd1 -Scenes caribou-motion -Size 1280x720 -Frames 120 -Quantizers 65,70,75,80 -LargeLocalPartitions -SampledFilter -CompareLibaom -Crfs 12,20,28,36,44,52 -DiscardDecoded
```

## Exact repeats in low-delay video

The opt-in `--reuse-repeats 1` mode sends AV1's show-existing header when a source frame is byte-identical to the previous input and its reconstructed inter picture is available to display. The first inter frame after a keyframe still carries its own payload. Reuse preserves the frame count and keyframes at their scheduled positions without buffering future input.

The separate caribou title-card excerpt began at seven seconds and contained 88 consecutive repeats. The encoder reused 83 displayed pictures and retained keyframes at 0, 30, 60 and 90. Reuse saved 4.61% at matched PSNR and 4.73% at matched SSIM against the sampled mode. At equal Q70, the file fell from 676,620 to 645,339 bytes and the observed CLI encode time fell from 7.06 to 3.49 seconds. The four keyframes alone accounted for 372,188 bytes and exceeded the normal libaom file at the matched 46.176 dB target. Prepare this excerpt as `caribou.yuv` and use `-Scenes caribou -ReuseRepeats` to reproduce this path.

The drone input contained 24 consecutive repeats and reused all 24 at Q70. File size fell by 3.19% at matched PSNR and 2.63% at matched luma SSIM. The opt-in mode can also reuse frames produced by the sampled filter option.

The moving caribou excerpt contained 20 consecutive repeats and reused all 20 at Q70. Its file size grew by 0.31% at matched PSNR and 2.44% at matched luma SSIM. At equal Q70, the encoder with reuse displayed identical reconstructions for those repeats. The preceding encoder continued coding residual corrections, so each repeated source frame had a different reconstruction from its predecessor. In a crop at 2.4 seconds, the fur and grass looked similar in both encodes.

The generated repeat fixture verifies display order, keyframe cadence and reconstructed pixels with AV1Sharp, dav1d and libaom. Both new fixtures for sampled selection and exact reuse matched in Release, scalar Release and Windows x64 NativeAOT. The 25 previous IVF fixtures and 103 AVIF fixtures retained their hashes. On the fixed 480-frame suite, the previous and current NativeAOT decoders reached median rates of 429 and 422 fps across three alternating measurements. Individual runs ranged from 421 to 432 fps.

## Regular motion interpolation

The regular filter is available in the low-delay single-reference encoder. It uses quarter-pixel luma motion and eighth-pixel 4:2:0 chroma phases, with the narrower AV1 filter for 4×4 chroma predictions. The decoder applies the same signed rounding and edge extension. The adaptive option encodes two candidates from the same reconstructed reference and chooses between them by byte cost and squared sample error. It writes and retains the selected picture. [AV1 sub-sample interpolation specification](https://aomediacodec.github.io/av1-spec/av1-spec.pdf#page=275)

| 120-frame clip | Target YUV PSNR | Bilinear bytes | Regular bytes | Regular change at matched PSNR | Regular change at matched luma SSIM |
| --- | ---: | ---: | ---: | ---: | ---: |
| Drone flood, 720p | 44.631 dB | 760,842 | 670,205 | −11.91% | −6.11% |
| Thermal borehole flyover, 720p | 43.149 dB | 1,635,259 | 2,424,273 | +48.25% | +70.83% |
| California coastline, 720p | 41.307 dB | 8,102,345 | 7,983,324 | −1.47% | +2.77% |
| Kugururok River, 720p | 41.493 dB | 7,341,379 | 7,423,284 | +1.12% | +8.99% |
| Moab field survey, 720p | 40.141 dB | 12,054,072 | 9,180,198 | −23.84% | −24.75% |
| Izembek salmon, 720p | 46.731 dB | 3,474,020 | 4,037,206 | +16.21% | +17.33% |

Both filter options in the table use the 32×32 partition experiment. The first five quality targets carry over from that comparison. For the new Izembek clip, the targets are the bilinear encoder's Q70 scores. Bytes are interpolated within each clip and mode where needed.

| Clip | Adaptive bytes at matched PSNR | Change vs. bilinear | Size vs. libaom |
| --- | ---: | ---: | ---: |
| Drone flood | 660,954 | −13.13% | 3.77× |
| Thermal borehole flyover | 1,635,305 | <0.01% | 1.94× |
| California coastline | 7,835,632 | −3.29% | 1.48× |
| Kugururok River | 7,180,993 | −2.18% | 1.59× |
| Moab field survey | 9,180,198 | −23.84% | 2.14× |
| Izembek salmon | 3,474,020 | 0.00% | 1.48× |

At Q70 the adaptive choice used regular interpolation on all 116 Moab inter frames and on 88 of 116 drone inter frames. It used bilinear on all 116 Izembek inter frames and on 114 of 116 thermal inter frames. The adaptive Izembek encode was byte-identical to the bilinear file.

| Quantizer | Bilinear vs. libaom at matched PSNR | Adaptive vs. libaom at matched PSNR | Adaptive vs. libaom at matched luma SSIM |
| --- | ---: | ---: | ---: |
| Q65 | 1.790× | 1.634× | 1.872× |
| Q70 | 1.824× | 1.658× | 1.912× |
| Q75 | 1.914× | 1.729× | 2.025× |
| Q80 | 1.966× | 1.765× | 2.103× |

These are ratios of summed bytes over the thermal, California, Kugururok, Moab and Izembek clips. Each libaom estimate uses the measured quality of the managed output in its column. At the specific targets in the first table, adaptive selection saved 10.69% on the drone, 1.51% on California and 24.75% on Moab at matched luma SSIM. Kugururok grew 1.87%, and the thermal clip grew 0.25%.

Reusing the first inter frame's filter choice for each 30-frame group matched the full trial on 116 of 116 Moab and Izembek inter frames, 114 thermal frames, 92 California frames, 88 drone frames and 73 Kugururok frames at Q70. Resulting changes to reference pictures could also affect later filter choices and compression.

On Moab at equal Q70, regular interpolation reduced the predicted-frame packets from 11,189,116 to 8,447,095 bytes. The arithmetic coder attributed about 2.77 MB of savings to luma coefficients. Motion and partition symbols used about 30 KB more. In a crop at 2.4 seconds, small shrubs and individual people remained visible in both encodes. The regular version kept similar ground detail with fewer bytes.

The same Moab comparison reduced mean luma gradient error from 3.078 to 3.049 sample levels and mean frame-to-frame change error from 2.640 to 2.581. The minimum frame PSNR was 40.02 dB in both encodes. These measurements use the actual Q70 outputs.

The first 30 frames of the 720p drone clip took 3.46 seconds with bilinear, 3.56 seconds with SIMD regular interpolation and 6.48 seconds with adaptive selection. These are medians of five alternating in-memory Windows Release runs after warm-up at Q75 with 32×32 coding enabled. Before SIMD, the fixed regular encode took 4.52 seconds. Adaptive selection allocated 1.34 GB per encode versus 0.73 GB for bilinear.

AV1Sharp, dav1d and libaom matched on the measured managed outputs. The generated adaptive fixture selects regular on one inter frame and bilinear on the next. Its encoded bytes matched in NativeAOT, Release with SIMD and scalar Release. All 22 earlier IVF fixtures and 103 AVIF fixtures kept their hashes. On the fixed 480-frame suite, both the previous and current NativeAOT decoder builds reached about 436 fps across three alternating measurements.

```powershell
ffmpeg -v error -n -ss 6 -i $salmonSource -frames:v 120 -vf 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,format=yuv420p' -an "$root/salmon.yuv"
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/salmon-adaptive-filter -CameraDirectory $root -SourceManifest scripts/hd-camera-sources.psd1 -Scenes salmon -Size 1280x720 -Frames 120 -Quantizers 65,70,75,80 -LargeLocalPartitions -AdaptiveFilter -CompareLibaom -Crfs 12,20,28,36,44,52 -DiscardDecoded
```

The Izembek source is in the public domain. Use `-RegularFilter` to reproduce the fixed regular mode and omit both filter switches for the bilinear comparison. Use fresh output directories for each run. [USGS Izembek footage](https://www.usgs.gov/media/videos/spawning-sockeye-salmon-izembek-national-wildlife-refuge-alaska)

## Coded 32-pixel inter blocks

The `--single-local 3` experiment compares a locally predicted 32×32 block with four 16×16 blocks. It also accounts for the estimated cost of splitting a child into 8×8 blocks. This adds 32×32 luma and 16×16 chroma DCT residuals to the low-delay subset. The forward 32×32 video DCT has a managed AVX path and a scalar fallback. The established CLI presets retain their existing block choices.

| 120-frame clip | Target YUV PSNR | Previous bytes | 32×32 mode bytes | Change at matched PSNR | Change at matched SSIM | Size vs. libaom at matched PSNR |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Drone flood, 720p | 44.631 dB | 752,951 | 760,842 | +1.05% | +6.43% | 4.34× |
| Green River aerial, 1080p | 45.240 dB | 1,639,383 | 1,602,887 | −2.23% | +1.76% | 3.77× |
| Thermal borehole flyover, 720p | 43.149 dB | 2,422,221 | 1,635,259 | −32.49% | −27.62% | 1.94× |
| California coastline, 720p | 41.307 dB | 8,309,823 | 8,102,345 | −2.50% | −1.62% | 1.53× |
| Kugururok River, 720p | 41.493 dB | 7,946,523 | 7,341,379 | −7.62% | −13.49% | 1.63× |
| Moab field survey, 720p | 40.141 dB | 12,094,982 | 12,054,072 | −0.34% | −0.59% | 2.81× |

The previous column uses the 16×16 partition experiment. File sizes are interpolated within each clip and encoder. The first five luma SSIM matches use the same targets as the 16×16 comparison. The Moab targets come from the 16×16 Q70 encode. On the drone clip, the near-PSNR pair at Q75 and Q80 dropped 0.00170 luma SSIM on its worst frame by this measure. In that frame's crop, the text remained distinct in both encodes and the 32×32 version showed more mottling in the water.

| Managed quantizer | Thermal, coastal and Kugururok total vs. libaom at matched PSNR | Total with Moab at matched PSNR | Total with Moab at matched SSIM |
| --- | ---: | ---: | ---: |
| Q65 | 1.527× | 1.832× | 2.067× |
| Q70 | 1.541× | 1.873× | 2.163× |
| Q75 | 1.602× | 1.972× | 2.341× |
| Q80 | 1.631× | 2.035× | 2.436× |

These are ratios of summed bytes at the measured quality brackets. With the same three clips, the previous 16×16 mode used 1.726–1.861× the libaom bytes at matched PSNR. The separate Moab result shows how much the aggregate depends on the clips in the benchmark.

In the first 30 frames of the 720p drone clip at Q75, the AVX build took 3.45 seconds with 32×32 decisions, down from 4.10 seconds before the AVX transform. The 16×16 mode took 1.26 seconds. These are medians of five alternating in-memory Windows Release runs after warm-up. Managed allocations per encode were 726 MB with 32×32 decisions and 453 MB with the 16×16 mode.

All three decoders agreed on the trial outputs. The generated 32×32 fixture and its reconstructed planes matched in Release AVX, scalar Release and Windows x64 NativeAOT. The optimized encodes of the 720p drone and thermal flyover kept their hashes, as did 21 earlier IVF fixtures and 103 AVIF fixtures. On the fixed 480-frame suite, the previous and current NativeAOT decoders reached median rates of 421 and 430 fps across three alternating measurements. Individual runs ranged from 415 to 443 fps.

For the newly reserved Moab clip, prepare 120 I420 frames starting at 22 seconds using the USGS field and drone footage. The benchmark checks the input hash. Use a fresh output directory and pass `-LocalPartitions` for the preceding encoder. `-DiscardDecoded` removes temporary raw decoder output after verification. [USGS Moab footage](https://www.usgs.gov/media/videos/b-roll-field-and-drone-remote-sensing-operations-near-moab-utah-may-2025)

```powershell
ffmpeg -v error -n -ss 22 -i $moabSource -frames:v 120 -vf 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,format=yuv420p' -an "$root/moab.yuv"
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/moab-large-local -CameraDirectory $root -SourceManifest scripts/hd-camera-sources.psd1 -Scenes moab -Size 1280x720 -Frames 120 -Quantizers 65,70,75,80 -LargeLocalPartitions -CompareLibaom -Crfs 16,24,32,40,48,54 -DiscardDecoded
```

## Partition decisions after local motion

On 2026-12-13 we added an opt-in comparison for 16×16 blocks rejected by the shared-motion test. It searches a local vector for the whole block and estimates the reconstructed error and the bits for the partition, vector, mode and coefficients. It compares that with four 8×8 blocks, including skip, shared motion and local motion. The estimates use the tile probabilities and neighbours available at the time of the decision.

| 120-frame clip | Target YUV PSNR | Earlier local-motion bytes | Bytes after partition scoring | Savings at matched PSNR | Savings at matched SSIM | Size vs. libaom at matched PSNR |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Drone flood, 720p | 44.631 dB | 761,028 | 752,951 | 1.06% | 0.92% | 4.29× |
| Green River aerial, 1080p | 45.240 dB | 1,680,536 | 1,639,383 | 2.45% | 2.58% | 3.86× |
| Thermal borehole flyover, 720p | 43.149 dB | 2,509,222 | 2,422,221 | 3.47% | 3.27% | 2.88× |
| California coastline, 720p | 41.307 dB | 8,563,339 | 8,309,823 | 2.96% | 2.71% | 1.57× |
| Kugururok River, 720p | 41.493 dB | 8,427,824 | 7,946,523 | 5.71% | 5.71% | 1.76× |

These are within-clip estimates between measured points. The first four PSNR targets match the earlier local-motion comparison. The Kugururok target is the preceding local-motion mode at Q70. The separate luma SSIM targets are 0.981759, 0.981105, 0.979220, 0.974869 and 0.974438 in table order.

The five 30-frame camera clips saved 0.19% in total bytes at matched PSNR and 0.32% at matched SSIM. On the synthetic shapes clip, bytes increased by 1.69% at matched PSNR and 3.48% at matched SSIM.

| Managed quantizer | Thermal, coastal and Kugururok bytes vs. libaom at matched PSNR | Same clips at matched SSIM |
| --- | ---: | ---: |
| Q65 | 1.726× | 2.025× |
| Q70 | 1.734× | 2.024× |
| Q75 | 1.861× | 2.241× |
| Q80 | 1.854× | 2.265× |

Across these clips, the combined size remains above the 1.25× target. The total divides summed AV1Sharp bytes by summed interpolated libaom bytes. At the Kugururok Q70 comparison targets in the first table, the partition mode used 1.76× the libaom bytes at matched PSNR and 2.17× at matched SSIM.

On the drone clip at Q75, the encoder used 13,239 local 16×16 blocks, up from 9,702. Predicted packets used 7,789 fewer bytes, with matching keyframe sizes. The arithmetic coder attributed about 5,628 fewer bytes to motion and reference symbols, 425 to partitions, 705 to skip and 1,044 to coefficients. These category figures are estimates. The statistics pass reproduced the timed encodes byte for byte.

The Q75 drone encode took 5.52 seconds with partition scoring and 5.32 seconds with the preceding local-motion mode. These are medians of five alternating Windows Release runs after warm-up, using the same in-memory source and discarding the output. Reusing the trial transform buffers reduced measured allocations for the partition encode from 2.27 GB to 1.84 GB. The tested camera streams kept their hashes after buffer reuse.

At equal Q70 on Kugururok, the worst frame rose from 41.11 to 41.19 dB, and the lowest luma SSIM rose from 0.971787 to 0.972753. The mean absolute luma gradient error fell from 2.048 to 2.001 sample levels. The corresponding frame-to-frame change error fell from 2.401 to 2.368 sample levels. In a crop at 2.4 seconds, the two encodes rendered the riverbank edge similarly and both softened fine water ripples compared with the source.

AV1Sharp, dav1d and libaom matched on the partition trial outputs. The new generated fixture exercises 16×16 local motion in Release and NativeAOT. Twenty existing IVF fixtures and 103 AVIF fixtures kept their hashes. On the fixed 480-frame suite, the previous and current NativeAOT builds reached 442 and 446 fps respectively across three alternating measurements. Individual runs ranged from 410 to 451 fps.

The Kugururok River clip was reserved for this comparison. Prepare 120 I420 frames starting at 20 seconds. The source manifest verifies the input hash. Use separate output directories and pass `-SingleLocal` for the preceding encoder setting. [USGS Kugururok River B-roll](https://www.usgs.gov/media/videos/rusting-rivers-b-roll-kugururok-river-alaska)

```powershell
ffmpeg -v error -n -ss 20 -i $kugururokSource -frames:v 120 -vf 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,format=yuv420p' -an "$root/kugururok.yuv"
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/kugururok-partitions -CameraDirectory $root -SourceManifest scripts/hd-camera-sources.psd1 -Scenes kugururok -Size 1280x720 -Frames 120 -Quantizers 65,70,75,80 -LocalPartitions -CompareLibaom -Crfs 16,24,32,40,48,54
```

## Single-reference local motion

On 2026-12-13 we added an opt-in low-delay mode that searches quarter-pixel vectors for individual blocks. It signals new vectors as differences from their spatial predictors and can reuse the nearest vector. The encoder weighs estimated syntax and coefficient costs against reconstructed error. A skip trial dropped 4.26 dB on the coastal clip at Q70, so the encoder uses coded residuals for local blocks. [AV1 bitstream specification](https://aomediacodec.github.io/av1-spec/av1-spec.pdf)

| 120-frame clip | Target YUV PSNR | Previous low-delay bytes | Single-reference local bytes | Savings | Normal libaom bytes | Size vs libaom |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Drone flood, 720p | 44.631 dB | 825,541 | 761,028 | 7.81% | 175,411 | 4.34× |
| Green River aerial, 1080p | 45.240 dB | 1,857,523 | 1,680,536 | 9.53% | 424,684 | 3.96× |
| Thermal borehole flyover, 720p | 43.149 dB | 2,608,797 | 2,509,222 | 3.82% | 841,525 | 2.98× |
| California coastline, 720p | 41.307 dB | 9,224,829 | 8,563,339 | 7.17% | 5,295,813 | 1.62× |

The four targets follow the earlier low-delay comparison points. Managed local bytes are interpolated between Q75 and Q80 for the drone, Q80 and Q85 for Green River, and Q70 and Q75 for the two reserved clips. Normal libaom estimates use the adjacent measured CRFs. At matched luma SSIM on the reserved clips, local motion saved 4.02% on the flyover and 7.18% on the coastline against the managed low-delay preset. It used 3.50× and 1.80× libaom's bytes, respectively.

| Managed quantizer | Thermal size vs libaom at matched PSNR / SSIM | Coastal size vs libaom at matched PSNR / SSIM | Two-clip total at matched PSNR / SSIM |
| --- | ---: | ---: | ---: |
| Q65 | 2.95× / 3.45× | 1.58× / 1.76× | 1.77× / 1.98× |
| Q70 | 2.97× / 3.46× | 1.62× / 1.79× | 1.80× / 2.02× |
| Q75 | 3.14× / 3.76× | 1.71× / 2.01× | 1.91× / 2.25× |
| Q80 | 3.22× / 3.99× | 1.73× / 2.05× | 1.93× / 2.30× |

The two-clip total divides summed AV1Sharp bytes by summed interpolated libaom bytes. The target is 1.25× at matched PSNR. On the five 30-frame clips, local motion saved 0.88% in total bytes at the earlier Q70 PSNR and 0.83% at matched luma SSIM. Most of the short-clip savings came from the Westernport flood clip.

The drone Q75 encode used 26,494 local blocks and an estimated 13,543 bytes for motion vector differences. The coastal Q70 encode used 326,621 local blocks and an estimated 163,021 bytes for those differences. These estimates omit reference and motion mode symbols. The decoder tests pass on Windows x64 Release and NativeAOT. All 19 previous IVF fixtures kept their hashes, and the new local motion fixture matched between builds.

On the 720p drone clip at Q70, Windows x64 NativeAOT took 6.47 seconds with local motion and 5.45 seconds with the established encoder, a 19% increase. These are medians of five alternating CLI runs after warm-up, including file I/O.

On the fixed 480-frame suite of existing streams, the updated decoder reached 431 fps against 449 fps for the preceding build. These are medians of three alternating NativeAOT measurements. Each measurement uses the per-clip median of five in-memory runs after warm-up.

The coastal footage was reserved before this experiment. Prepare 120 I420 frames starting at six seconds. The source manifest checks the prepared clip's SHA-256. The raw clips and encoded outputs belong under the ignored `artifacts` directory. [USGS California coastal surveys aerial footage](https://www.usgs.gov/media/videos/california-coastal-surveys-b-roll-aerial-footage)

```powershell
ffmpeg -v error -n -ss 6 -i $coastalSource -frames:v 120 -vf 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,format=yuv420p' -an "$root/california.yuv"
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/coastal-local -CameraDirectory $root -SourceManifest scripts/hd-camera-sources.psd1 -Scenes california -Size 1280x720 -Frames 120 -Quantizers 65,70,75,80 -SingleLocal -CompareLibaom -Crfs 18,26,34,42,50
```

Omit `-SingleLocal` and use a fresh output directory for the established low-delay AV1Sharp preset. Both managed settings use one frame of reference history and a 30-frame keyframe interval. The benchmark decodes managed output with AV1Sharp, dav1d and libaom and compares all three plane hashes.

## Per-block motion vectors

On 2026-12-13 we added local compound motion to the experimental buffered encoder. It builds the spatial motion stack from already decoded blocks, reuses a nearest vector when possible and codes quarter-pixel vector differences when needed. The encoder scores vector and mode symbols alongside residuals and distortion. The decoder uses the same reference positions and bilinear precision as the encoder. Generated fixtures and camera tests agreed with dav1d and libaom on the decoded planes. [AV1 bitstream specification](https://aomediacodec.github.io/av1-spec/av1-spec.pdf)

| 120-frame clip | Previous best buffered bytes | Buffered local-vector bytes | Savings vs previous buffered | Size vs low delay | Size vs normal libaom |
| --- | ---: | ---: | ---: | ---: | ---: |
| Drone flood, 720p | 875,249 | 848,414 | 3.07% | 1.028× | 4.84× |
| Green River aerial, 1080p | 1,978,191 | 1,831,281 | 7.43% | 0.986× | 4.31× |
| Thermal borehole flyover, 640×512 source prepared at 720p | 2,648,961 | 2,633,139 | 0.60% | 1.009× | 3.13× |

Each number is at that clip's prior low-delay Q70 YUV PSNR. Buffered sizes interpolate between measured settings. The held-out flyover was reserved from the local-motion tuning. Its previous buffered column uses the shared fractional-vector mode. At matched luma SSIM on that clip, local motion used 0.95% fewer bytes than the shared vectors and 3.34% more bytes than AV1Sharp low delay. The larger gain on Green River did not carry over to the independent clip.

The local trial with two-picture groups used 2,944 blocks that signalled local vectors on the 720p Q75 encode and 10,319 on the 1080p Q80 encode. Changes in the arithmetic coder's range attribute an estimated 2,557 and 10,554 bytes to the vector symbols, respectively. That excludes the reference, mode and predictor-selection symbols. The frame report lists those blocks and vector costs separately. Four- and eight-picture groups used more bytes than two-picture groups on the 720p clip at comparable PSNR. Four-picture groups also used more bytes on Green River. On the thermal clip, the low-delay libaom comparison puts the local encode at 1.80× at matched PSNR.

In three alternating Windows Release CLI runs after warm-up, caching the fixed reference samples during local search reduced the 720p Q75 median encode time from 6.16 to 6.09 seconds with byte-identical output. Local motion stays opt-in. The stream and packet APIs keep the established syntax by default.

Use `-BufferedGroup 2 -CompoundResidual 4` to reproduce the local-motion runs. The prior shared fractional mode uses `-CompoundResidual 3`. The held-out source is public-domain USGS footage. Prepare 120 frames starting at five seconds using the same conversion as the other HD clips. [Thermal borehole flyover](https://www.usgs.gov/media/videos/thermal-borehole-flyover)

```powershell
ffmpeg -v error -n -ss 5 -i "$media/media/video/IR_Boreholes_01.mp4" -frames:v 120 -vf 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,format=yuv420p' -an "$root/boreholes.yuv"
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/local-heldout -CameraDirectory $root -SourceManifest scripts/hd-camera-sources.psd1 -Scenes boreholes -Size 1280x720 -Frames 120 -Quantizers 65,70,75,80 -BufferedGroup 2 -CompoundResidual 4
```

## Compound prediction with coded residuals

On 2026-12-13 we added the explicit AV1 compound reference and global motion mode symbols to the buffered subset. A compound block can use a stationary or translated average and correct it with coded coefficients. Fractional bilinear prediction retains four fractional bits for each reference until the final average. A fixture with translated predictions on both axes verifies the border samples and the rounding against dav1d and libaom.

| 120-frame clip | Compound skip at matched PSNR | Best compound residual trial at same PSNR | Savings | Size vs normal libaom |
| --- | ---: | ---: | ---: | ---: |
| 720p drone footage | 883,938 B | 875,249 B | 0.98% | 4.99× |
| 1080p aerial footage | 1,999,394 B | 1,978,191 B | 1.06% | 4.66× |

The target for each row is the original HD Q70 PSNR. The 720p result used fractional translations with rate-based selection. The 1080p result used rate-based selection with a stationary compound prediction. On the five short camera clips, stationary rate-based selection saved 3.93% against buffered compound skip at the low-delay Q70 PSNR values. Its estimated total was 1,318,506 bytes, a saving of 0.13% against low delay. On the 720p clip at Q70, three alternating CLI runs after warm-up had median times of 5.32 seconds for compound skip and 5.66 seconds for fractional compound with rate-based selection.

The HD inter packets still dominate the excess. At the matched 720p point they used an estimated 717,917 bytes against libaom's 54,273. On the 1080p aerial footage they used about 1,750,641 against 211,563. Keyframes were within 36,200 bytes of libaom on both clips. This puts the next experiment on local prediction and residual rate rather than keyframe coding.

Use `-BufferedGroup 2 -CompoundResidual 1` in the benchmark script for the prediction-error gate. Use `2` for rate-based selection with a stationary average or `3` to also try the fractional average. The frame report distinguishes skip, residual and translated residual blocks. The 720p Q75 fractional trial used 7,318 compound residual blocks, of which 6,096 used translations. These tools are opt-in. The established low-delay and buffered encoders keep their previous syntax by default.

## Compound prediction with AV1 skip mode

On 2026-12-13 we added an experimental buffered path for zero-motion compound skip. The two references bracket the display order, and the block reconstructs as their average with no residual. The tile reserves segment 7 for these blocks and signals a zero quantizer adjustment so AV1 keeps that segment active. Other blocks use the shared single-reference translations. The encoder and decoder check the neighbouring blocks before using the zero-vector average, since AV1 can inherit a nonzero vector from a single-reference neighbour. [AV1 bitstream specification](https://aomediacodec.github.io/av1-spec/av1-spec.pdf)

| Clip | Buffered single-reference bytes | Buffered compound skip bytes at matched PSNR | Savings | Compound blocks in a bracketing encode |
| --- | ---: | ---: | ---: | ---: |
| 720p drone footage | 884,840 | 883,938 | 0.10% | 22 |
| 1080p aerial footage | 2,031,024 | 1,999,394 | 1.56% | 935 |
| Synthetic brightness ramp, 416×256 | 143,312 | 142,274 | 0.72% | 1,972 |

These are estimated bytes at the previous low-delay Q70 PSNR using each mode's measured quality brackets. The 720p and 1080p results still use 7.07% and 7.64% more bytes than low-delay AV1Sharp at that quality. Relaxing the skip threshold slightly increased distortion gains at the same quantizer and changed matched bytes by less than 0.1% on both HD clips. The tested compound path pays for its new segmentation and frame headers even on frames with few eligible blocks.

AV1Sharp, dav1d and libaom matched on the generated mixed-reference fixture, the five short camera clips and the HD sweeps. The regression checks exercise order hints across the eight-bit wrap, an interrupted temporal unit and a long repeat followed by motion. The existing buffered and low-delay APIs keep their earlier syntax by default.

Pass `-BufferedGroup 2 -CompoundSkip` to the video benchmark to reproduce the experiment. Use the checks CLI to count the compound skip blocks in a resulting file.

```powershell
& $cli --inspect-compound artifacts/compound-palette1080/green-80-1.ivf
```

## Buffered forward reference experiment

On 2026-12-13 we added an opt-in IVF encoder that can send a hidden future reference, predict intervening pictures from it and display it later. The same decoder also handles repeat displays of an encoded inter picture. Two-picture groups add up to one frame of input buffering, or 33 ms at 30 fps. The low-delay API remains the default.

| 120-frame clip | Low-delay AV1Sharp at target PSNR | Buffered two-picture group, estimated at same PSNR | Size change |
| --- | ---: | ---: | ---: |
| 720p drone footage | 825,541 B | 884,840 B | +7.18% |
| 1080p aerial footage | 1,857,523 B | 2,031,024 B | +9.34% |
| 720p repeated test pattern | 180,544 B | 158,516 B | −12.20% |

The moving-clip targets are the previous Q70 PSNR values in the HD baseline. The table interpolates each encoder within its measured brackets. Reversing the leading past translations to search the future reference improved the drone result over the initial two-picture trial. Four- and eight-picture groups did worse on the drone clip. A thresholded temporal average increased matched bytes on both HD scenes. A finer quantizer on hidden pictures moved the aerial estimate to 1,983,240 bytes, still 6.77% above low delay. Neither tuning experiment enters the encoder.

The repeated pattern shares encoded pictures across exact input duplicates. At Q70, buffered output used 156,976 instead of 180,544 bytes, and PSNR fell from 48.874 to 48.738 dB. The matched estimate uses Q67 and Q69. The still pattern is a single generated scene.

One Windows x64 NativeAOT process sample on the 720p drone clip at Q70 measured about 153 MiB peak working set and 5.57 seconds for low delay, against 152 MiB and 5.66 seconds for buffered encoding. Those are single CLI runs including disk access.

Managed, dav1d and libaom decoders agreed on the buffered results. Tests cover display order, multiple keyframes, partial groups, repeat displays and a truncated packet followed by a retry. The four buffered IVF regression files matched between Release and NativeAOT. The nine existing low-delay IVF files retained their hashes.

Use the prepared clips below and a fresh output directory for each setting. Add `-BufferedGroup 2` to the video benchmark to test this encoder path.

### Local motion and two-reference prediction

We sampled 3,390 blocks from the 720p drone clip and 7,620 from the 1080p aerial clip using decoded Q70 pictures one frame before and after each sample. The study compared the existing shared past translations with local half-pixel searches and a simple average of past and future predictions. It evaluated each residual with 8×8 luma and 4×4 chroma transforms. The estimate uses static coefficient probabilities and assumed signalling costs of 4 bits for the shared translation, 16 for a local vector and 32 for two vectors. Neither actual AV1 signalling cost nor skip and partition interactions are included in these estimates.

| Candidate selection | 720p estimated bit savings | 1080p estimated bit savings |
| --- | ---: | ---: |
| Shared past prediction or local past prediction | 1.24% | 1.89% |
| Shared or local past, local future, or averaged prediction | 4.85% | 4.22% |

The second selector changed 140 and 423 blocks respectively. Reconstructed sample error fell by 1.20% and 1.55%. Using the average on every block cut prediction error but spent far more bits under the assumed costs. The selective result gives a reason to prototype compound syntax alongside efficient vector prediction. It estimates a coding opportunity on sampled blocks, with no measured file-size result.

```powershell
& $cli --motion-study "$root/drone720.yuv" $decoded720 1280x720 70
& $cli --motion-study "$root/green.yuv" $decoded1080 1920x1080 70
```

## Fractional search on mostly stationary shots

On 2026-12-13 we changed the encoder to search fractional motion on mostly stationary frames when it measures some motion. It still uses the coarse search on clean pans and frames with no measured motion. The previous fractional search left both reserved aerial shots unchanged. This change reduced video size without adding bitstream syntax.

| 120-frame clip | Previous Q70 bytes | New bytes at previous PSNR, estimated | Savings | New size vs libaom |
| --- | ---: | ---: | ---: | ---: |
| Drone flood, 720p | 1,190,201 | 825,541 | 30.64% | 4.71× |
| Green River aerial, 1080p | 3,048,442 | 1,857,523 | 39.07% | 4.37× |
| Two cuts, 1080p | 3,038,532 | 1,876,327 | 38.25% | 4.50× |

We bracketed the old Q70 PSNR using new encodes at Q75, Q80 and Q85. At unchanged Q70, the 720p file went from 1,190,201 to 890,928 bytes and gained 0.362 dB. The 1080p Green River clip went from 3,048,442 to 2,168,598 bytes and gained 0.657 dB. The five 416×256 Q70 outputs kept the sizes and quality reported in the preceding motion experiment below. Independent decoders matched AV1Sharp on the new outputs. The two-cut sequence uses the same footage as the individual shots.

The new matched-PSNR estimates are **1.27×** libaom low-delay size on the drone clip and **1.17×** on Green River. The estimated low-delay sizes were 649,026 and 1,587,098 bytes. FFmpeg's `trace_headers` reported 52 hidden frames in each normal libaom control examined. It reported 52 and 48 show-existing-frame headers on the drone and Green River clips respectively. The corresponding low-delay controls had zero of each. These comparisons measure the combined effect of libaom's temporal decisions.

## Half-pixel motion refinement on 2026-12-13

The encoder now evaluates half-pixel offsets around the two strongest coarse translations in frames that already use fractional search. The final set still fits the seven frame-wide choices, within the previous translation bounds. The encoder continues to use the fast coarse search for clean pans and mostly stationary frames.

| Short camera clip | Previous Q70 bytes | New Q70 bytes | New bytes at previous PSNR, estimated |
| --- | ---: | ---: | ---: |
| Lava | 710,302 | 668,775 | 666,812 |
| Summit | 296,442 | 296,659 | 296,955 |
| Westernport flood | 185,161 | 170,697 | 168,988 |
| Gibbon River | 142,603 | 142,467 | 142,417 |
| Steamboat Geyser | 41,753 | 41,687 | 41,665 |
| Total | 1,376,261 | 1,320,285 | 1,316,837 |

The matched-PSNR estimate is **4.32% smaller**, moving the short-camera ratio from 1.67× to **1.60×** against the same libaom baseline. Flood and lava account for the savings. At Q70, PSNR rose by 0.066 dB on flood and 0.031 dB on lava. On summit it fell by 0.007 dB. The estimate interpolates the new encoder's measurements at Q69, 70 and 71 to each previous Q70 score.

Five alternating Windows x64 NativeAOT CLI runs after warm-up increased the sum of per-scene median encode times from 2.21 to 2.25 seconds (+1.84%). The reserved aerial shots at 720p and 1080p stayed byte-identical at Q70. Six of seven synthetic Q70 files stayed byte-identical. The cut test grew by 78 bytes and lost 0.014 dB. Both independent decoders reconstructed the same planes as AV1Sharp.

On flood, mean luma gradient error fell from 3.550 to 3.499 RMSE and mean frame-to-frame error fell from 2.099 to 2.042. The four other camera clips changed by at most 0.008 RMSE on either measure. Spot checks of three frames each on flood and lava found similar edges and texture. Stills cannot show flicker. The `--video-detail <source.yuv> <decoded.yuv> 416x256` command reports gradient RMSE and how much the reconstruction error changes between successive frames.

## Paired libaom baseline on 2026-12-13

At Q70, AV1Sharp used **1.67×** libaom's bytes on five 30-frame USGS clips and **1.64×** on four 120-frame clips at matched YUV PSNR. Against libaom with lookahead disabled, the ratio on the short clips was **1.40×**. Both encoders used the same I420 samples. The managed build used one reference. FFmpeg used one thread, CPU-used 8, zero target bitrate, constant quality and a 30-frame keyframe interval. The recorded commands and versions are in `runs.csv` and `benchmark.json`. Use the default libaom comparison for storage and the low-delay comparison to estimate the benefit of temporal tools.

| AV1Sharp quantizer | Short camera, PSNR | Short camera, SSIM | 120-frame camera, PSNR | 120-frame camera, SSIM | Short camera low delay, PSNR |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 40 | 2.00× (4/5) | 1.59× | 1.95× (3/4) | 1.56× | 1.32× |
| 55 | 1.60× | 1.68× | 1.56× | 1.62× | 1.37× |
| 70 | 1.67× | 1.76× | 1.64× | 1.72× | 1.40× |
| 90 | 1.80× (4/5) | 1.89× | 1.78× | 1.86× | 1.45× |

Each ratio divides the summed measured AV1Sharp bytes by the summed libaom bytes interpolated within each scene. Coverage in parentheses gives the count where sampled CRFs bracketed the target. An unbracketed scene is excluded from that cell. Ratios with different coverage should be compared scene by scene. The repeated Q55 synthetic motion trial reproduced both encoders' hashes and measured sizes and quality. That trial measured 74,298 bytes for AV1Sharp and an estimated 32,733 for libaom at 47.722 dB (2.27×).

| Short camera clip, Q70 | AV1Sharp IVF bytes | Estimated libaom at matched PSNR | Size ratio | Excess inter-frame bytes |
| --- | ---: | ---: | ---: | ---: |
| Lava | 710,302 | 552,747 | 1.29× | 163,987 |
| Summit | 296,442 | 113,437 | 2.61× | 190,819 |
| Westernport flood | 185,161 | 64,757 | 2.86× | 128,047 |
| Gibbon River | 142,603 | 70,757 | 2.02× | 86,418 |
| Steamboat Geyser | 41,753 | 23,064 | 1.81× | 16,854 |

The five matches use the same keyframe positions and IVF overhead. At matched PSNR, AV1Sharp spent roughly 35 KB fewer bytes on keyframes and 586 KB more on predicted frames. Its luma and chroma coefficient syntax, including the transform type where present, used 85–98% of inter-frame tile bytes across the scenes. Partition, reference selection and skip account for most of the rest. The counters estimate costs from the range coder interval at each syntax boundary. Packet and tile lengths are measured. The difference between the estimates and the actual tile lengths was under 22 bytes per 29-frame inter sequence. Instrumented encodes matched the NativeAOT baseline hashes in all five scenes.

Those counts show the cost of the residual. They cannot tell how much a better predictor would remove. Compare a wider prediction shortlist against a residual rate-distortion experiment before choosing which to develop. Focus on summit and flood as well as lava. A second reference with the current motion selection at Q70 saved 0.83% on lava, left summit unchanged and produced slightly larger files on flood, river and geyser at essentially the same PSNR.

### Reproduce the baseline

Use the prepared clips below and the 120-frame sources from the earlier video experiments. Use fresh output directories. Add `-LowDelay` for the low-delay comparison and `-Runs 5` for warmed timing. With a build of the current checks project, `-CollectStatistics` runs an extra untimed managed encode and verifies its hash against the measured encode. The script saves per-frame PSNR and SSIM alongside the packet breakdown. `matched.csv` includes the bracketing CRFs and flags differences in keyframe positions.

```powershell
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/paired-camera -CameraDirectory artifacts/camera -Size 416x256 -Scenes lava,summit,flood,river,geyser -CompareLibaom -CollectStatistics
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/paired-long -CameraDirectory artifacts/camera -Size 416x256 -Frames 120 -Scenes lava120,summit120,flood120,river120 -CompareLibaom
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/paired-synthetic -Scenes motion,still,pan,detail,cut,rotate,shapes -CompareLibaom
```

### Reserved HD footage

USGS marks both the aerial and drone source videos as public domain. Each source contributes a 120-frame excerpt starting at five seconds. The aerial excerpt stays at 1080p. The drone excerpt is also scaled to 720p. The cut test switches sources at frames 40 and 80. It reuses the scenes and is reported separately. [Green River aerial footage](https://www.usgs.gov/media/videos/aerial-footage-green-river-ouray-national-wildlife-refuge) · [Drone flood footage](https://www.usgs.gov/media/videos/testing-new-drone-technology-measure-floodwaters)

```powershell
$root = 'artifacts/hd-camera'
New-Item -ItemType Directory $root
$media = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public'
$filter = 'fps=30,scale=1920:1080:force_original_aspect_ratio=increase:flags=lanczos,crop=1920:1080,format=yuv420p'
ffmpeg -v error -n -ss 5 -i "$media/media/video/P0750075_-_Trim2.mp4" -frames:v 120 -vf $filter -an "$root/green.yuv"
ffmpeg -v error -n -ss 5 -i "$media/atoms/video/Drone.MO.3.2019.mp4" -frames:v 120 -vf $filter -an "$root/drone.yuv"
$raw = @('-f','rawvideo','-s','1920x1080','-framerate',30,'-pix_fmt','yuv420p')
ffmpeg -v error -n @raw -i "$root/drone.yuv" -vf 'scale=1280:720:flags=lanczos' -frames:v 120 -f rawvideo "$root/drone720.yuv"
$cuts = '[0:v]split=2[a][c];[a]trim=end_frame=40,setpts=PTS-STARTPTS[x];[1:v]trim=start_frame=40:end_frame=80,setpts=PTS-STARTPTS[y];[c]trim=start_frame=80:end_frame=120,setpts=PTS-STARTPTS[z];[x][y][z]concat=n=3:v=1:a=0'
ffmpeg -v error -n @raw -i "$root/green.yuv" @raw -i "$root/drone.yuv" -filter_complex $cuts -frames:v 120 -f rawvideo "$root/hdcuts.yuv"
$hd = @{ Encoder=$cli; CameraDirectory=$root; SourceManifest='scripts/hd-camera-sources.psd1'; Frames=120; CompareLibaom=$true; Crfs=@(8,14,20,26,32,38,44,50,56,63) }
./scripts/benchmark-video.ps1 @hd -Output artifacts/paired-720 -Scenes drone720 -Size 1280x720
./scripts/benchmark-video.ps1 @hd -Output artifacts/paired-1080 -Scenes green -Size 1920x1080
./scripts/benchmark-video.ps1 @hd -Output artifacts/paired-hdcuts -Scenes hdcuts -Size 1920x1080 -Quantizers 70
```

The script checks the prepared I420 hashes against `scripts/hd-camera-sources.psd1`. The inputs and outputs stay in ignored directories. The two independent shots broaden the tests beyond 416×256, but both are aerial clips.

| 120-frame clip at Q70 | AV1Sharp bytes | Estimated libaom bytes at matched PSNR | PSNR size ratio | SSIM size ratio |
| --- | ---: | ---: | ---: | ---: |
| Drone flood, 720p | 1,190,201 | 175,411 | 6.79× | 9.40× |
| Green River aerial, 1080p | 3,048,442 | 424,684 | 7.18× | 11.31× |
| Two cuts, 1080p | 3,038,532 | 417,122 | 7.28× | 11.39× |

These are matches against normal libaom. All the bracketing runs used the same keyframe positions. The 720p camera clip already skips 80% of inter blocks. Of its inter tile bytes, approximately 87% go to coefficient syntax and 10% go to segment selection. This points to better residual prediction and coding even when skip is common.

A prototype allowed 32×32 stationary skip blocks. At unchanged Q70 it saved 25.78% on the 720p drone clip and lost 0.974 dB. At matched PSNR it saved an estimated 5.29%. Halving the merge error budget improved that estimate to 15.07% (1,010,788 versus 1,190,201 bytes). The stricter trial increased estimated bytes by 12.23% on the 1080p Green River clip at matched PSNR, with little change on the short clips. Keep the existing block choices until the merge decision can identify the scenes that benefit.

## Tenth pass on 2026-12-13

The managed streaming decoder reached **450.1 fps** across the same 480 USGS frames. The original ninth-pass baseline executable reached 201.4 fps in the paired rerun. That clears the 2× goal at **2.24×** overall. The previous improved decoder measured 378.3 fps in the ninth pass. The 2.24× figure includes both rounds of work.

| Fixed Q70 input | Original baseline fps | Tenth pass fps | Managed bytes allocated per frame, tenth pass |
| --- | ---: | ---: | ---: |
| Lava | 126.01 | 271.92 | 103,135 |
| Summit | 187.39 | 416.60 | 89,094 |
| Westernport flood | 308.74 | 700.73 | 84,461 |
| Gibbon River | 298.21 | 724.03 | 83,332 |

We repeated the ninth-pass Windows x64 NativeAOT benchmark three times, alternating executable order. Each table entry is the median of three five-run medians after warm-up. Dividing 480 frames by the sum of the four median durations gives the combined rate. Individual paired runs yielded 2.08×, 2.25× and 2.24×. The tenth-pass rate ranged from 398 to 461 fps. Peak working sets ranged from 29 to 35 MiB. In a separate five-run test, the short synthetic motion clips reached 183 fps at 720p and 67 fps at 1080p.

Temporary instrumentation in a Release build measured about 195 ms reading coefficient magnitudes and 67 ms reading signs for the 120-frame lava file. A separate replay of the neighbour lookups took about 33 ms. The magnitude timing already includes those lookups. We removed the instrumentation before benchmarking.

The decoder now stores the capped magnitudes used by neighbouring coefficients once per block. For scan lengths up to 64, a bit mask identifies the nonzero positions that need signs. Longer scans use the full array. The encoder and decoder also track whether a neighbouring block has any coefficients and the sign of its DC level, avoiding another scan of the block.

All 29 fixed streams reproduced the previous pixels and matched FFmpeg's dav1d and libaom. Release, Windows x64 NativeAOT and scalar checks passed all 64 regression frames. The nine IVF fixtures and 103 AVIF fixtures remained byte-identical. New coefficient tests cover scan lengths of 63, 64 and 65 and extended magnitudes of both signs.

## Ninth pass on 2026-12-13

Streaming decode rose from 201.3 to 378.3 fps across the same 480 USGS frames. The 1.88× speedup fell short of the 2× target. Managed bytes allocated per frame fell by 97.1% across those clips. Peak working set rose slightly on three of the four camera clips.

| Fixed Q70 input | Frames | fps before / after | Allocated bytes per frame before / after | Peak working set before / after (MiB) |
| --- | ---: | ---: | ---: | ---: |
| Lava | 120 | 126.41 / 225.35 | 3,640,292 / 103,135 | 39.7 / 33.8 |
| Summit | 120 | 183.84 / 354.85 | 3,128,823 / 89,094 | 28.4 / 30.2 |
| Westernport flood | 120 | 316.72 / 614.15 | 2,685,387 / 84,461 | 27.7 / 29.2 |
| Gibbon River | 120 | 297.02 / 591.75 | 3,103,809 / 83,332 | 27.0 / 29.2 |
| Synthetic still, 320×240 | 30 | 1,833.42 / 6,875.53 | 1,092,197 / 53,043 | 16.6 / 5.0 |
| Synthetic motion, 1280×720 | 15 | 60.34 / 164.16 | 15,336,387 / 538,926 | 81.0 / 39.0 |
| Synthetic motion, 1920×1080 | 15 | 24.88 / 70.71 | 33,041,653 / 1,138,374 | 176.9 / 65.9 |

Both builds ran on Windows x64 with .NET 10 NativeAOT on a Ryzen Threadripper 9960X. The harness loads the IVF file into memory, warms up once, then takes the median of five calls to `Av1Ivf.Decode` writing to `Stream.Null`. The combined camera rate divides 480 by the sum of the four median durations. Each input ran in a separate process. We alternated build order and sampled the process peak working set every 10 ms. The allocation counter covers managed allocations on the decoding thread. The short synthetic tests cannot predict sustained HD camera performance.

### End-to-end comparison

The CLI took 1,306.2 ms across the four camera files. FFmpeg with single-threaded dav1d took 516.0 ms. Both wrote identical raw I420 files. These are medians of five alternating runs per clip after one warm-up, including startup, file reads and output writes.

| Camera file at 416×256 | AV1Sharp (ms) | FFmpeg dav1d (ms) |
| --- | ---: | ---: |
| Lava | 510.4 | 203.4 |
| Summit | 360.0 | 134.0 |
| Westernport flood | 214.7 | 90.0 |
| Gibbon River | 221.1 | 88.6 |

### Decoder changes and checks

The decoder now writes pixels directly into I420 planes, reuses coefficient storage for inverse transforms and retains separate reference pictures. Only the synchronous stream path reuses its output buffer. The packet and frame APIs still give callers independent pictures. The range reader refills 16 bits at a time and uses a dedicated path for four-symbol coefficient distributions. The 8×8 inverse DCT uses AVX2 when available and retains a scalar fallback.

All 29 benchmark streams matched the previous decoder, dav1d and libaom byte for byte. Release, NativeAOT and scalar checks passed all 64 video regression frames. The tests cover caller mutation, resolution changes, truncated tiles and inverse-transform rounding. All 103 AVIF fixtures and nine regression IVF files remained byte-identical to the eighth pass.

Use the sixth-pass camera preparation commands and keep the same encoded files for both decoders. The camera inputs here used the eighth-pass encoder and a single reference. Run the HD examples with `-Scenes motion -Frames 15 -Quantizers 70` at each size using the benchmark script. For a single input, use fresh output paths for the CLI runs. The comparison used FFmpeg build `2026-09-17-git-7070fe638e`.

```powershell
$file = 'artifacts/camera-ref1/lava120-70-1.ivf'
& $cli --benchmark-decode $file
& $cli decode $file artifacts/managed.yuv
ffmpeg -v error -threads 1 -c:v libdav1d -i $file -threads 1 -f rawvideo artifacts/dav1d.yuv
```

## Eighth pass on 2026-12-13

The three original USGS files fell from 1,170,738 to 1,160,144 bytes (0.90%) at unchanged quantizers. Encoding took 8.2% longer. Interpolating each new file to its previous PSNR gives an estimated total of 1,164,213 bytes, a saving of 0.56%. The actual files are 17.2% smaller than the second pass within the original 0.1 dB tolerance.

| Clip | Q | Bytes before / after | YUV PSNR before / after (dB) | Luma SSIM before / after | Encode ms before / after |
| --- | ---: | ---: | ---: | ---: | ---: |
| Lava | 71 | 710,515 / 704,822 | 39.054 / 39.016 | 0.98123 / 0.98101 | 633.1 / 681.3 |
| Summit | 73 | 287,815 / 284,545 | 39.606 / 39.563 | 0.96060 / 0.96028 | 464.9 / 509.7 |
| Westernport flood | 76 | 172,408 / 170,777 | 39.885 / 39.885 | 0.97605 / 0.97605 | 348.7 / 374.5 |
| Gibbon River | 70 | 143,469 / 142,603 | 39.638 / 39.624 | 0.97965 / 0.97952 | 382.6 / 404.0 |
| Steamboat Geyser | 68 | 43,314 / 43,282 | 41.183 / 41.184 | 0.98435 / 0.98434 | 263.5 / 265.5 |

These are 30-frame clips at 416 by 256. Windows x64 NativeAOT timings include CLI startup and disk access. We alternated the order of the two executables, warmed each once and took the median of five runs. For interpolation we measured each new clip again one quantizer lower and interpolated bytes linearly between the two PSNR values. The four 120-frame clips at Q70 fell from 5,147,870 to 5,108,099 bytes (0.77%). All four lost between 0.013 and 0.047 dB.

### Which coefficients to keep

In the previous encoder, the final three nonzero levels accounted for an estimated 8.5% of the coefficient bits in dense lava blocks, 11.9% on summit and 8.8% on flood. We measured the rate difference with probabilities held fixed on 8 by 8 inter luma blocks with more than 16 nonzero levels. The instrumented encoder reproduced the earlier files byte for byte.

Trying to remove up to three unit levels cost lava 0.12 dB in the first trial. The final search starts only when a zero precedes a trailing unit level. It compares the original reconstruction with up to two shorter alternatives, always retaining at least one nonzero level. It scores squared pixel error plus the estimated bits multiplied by 0.12 times the squared AC quantization step in pixel units. Only the end position, the changed suffix and earlier levels that depend on the removed value need rescoring.

### Detail and regressions

On river at Q40, 55, 70 and 90 the files shrank by 0.39% to 0.69%. The largest frame-level PSNR drop was 0.035 dB. At Q70 the lowest frame PSNR stayed at 39.124 dB. To check fine detail, we measured horizontal and vertical differences from the left and upper luma neighbours, excluding the first row and column. The RMS gradient relative to the source went from 97.274% to 97.247%. Gradient error rose from 4.134 to 4.144 RMS. These measurements cannot establish visual equivalence.

At Q70 three synthetic clips lost more than 0.1 dB. Motion lost 0.133 dB, grid 0.116 dB and bars 0.113 dB. Q69 brought motion within tolerance. Grid and bars remained outside tolerance at Q68 and Q69. The largest size increase among ten synthetic clips was 0.51% on the slow pan.

Release and Windows x64 NativeAOT passed 64 video regression frames with dav1d and libaom. The decoder reproduced all 23 seventh-pass test streams checked. All 103 AVIF files matched the previous release build byte for byte. The rate tests compare each incremental change against a full rescore for both transforms.

Use the fifth-pass camera loop and the sixth- and seventh-pass benchmark commands below with fresh output directories. For interpolation, repeat the camera loop with Q70 for lava, 72 for summit, 75 for flood, 69 for river and 67 for geyser.

## Seventh pass on 2026-12-13

The original three USGS clips took 1,473.2 ms to encode, down from 1,762.8 ms by the sum of median times (16.4%). Their combined size fell from 1,170,948 to 1,170,738 bytes (0.018%). Cumulative savings since the second pass remain 16.4%. The table compares 30-frame clips at 416 by 256. Each row uses the same Q for both versions.

| Clip | Q | Bytes before / after | YUV PSNR before / after (dB) | Luma SSIM before / after | Encode ms before / after |
| --- | ---: | ---: | ---: | ---: | ---: |
| Lava | 71 | 710,755 / 710,515 | 39.048 / 39.054 | 0.98119 / 0.98123 | 742.0 / 658.8 |
| Summit | 73 | 288,113 / 287,815 | 39.575 / 39.606 | 0.96015 / 0.96060 | 583.9 / 452.1 |
| Westernport flood | 76 | 172,080 / 172,408 | 39.882 / 39.885 | 0.97598 / 0.97605 | 436.9 / 362.3 |
| Gibbon River | 70 | 143,996 / 143,469 | 39.631 / 39.638 | 0.97957 / 0.97965 | 524.9 / 387.6 |
| Steamboat Geyser | 68 | 43,211 / 43,314 | 41.146 / 41.183 | 0.98397 / 0.98435 | 406.6 / 258.9 |

Timings include startup and file access on Windows x64 NativeAOT. We alternated the order of the two executables, warmed each once and took the median of five runs. The river clip stayed out of tuning. At Q40, 55, 70 and 90 it saved 0.09% to 0.43% with PSNR changes below 0.01 dB.

### Local motion experiment

On each of the longer lava, summit and flood clips below, we tested 193,024 inter luma blocks of 8 by 8 samples against the previous Q70 reconstruction. The baseline took the best of seven shared translations. The local search tried integer offsets within four pixels, quarter-pixel steps within one pixel of zero and half a pixel of refinement around a winning nonzero integer offset. The proxy was `32 * log2(1 + SSE / 512)` plus a fixed charge for each local override.

| Clip | Blocks choosing local at 10 bits | Estimated cost saved at 10 bits | At 16 bits |
| --- | ---: | ---: | ---: |
| Lava | 19.83% | 3.50% | 2.51% |
| Summit | 5.61% | 0.97% | 0.51% |
| Flood | 7.49% | 5.36% | 4.37% |

These estimates exclude chroma, partition decisions and changes to later reconstructions. The gains were too sensitive to the assumed cost to justify adding independent motion vectors to the bitstream in this pass.

The encoder now tests one-pixel offsets during the coarse search, scales the penalty for changing translations with the quantizer and stops evaluating 16 by 16 predictions when the absolute error proves a split necessary. SSE2 processes eight interpolated samples at a time. Limiting weak odd offsets on stills and clean pans brought the synthetic still from 55.6 to 56.5 ms and the two-pixel pan from 89.8 to 86.4 ms.

The synthetic one-pixel pan fell from 179,964 bytes at Q70 to 43,870 at Q77 (75.6%). PSNR rose from 43.458 to 43.493 dB and luma SSIM from 0.98793 to 0.98925. At fixed Q70 the largest percentage increase among ten synthetic clips was the two-pixel pan, up 4.25% with a 0.31 dB gain. The synthetic detail clip lost 0.00064 luma SSIM despite gaining 0.13 dB.

AV1Sharp, dav1d and libaom agreed on the benchmark reconstructions. Release, scalar Release and NativeAOT produced identical IVF files across 64 regression frames. To rerun, use the fifth-pass camera loop below with a new output directory and add these synthetic tests.

```powershell
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/seventh-synthetic -Scenes slowpan,still,pan,motion,detail,cut,grid,rotate,bars,shapes -Quantizers 70
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/seventh-match -Scenes slowpan -Quantizers 75,76,77
```

## Sixth pass on 2026-12-13

With two reference pictures, four USGS clips totalled 5,144,134 bytes, down from 5,162,818 bytes (0.36%). Only lava got smaller. The encoder still defaults to one reference. Both settings used Q70 with a keyframe every 30 frames. Each clip contains 120 frames at 416 by 256 and overlaps an earlier 30-frame sample. These are fixed-quantizer results.

| Clip | One reference (bytes) | Two references (bytes) | YUV PSNR before / after (dB) | Luma SSIM before / after |
| --- | ---: | ---: | ---: | ---: |
| Lava | 2,855,621 | 2,836,146 | 39.1595 / 39.1596 | 0.98085 / 0.98086 |
| Summit | 1,131,607 | 1,131,607 | 39.8105 / 39.8105 | 0.96252 / 0.96252 |
| Westernport flood | 594,033 | 594,241 | 40.6513 / 40.6482 | 0.98049 / 0.98050 |
| Gibbon River | 581,557 | 582,140 | 39.6144 / 39.6125 | 0.97958 / 0.97957 |

An initial estimate charged three extra bits for choosing an older block. With that penalty, the unshifted picture from two frames back beat the best of seven previous-picture predictions on 7.22% of lava blocks, 0.28% on summit and 0.41% on flood. The encoder now lets the older picture compete for the same seven positions with offsets up to half a pixel per axis. The first position always uses the previous picture. The stream uses existing AV1 reference indices and segment IDs.

For a separate synthetic test, 30 frames at 320 by 240 alternated between a still picture and its negative. Two references cut the file from 480,913 to 26,146 bytes (94.56%) and raised PSNR from 43.510 to 46.475 dB. This pattern gives the encoder a matching picture every other frame.

AV1Sharp, dav1d and libaom produced identical pixels for both settings. The default reproduced the earlier four camera files byte for byte. Release and Windows x64 NativeAOT passed 59 video regression frames, including a separate alternating pattern. The packet checks cover invalid slot indices, bad refresh masks and forced keyframes.

Use the camera setup below for `$media`, `$filter`, `$cli` and the input directory. The script checks the SHA-256 hash of each camera input.

```powershell
ffmpeg -n -ss 19 -i "$media/multimediaFile-4266.mp4" -frames:v 120 -vf $filter -an artifacts/camera/lava120.yuv
ffmpeg -n -ss 9 -i "$media/20250116_0.mp4" -frames:v 120 -vf $filter -an artifacts/camera/summit120.yuv
ffmpeg -n -ss 41 -i "$media/OTR-WestMDFlood_%281%29.mp4" -frames:v 120 -vf $filter -an artifacts/camera/flood120.yuv
ffmpeg -n -ss 9 -i "$media/River%20at%20bridge%2030s.mp4" -frames:v 120 -vf $filter -an artifacts/camera/river120.yuv
foreach ($n in 1,2) {
    ./scripts/benchmark-video.ps1 -Encoder $cli -Output "artifacts/camera-ref$n" -References $n -Size 416x256 -Frames 120 -CameraDirectory artifacts/camera -Scenes summit120,lava120,flood120,river120 -Quantizers 70
    ./scripts/benchmark-video.ps1 -Encoder $cli -Output "artifacts/alternating-ref$n" -References $n -Scenes alternating -Quantizers 70
}
```

## Fifth pass on 2026-12-13

The three original camera clips used 1,170,948 bytes, down 2,785 bytes (0.24%) from the fourth pass at the same quantizers. Cumulative savings against the second pass reached 16.4%. The 20% target remains open. On the reserved river clip the encoder saved 135 bytes (0.09%). The larger benefit came from caching the probability tables while coding coefficients. Decoding the same fourth-pass lava stream took 290 ms instead of 348 ms, with identical output.

| Scene | Q | Old bytes | New bytes | PSNR before / after (dB) | Luma SSIM before / after | Encode time before / after (ms) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Lava | 71 | 712,991 | 710,755 | 39.031 / 39.048 | 0.98114 / 0.98119 | 731 / 682 |
| Summit | 73 | 288,318 | 288,113 | 39.567 / 39.575 | 0.96008 / 0.96015 | 605 / 577 |
| Westernport flood | 76 | 172,424 | 172,080 | 39.878 / 39.882 | 0.97584 / 0.97598 | 560 / 431 |
| Steamboat Geyser | 68 | 43,211 | 43,211 | 41.146 / 41.146 | 0.98397 / 0.98397 | 406 / 383 |
| Gibbon River | 70 | 144,131 | 143,996 | 39.628 / 39.631 | 0.97957 / 0.97957 | 592 / 583 |

Each clip contains 30 frames of 416 by 256 I420. Times are medians of five Windows x64 NativeAOT CLI runs following one warm-up, including startup and file access. Treat small differences as timing noise. Each encoder produced identical files on repeated runs. The Q40, 55, 70 and 90 sweep on the river clip saved 0.09% to 0.24% per file. At Q90 the new file lost 0.001 dB and 0.00004 luma SSIM. On the original synthetic motion clip at Q76, size fell from 65,337 to 64,884 bytes and PSNR fell from 45.177 to 45.111 dB.

For 8 by 8 inter luma blocks with an identity cost above 70 and preliminary scores within 10% of the DCT cost, the encoder reconstructs both candidates. It combines squared pixel error with the estimated cost of coding each candidate using the tile's current probabilities. The winning reconstruction is reused. A wider search and a vectorized DCT did not justify their time cost.

The new checks verify that trying a transform leaves the coded stream unchanged when the final choice stays the same. Release and NativeAOT each passed 47 video frames with dav1d and libaom and reproduced all 103 AVIF files byte for byte. The decoder also reproduced the prior output for 24 older benchmark streams.

USGS marks [River and Thermals, filmed by Scott Horvath](https://www.usgs.gov/media/videos/river-and-thermals-yellowstone-national-park) as public domain. The held-out section starts at 10 seconds and has 30 distinct frames. Use the camera setup below for the CLI, filter, media URL and output folder.

```powershell
ffmpeg -n -ss 10 -i "$media/River%20at%20bridge%2030s.mp4" -frames:v 30 -vf $filter -an artifacts/camera/river.yuv
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/river-sweep -CameraDirectory artifacts/camera -Size 416x256 -Scenes river
foreach ($clip in 'lava','summit','flood','geyser','river') {
    $q = @{lava=71; summit=73; flood=76; geyser=68; river=70}[$clip]
    ./scripts/benchmark-video.ps1 -Encoder $cli -Output "artifacts/fifth-$clip" -CameraDirectory artifacts/camera -Size 416x256 -Scenes $clip -Quantizers $q -Runs 5
}
```

## Fourth pass on 2026-12-13

Encoding the original three camera clips took 25.6% less time by the sum of their median times. At matched PSNR the files shrank from 1,182,128 to 1,173,733 bytes (0.7%). That brings cumulative savings against the second pass to 16.2%. The target is 20%. The new Yellowstone clip was held back during tuning and saved 4.8%.

| Scene | Previous / new Q | Previous bytes | New bytes | PSNR before / after (dB) | Luma SSIM before / after | Encode time before / after (ms) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Lava | 71 / 71 | 714,414 | 712,991 | 39.051 / 39.031 | 0.98117 / 0.98114 | 1,046 / 741 |
| Summit | 73 / 73 | 292,275 | 288,318 | 39.632 / 39.567 | 0.96056 / 0.96008 | 788 / 598 |
| Westernport flood | 77 / 76 | 175,439 | 172,424 | 39.874 / 39.878 | 0.97578 / 0.97584 | 595 / 467 |
| Steamboat Geyser | 70 / 68 | 45,392 | 43,211 | 41.130 / 41.146 | 0.98373 / 0.98397 | 437 / 408 |

These are one-second 416 by 256 I420 clips at 30 fps. Times include process startup and file access on Windows x64 NativeAOT. Each entry is the median of five runs after a warm-up. Repeated encodes produced identical files. We matched YUV PSNR within 0.1 dB using actual encodes. At fixed Q70 the geyser clip fell to 41,525 bytes but lost 0.154 dB, so the table uses Q68. PSNR and SSIM cannot establish visual equivalence.

### Where the time and bits went

Temporary counters measured range coder normalization bits around coefficient writes on the previous Q70 encoder. Of 5,753,595 normalization bits for lava, 2,461,304 came from dense 8 by 8 luma DCT blocks and 1,989,436 from dense 8 by 8 luma identity blocks. Together they accounted for 77.4%. Dense means more than a quarter of levels were nonzero. These counts exclude packet headers and final padding. Instrumented files matched the previous files byte for byte.

The encoder now discards a weak, isolated final AC coefficient in a predicted DCT block when it would extend the scan across a run of zeros or be the only nonzero level. That helps sparse blocks most. Broader pruning cost too much quality. The range coder now holds a bounded interval and a count of pending bits instead of using arbitrary-precision integers. The coefficient writer also uses stack storage for temporary levels.

A separate comparison of 1,024,000 symbols reproduced the previous writer's bytes, including cases with thousands of pending bits. Both Release and NativeAOT reproduced all 103 earlier AVIF fixtures byte for byte. AV1Sharp, dav1d and libaom agreed on all 47 video regression frames and the benchmark reconstructions.

### Reproduce the reserved scene

USGS marks [Steamboat Geyser, filmed by Scott Horvath](https://www.usgs.gov/media/videos/steamboat-geyser-yellowstone-national-park) as public domain. The excerpt starts 12 seconds in and contains 30 distinct frames. Use the camera setup below for the CLI, filter, media URL and output folder. The script checks the prepared input's SHA-256 hash.

```powershell
ffmpeg -n -ss 12 -i "$media/Steamboat%2030s.mp4" -frames:v 30 -vf $filter -an artifacts/camera/geyser.yuv
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/geyser-sweep -CameraDirectory artifacts/camera -Size 416x256 -Scenes geyser -Quantizers 40,55,68,70,90
foreach ($clip in 'lava','summit','flood','geyser') {
    $q = @{lava=71; summit=73; flood=76; geyser=68}[$clip]
    ./scripts/benchmark-video.ps1 -Encoder $cli -Output "artifacts/fourth-$clip" -CameraDirectory artifacts/camera -Size 416x256 -Scenes $clip -Quantizers $q -Runs 5
}
```

## Third pass on 2026-12-12

Fractional motion reduced total size from 1,400,871 to 1,182,128 bytes (15.6%) at matched PSNR. The 20% target remains open. Lava contributed more than half the original bytes and saved only 4.7%. All three clips are one second long at 416 by 256, 30 fps. A longer and more varied sample is needed before estimating typical savings.

| Scene | Previous Q70 bytes | New Q | New bytes | Saving | YUV PSNR before / after (dB) | Luma SSIM before / after | Encode time before / after (ms) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Lava | 749,735 | 71 | 714,414 | 4.7% | 39.040 / 39.051 | 0.98148 / 0.98117 | 994 / 1,061 |
| Summit | 433,998 | 73 | 292,275 | 32.7% | 39.538 / 39.632 | 0.95831 / 0.96056 | 803 / 848 |
| Westernport flood | 217,138 | 77 | 175,439 | 19.2% | 39.857 / 39.874 | 0.97048 / 0.97578 | 572 / 607 |

We swept Q40, 55, 70 and 90, then measured additional settings to match previous Q70 within 0.1 dB. The benchmark selects those settings per clip. At fixed Q70 the three files totalled 1,215,846 bytes, a 13.2% reduction. The flood clip was reserved until after the initial search design. A later speed adjustment reproduced all 15 new camera outputs byte for byte.

Times are Windows x64 NativeAOT CLI medians over five runs after a warm-up, including process startup and file access. The original synthetic motion clip at Q76 remained byte-identical at 65,732 bytes and 45.107 dB. It took 147 ms versus 135 ms previously. FFmpeg libaom still produced 27,290 bytes at 45.094 dB. For the flood clip libaom CRF 36 produced 59,196 bytes at 39.959 dB, about a third of AV1Sharp's matched file. The FFmpeg comparison used CPU-used 8, one thread, a keyframe interval of 30 and zero target bitrate.

### Why shared translations

An exploratory calculation sampled every third predicted frame of the summit clip. For each 8 by 8 luma block it searched integer offsets within eight pixels of the previous Q70 reconstruction. The proxy cost was `32 * log2(1 + SSE / 512)`. Switching from the six most frequent nonzero vectors plus zero to independent local vectors reduced the estimate from 1,119,348 to 1,118,007 units when each local override cost seven bits. The penalty was an assumption. These estimates do not measure actual coded bytes.

The encoder instead adds 24 fractional candidates near zero and selects translations that reduce remaining block error. Mostly stationary frames and clean pans keep the cheaper coarse search. The encoder pools temporary shifted planes. The decoder interpolates only the samples it needs. Older readers cannot decode the new bilinear filter, so deploy the reader first.

All three decoders agreed on the camera outputs. Release and Windows x64 NativeAOT checks covered 47 video frames including a diagonal quarter-pixel pan. The reader also reproduced 53 earlier streams. The scalar and SSE2 paths produced identical Q70 summit files.

### Reproduce the third pass

Prepare the two volcanic clips using the camera commands below. USGS labels the [Westernport flood video](https://www.usgs.gov/media/videos/usgs-road-flooding-westernport-md) public domain. The reserved excerpt starts 42 seconds in and contains 30 distinct frames. The benchmark checks each input hash. Run the following with the same PowerShell variables and a fresh output directory.

```powershell
ffmpeg -n -ss 42 -i "$media/OTR-WestMDFlood_%281%29.mp4" -frames:v 30 -vf $filter -an artifacts/camera/flood.yuv
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/third-pass -CameraDirectory artifacts/camera -Size 416x256 -Scenes lava,summit,flood
foreach ($clip in 'lava','summit','flood') {
    $q = @{lava=71; summit=73; flood=77}[$clip]
    ./scripts/benchmark-video.ps1 -Encoder $cli -Output "artifacts/matched-$clip" -CameraDirectory artifacts/camera -Size 416x256 -Scenes $clip -Quantizers $q -Runs 5
}
```

## Second pass on 2026-12-12

The encoder now scores the seven shared motion candidates over whole blocks, caps each pixel's contribution at 32 and collects candidate votes from 8 by 8 regions. It uses smaller keyframe blocks and compares DCT and identity coding for sparse inter residuals. The motion range and number of reference pictures are unchanged.

| 320 by 240 motion clip | Bytes | YUV PSNR (dB) | Luma SSIM | Encode time |
| --- | ---: | ---: | ---: | ---: |
| First pass Q65 | 99,051 | 45.037 | 0.98811 | 161 ms |
| Second pass Q76 | 65,732 | 45.107 | 0.99144 | 141 ms |
| Earlier FFmpeg libaom CRF 33 | 27,290 | 45.094 | | |

The 33.6% saving applies to one synthetic clip. Timings are medians of five consecutive Windows x64 NativeAOT CLI runs including startup and file access. At fixed Q70 the nine synthetic clips below fell from 855,989 to 637,887 bytes combined (25.5%). Scrolling bars improved from 50.74 to 51.92 dB, still below the original 53.23 dB.

### Camera footage

Both clips contain 30 distinct frames from USGS videos at 416 by 256. We chose the encoding settings before scoring these scenes. They cover two views of a volcanic eruption. Broader camera testing is still needed.

| Clip | First pass Q70 | Second pass Q70 | Saving | PSNR before / after (dB) | Luma SSIM before / after |
| --- | ---: | ---: | ---: | ---: | ---: |
| Lava | 776,498 | 749,735 | 3.4% | 38.983 / 39.040 | 0.98094 / 0.98148 |
| Summit | 435,122 | 433,998 | 0.3% | 39.609 / 39.538 | 0.95949 / 0.95831 |

Combined size fell from 1,211,620 to 1,183,733 bytes (2.3%). Summit lost a little quality. At Q90 it grew from 349,663 to 350,756 bytes and lost 0.14 dB. The two clips need different amounts of data at similar PSNR to FFmpeg's single-threaded libaom encoder with CPU-used 8, keyframe interval 30 and zero target bitrate.

| Scene | AV1Sharp Q / bytes / dB | libaom CRF / bytes / dB | Size ratio |
| --- | --- | --- | ---: |
| Lava | 70 / 749,735 / 39.040 | 19 / 554,481 / 39.112 | 1.35x |
| Summit | 72 / 424,651 / 39.392 | 25 / 100,662 / 39.376 | 4.22x |

Release and Windows x64 NativeAOT passed 103 AVIF fixtures and 42 video frames each. Both FFmpeg decoders matched the managed pictures. The reader reproduced the previous 36 synthetic streams. SSE2 and scalar motion scoring produced identical streams on the original motion clip and both camera clips at the tested points.

### Reproduce the camera test

USGS marks the [February 4 lava fountain](https://www.usgs.gov/media/videos/february-4-2025-video-fountaining-kilauea-summit) and [January 16 summit eruption](https://www.usgs.gov/media/videos/january-16-2025-kilauea-summit-eruption-video) as public domain. The [Alaska Science Center survey](https://www.usgs.gov/media/videos/drones-science-walrus-carcass-survey) at 5 seconds served as a captioned still during development. We excluded it and the opening title card from the motion results.

Run from the repository root with FFmpeg on PATH. The script verifies the SHA-256 hashes of the prepared clips before encoding. The source URLs point to the USGS downloads. Keep generated files under ignored artifacts.

```powershell
dotnet publish tests/AV1Sharp.Checks -c Release -r win-x64 -p:PublishAot=true -o artifacts/bench-cli
$cli = 'artifacts/bench-cli/AV1Sharp.Checks.exe'
$media = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public/media/video'
$filter = 'fps=30,scale=416:256:force_original_aspect_ratio=increase:flags=lanczos,crop=416:256,format=yuv420p'
New-Item -ItemType Directory -Path artifacts/camera
ffmpeg -n -ss 20 -i "$media/multimediaFile-4266.mp4" -frames:v 30 -vf $filter -an artifacts/camera/lava.yuv
ffmpeg -n -ss 10 -i "$media/20250116_0.mp4" -frames:v 30 -vf $filter -an artifacts/camera/summit.yuv
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/camera-results -CameraDirectory artifacts/camera -Size 416x256 -Scenes lava,summit
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/motion76 -Quantizers 76 -Scenes motion -Runs 5
```

## First pass on synthetic clips

On 2026-12-12 the revised encoder saved 33.2% of the combined IVF bytes on three reserved scenes at matched PSNR. It saved 29.9% across six development scenes. The static scene grew 1.9%. These measurements cover generated patterns only.

## What changed

The original encoder used 16 by 16 blocks wherever they fit. Forcing 8 by 8 inter blocks at Q55 reduced the original motion clip from 171,886 to 114,069 bytes, but increased the static clip from 14,690 to 17,187 bytes. The revised encoder keeps larger blocks for good predictions. It scores motion using sampled luma and chroma, checks squared prediction error across all three planes, and can omit the residual. Each of the four smaller blocks can choose a different motion when the larger prediction fails.

At Q55 the revised motion clip used 106,382 bytes at 46.040 dB. The scrolling bars lost 1.73 dB at that same setting. At Q70 the bars lost 2.49 dB. Watch for moving edges when evaluating fixed settings. The next test should include natural motion and camera noise from verified public-domain footage.

## Matched quality

Each row covers 30 frames of 8-bit I420 at 30 fps with a single initial keyframe. The first six scenes are 320 by 240. The last three are 416 by 256 and were reserved until the algorithm was fixed. Both versions ran at Q40, 55, 70 and 90. The original Q70 scores fell within the common PSNR range on every scene. We measured additional integer quantizers to match those scores within 0.1 dB. All sizes below are actual files. The quantizers in this table are benchmark choices for each scene. The encoder does no trial encodes.

| Scene | Old bytes | New Q | New bytes | Old / new YUV PSNR (dB) | Old / new luma SSIM |
| --- | ---: | ---: | ---: | ---: | ---: |
| Motion | 150,839 | 81 | 87,850 | 43.532 / 43.504 | 0.98224 / 0.98414 |
| Still | 12,308 | 70 | 12,543 | 44.405 / 44.371 | 0.98756 / 0.98754 |
| Pan | 20,821 | 70 | 16,334 | 46.980 / 47.011 | 0.99275 / 0.99331 |
| Mandelbrot zoom | 239,016 | 73 | 189,640 | 42.278 / 42.219 | 0.98455 / 0.98494 |
| Contrast reversal | 166,268 | 82 | 103,737 | 43.043 / 43.024 | 0.97845 / 0.98064 |
| Shapes | 19,586 | 68 | 16,492 | 45.904 / 45.852 | 0.98792 / 0.98840 |
| Rotation | 303,642 | 85 | 196,826 | 42.329 / 42.326 | 0.97494 / 0.98168 |
| Scrolling bars | 18,010 | 52 | 14,687 | 53.229 / 53.243 | 0.99702 / 0.99771 |
| Grid overlay | 245,454 | 76 | 167,095 | 40.970 / 40.934 | 0.97685 / 0.97761 |

Development totals fell from 608,838 to 426,596 bytes. Reserved totals fell from 567,106 to 378,608 bytes. Rotation and grid account for most of the reserved bytes. The sample is too small to estimate typical savings on camera footage. PSNR and SSIM do not establish perceptual equivalence.

## Original FFmpeg comparison

| Encoder on 320 by 240 testsrc2 | Bytes | PSNR (dB) | Encode time | Decode time |
| --- | ---: | ---: | ---: | ---: |
| Previous AV1Sharp Q55 | 171,886 | 45.055 | 278 ms | 133 ms |
| Revised AV1Sharp Q65 | 99,051 | 45.037 | 157 ms | 78 ms |
| FFmpeg libaom CRF 33, CPU-used 8 | 27,290 | 45.094 | | |

AV1Sharp saved 42.4% on this clip and still used 3.63 times as many bytes as libaom. The libaom row comes from the earlier single-threaded comparison. AV1Sharp times are medians of five Windows x64 NativeAOT command-line runs after one warm-up, including startup and file access. Each decoder timing uses that row's own output. The smaller stream needs less work to decode. This comparison does not isolate decoder speed.

The two AV1Sharp versions received identical source bytes. The managed decoder, dav1d and libaom agreed on all output planes. The new reader also reproduced the original decoder output on all 36 earlier sweep files. Release and NativeAOT checks passed on 103 still fixtures and 38 video frames each. Additional checks included a 180-frame motion sequence and six-frame 720p and 1080p runs. Sustained HD throughput, peak memory and visual quality remain unmeasured.

## Reproduce the sweep

Run from the AV1Sharp root with Windows PowerShell 5.1 and FFmpeg on PATH. The measured FFmpeg build was 2026-09-17-git-7070fe638e. Use a fresh output directory for each run. Keep an earlier checks executable before rebuilding if comparing revisions.

```powershell
dotnet publish tests/AV1Sharp.Checks -c Release -r win-x64 -p:PublishAot=true -o artifacts/bench-cli
$cli = 'artifacts/bench-cli/AV1Sharp.Checks.exe'
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/development
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/reserved -Scenes rotate,bars,grid -Size 416x256
./scripts/benchmark-video.ps1 -Encoder $cli -Output artifacts/motion65 -Scenes motion -Quantizers 65 -Runs 5
```

The script retains generated clips, encoded streams, raw reconstructions and a scores CSV under each output directory. FFmpeg scores the managed reconstruction after both independent decoders reproduce its SHA-256 hash. Repeat with the table's scene and quantizer pairs to check the matched results.
## First fixed preset on new camera scenes

On 2026-12-14, the encoder used one set of options for three previously unused USGS clips. Each input contains 120 frames at 1280×720 and 30 fps. All managed and libaom outputs placed keyframes at 0, 30, 60 and 90. The pooled ratio divides total managed IVF bytes by the sum of the interpolated libaom sizes at each scene's own matched quality.

| Metric | Managed Q | Pooled ratio | Median scene | Bison | Kīlauea | Ackerson Meadow |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| YUV PSNR | 65 | 1.260× | 1.337× | 1.337× | 2.121× | 1.196× |
| YUV PSNR | 70 | 1.269× | 1.351× | 1.351× | 2.113× | 1.206× |
| YUV PSNR | 75 | 1.284× | 1.383× | 1.383× | 2.102× | 1.219× |
| YUV PSNR | 80 | 1.283× | 1.379× | 1.379× | 2.068× | 1.220× |
| Luma SSIM | 65 | 1.405× | 1.586× | 1.586× | 2.220× | 1.319× |
| Luma SSIM | 70 | 1.396× | 1.548× | 1.548× | 2.210× | 1.317× |
| Luma SSIM | 75 | 1.413× | 1.569× | 1.569× | 2.177× | 1.337× |
| Luma SSIM | 80 | 1.432× | 1.577× | 1.577× | 2.137× | 1.360× |

Managed Kīlauea Q75 measured 42.515 dB at 646,506 bytes. libaom CRF 44 measured 42.498 dB at 306,103 bytes. The managed file spent 323,261 bytes on keyframes and 321,773 on predicted packets. libaom spent 244,664 and 59,967 bytes respectively, with most of its predicted bytes in packets that also carry hidden references. Adjacent Kīlauea input frames have different source hashes. Ackerson Meadow contains 24 adjacent exact repeats after conversion to 30 fps.

The [source manifest](../scripts/held-out-camera-sources.psd1) records start times, download and raw input hashes, and the USGS pages. Prepare each input using the manifest's start time and this filter. Use FFmpeg build `2026-09-17-git-7070fe638e` to reproduce the recorded raw input hashes.

```powershell
ffmpeg -nostdin -v error -ss $start -i $download -an `
    -vf 'fps=30,scale=1280:720:force_original_aspect_ratio=decrease,pad=1280:720:(ow-iw)/2:(oh-ih)/2,setsar=1' `
    -frames:v 120 -pix_fmt yuv420p -f rawvideo $prepared
scripts/benchmark-video.ps1 -Encoder $checksExe -Output $output -CameraDirectory $inputs `
    -SourceManifest scripts/held-out-camera-sources.psd1 -Scenes bison,kilauea,meadow -Size 1280x720 `
    -Frames 120 -KeyFrameInterval 30 -Quantizers 65,70,75,80 -CompareLibaom `
    -Crfs 12,16,20,24,28,32,36,40,44,48,52,56 -References 2 -KeyQuantizerDelta -12 `
    -SingleLocal -WideLocalMotion -RefineRegularMotion -RefineLargeMotion -FullResolutionMotionCost `
    -InterDeadZone 90 -LocalWarp -OverlapMotion -GlobalWarp -DirectionalKey -SearchBothPartitionReferences `
    -SampledFilter -SwitchableFilter -OptimizeInter -DeblockingStrength 12 -ChromaDeblockingStrength 12 `
    -CdefStrength -2 -ChromaCdefStrength 4 -LocalPartitions -LargeLocalPartitions -SkipSuperblocks `
    -StreamChecks -DiscardDecoded
scripts/match-video-quality.ps1 -Scores (Join-Path $output 'scores.csv')
```

The run used the Windows x64 NativeAOT checks binary with SHA-256 `a5b60c0673cf2cc0a2af8846469697d0e1f96d82034204f821519bfefe1810c0`. The three scenes ran concurrently. Use these runs for size and quality comparisons and use separate warmed runs for throughput.

### Per-frame quality on the camera clips

The pairs below are within 0.05 dB of aggregate YUV PSNR. The picture index starts at zero. Gradient RMSE measures the error in horizontal and vertical luma differences. Temporal RMSE measures the change in the luma error from the preceding source picture. Both columns show the mean and worst per-picture values in 8-bit sample units. Decode both outputs with dav1d and run `AV1Sharp.Checks --video-detail source.yuv reconstructed.yuv 1280x720` to reproduce them.

| Scene and encoder | YUV PSNR | Lowest picture PSNR | Gradient RMSE mean / max | Temporal RMSE mean / max |
| --- | ---: | ---: | ---: | ---: |
| Bison AV1Sharp Q75 | 42.999 | 42.12 at 25 | 2.598 / 3.212 | 2.647 / 3.041 |
| Bison libaom CRF 28 | 43.040 | 40.89 at 16 | 2.606 / 3.607 | 2.735 / 3.422 |
| Kīlauea AV1Sharp Q75 | 42.515 | 41.44 at 24 | 2.351 / 2.722 | 1.337 / 3.044 |
| Kīlauea libaom CRF 44 | 42.498 | 40.83 at 24 | 2.368 / 2.978 | 1.324 / 3.119 |
| Ackerson Meadow AV1Sharp Q70 | 39.954 | 39.24 at 105 | 4.183 / 4.673 | 3.089 / 4.278 |
| Ackerson Meadow libaom CRF 24 | 39.953 | 37.30 at 86 | 4.143 / 5.928 | 3.288 / 4.984 |

### Follow-up on the same scenes

These settings used the three camera clips above during development. Percentages compare estimated size at the same measured quality as the initial managed preset, with interpolation within the tested range.

| Experiment | Kīlauea | Bison | Ackerson Meadow |
| --- | --- | --- | --- |
| Six-picture hierarchical lookahead | 13.94% smaller at Q70 PSNR and 13.09% smaller at Q70 SSIM | 7.76–8.90% larger at matched PSNR | 4.73–5.26% larger at matched PSNR |
| Extended intra mode search on keyframes | 5.30–6.23% smaller at matched PSNR and 5.70–7.05% at matched SSIM | 0.35–1.13% smaller at matched PSNR | Untested |
| Reuse entropy probabilities and use local warp without global warp | 1.21–2.23% smaller at matched PSNR | Within 0.55% at matched PSNR | Within 0.34% at matched PSNR |
| Chroma coefficient search, with exact repeat reuse for meadow | 0.26–0.67% smaller at matched PSNR | 0.04–0.84% larger at matched PSNR | 0.12–0.85% smaller at matched PSNR and 0.81–1.81% at matched SSIM |

The six-picture configuration used `-BufferedGroup 6 -HierarchicalAnchors -AnchorQuantizerDelta -15 -InterDeadZone 100 -SplitTransforms`. It still used 1.818× libaom's bytes at the Kīlauea Q70 PSNR point. The temporal noise filter gave weaker results than the unfiltered six-picture group. Approximate display reuse from the same reconstructed anchors produced byte-identical Kīlauea files at Q77 and Q83 with both tested error limits, so the trial code was removed. The coded 64×64 inter trials produced files that both reference decoders rejected on camera material. That experimental path was removed, and the benchmark excludes those runs.

Combining six-picture lookahead, extended keyframe search and keyframe adaptive quantization strength 14 saved 17.39% on Kīlauea at the original Q70 PSNR point. The result uses 1.745× libaom's bytes. This combination also saved 18.50% against the original managed preset at the Q70 luma SSIM point. A faster keyframe search with adaptive quantization strength 8 gave nearly the same size as the earlier unfiltered six-picture trial.

The still-frame inspection at Kīlauea picture 24 found softer road texture in the managed output than in the source crop. The bison outlines and skyline were similar at the reduced comparison scale at picture 25. These two inspections cover individual pictures. Motion-boundary and flicker review across successive pictures remains open.

The adaptive preset saved 19.52% on Kīlauea, 0.58% on bison and 0.43% on meadow at the original Q70 PSNR targets. At the four original targets it used 1.236106×, 1.247777×, 1.250136× and 1.256995× libaom's bytes at matched PSNR. The corresponding ratios at matched luma SSIM were 1.359×, 1.356×, 1.359× and 1.388×. These scenes informed the adaptive settings.

The optional stored-display search compares actual reconstructed pictures within a buffered group. It can replace a displayed predicted picture with a nearby stored anchor while retaining any hidden reference packets for later pictures. The option limits aggregate I420 distortion within each group and caps added error in individual blocks. At a 0.10 dB allowance, the Kīlauea Q83 six-picture file shrank from 585,536 to 583,551 bytes and lost 0.006 dB. At a 0.15 dB allowance, a follow-up on smallmouth shrank the Q70 adaptive file from 154,298 to 143,151 bytes, with PSNR moving from 52.235 to 52.244 dB. Luma SSIM moved from 0.999349 to 0.999347. The smallmouth follow-up uses the reserved clip after its fixed-preset score and belongs to development evidence.

### Second reserved camera set

The [source manifest](../scripts/second-held-out-camera-sources.psd1) pins three USGS public-domain clips with moving underwater, boat and waterfall footage. Reserve the complete source clips and use the same 720p preparation command as above with the new manifest's start times. The adaptive preset probes up to eight adjacent luma pairs per GOP. Six-picture lookahead is selected when a majority of pairs have sampled luma MSE at most 16. The threshold and the quantizer offset were chosen from the first camera set and fixed before running the second set.

| Metric | Managed Q | Pooled ratio | Smallmouth | Colorado River boat | Rustic Falls |
| --- | ---: | ---: | ---: | ---: | ---: |
| YUV PSNR | 65 | 1.418× | 1.852× | 1.266× | 1.539× |
| YUV PSNR | 70 | 1.428× | 1.868× | 1.280× | 1.540× |
| YUV PSNR | 75 | 1.439× | 1.856× | 1.295× | 1.545× |
| YUV PSNR | 80 | 1.454× | 1.882× | 1.318× | 1.551× |
| Luma SSIM | 65 | 1.387× | 1.947× | 1.408× | 1.364× |
| Luma SSIM | 70 | 1.410× | 1.975× | 1.438× | 1.383× |
| Luma SSIM | 75 | 1.419× | 1.964× | 1.458× | 1.385× |
| Luma SSIM | 80 | 1.425× | 2.027× | 1.469× | 1.388× |

Every reported bracket preserves keyframes at 0, 30, 60 and 90. At Q75, Rustic Falls spends 5,084,440 bytes on predicted packets against an interpolated libaom estimate of 2,515,015 bytes. Its keyframes use 306,874 fewer bytes than the reference estimate. The waterfall supplies the largest absolute gap. Smallmouth has the highest ratio, with 107,390 managed predicted bytes against an estimated 36,117. The preset misses the proposed 1.25× pooled PSNR target at all four points on this set.

With libaom in low-delay mode, the pooled PSNR ratios at Q65, Q70, Q75 and Q80 were 1.061×, 1.057×, 1.054× and 1.053×. The luma SSIM ratios were 1.062×, 1.059×, 1.062× and 1.053×. The same managed files used at most 0.979× libaom's bytes on Smallmouth and 0.949× on the boat at matched PSNR. The waterfall used 1.153–1.158×. To reproduce the reference sweep, use the same scene and timing options with `-Quantizers @() -CompareLibaom -LowDelay -Crfs 16,22,28,34,40,46,52,58` and match its scores against the fixed managed results. Normal libaom remains the acceptance reference.

A separate development run used six-picture hierarchical lookahead at Q80 and set the anchor and keyframe quantizer offsets to −36 and −24. It included cut handling and omitted extended key search. The waterfall used 1.415× normal libaom at 40.779 dB and 1.322× at 0.993305 luma SSIM. The boat used 1.355× at 40.756 dB and 1.501× at 0.985142 luma SSIM. This one-point trial informed further tuning.

On the waterfall, increasing the group to 14 and setting the anchor offset to −40 brought the ratio to 1.349× at 40.880 dB and 1.268× at 0.993388 luma SSIM. Four-picture groups at Q80 used 1.425× at matched PSNR. A six-picture trial with Q95 and anchor Q41 used 1.391×. These points use different qualities and each ratio is interpolated against normal libaom at that point. All three stream checks agreed with independent decoders.

Motion-aligned temporal filtering reduced the six-picture waterfall ratio from 1.415× to 1.409× at matched PSNR. Luma SSIM used 1.328× after filtering versus 1.322× before. At matched PSNR the filter increased the boat from 1.355× to 1.400× and Smallmouth from 1.762× to 1.769×. The experimental filter was removed.

```powershell
scripts/benchmark-video.ps1 -Encoder $checksExe -Output $output -CameraDirectory $inputs `
    -SourceManifest scripts/second-held-out-camera-sources.psd1 -Scenes smallmouth,colorado-boat,rustic-falls `
    -Size 1280x720 -Frames 120 -KeyFrameInterval 30 -Quantizers 65,70,75,80 -CompareLibaom `
    -Crfs 12,16,20,24,28,32,36,40,44,48,52,56,60 -References 2 -KeyQuantizerDelta -12 `
    -BufferedGroup 6 -HierarchicalAnchors -AnchorQuantizerDelta -15 -AdaptiveLookahead 9 `
    -WideLocalMotion -RefineRegularMotion -RefineLargeMotion -FullResolutionMotionCost `
    -InterDeadZone 100 -LocalWarp -OverlapMotion -GlobalWarp -ExtendedKeySearch `
    -SearchBothPartitionReferences -SampledFilter -SwitchableFilter -OptimizeInterChroma -ReuseRepeats `
    -DeblockingStrength 12 -ChromaDeblockingStrength 12 -CdefStrength -2 -ChromaCdefStrength 4 `
    -LocalPartitions -LargeLocalPartitions -SkipSuperblocks -SplitTransforms -StreamChecks -DiscardDecoded
scripts/match-video-quality.ps1 -Scores (Join-Path $output 'scores.csv')
```

### Longer lookahead for textured footage

The optional texture rule keeps six-picture lookahead for quiet GOPs. For other GOPs it samples the luma Laplacian and selects ten-picture lookahead when the majority of sampled pairs cross the texture threshold. It uses Q+2 for displayed leaves, Q−46 for the final anchors and Q−22 for keyframes, where Q is the requested quantizer. Scene-cut checks can shorten the group. Add `-TextureLookahead` to the second reserved set command to select the rule.

On Rustic Falls, the longer lookahead reduced the matched-PSNR gap relative to the original adaptive rule at all four points. The following development figures combine the new waterfall encodes with the original Smallmouth and boat scores. Rerunning the latter two at Q80 confirmed that the texture option produced byte-identical files at that point. All three decoders agreed on all the rerun streams.

| Managed Q | Rustic Falls bytes | Rustic Falls YUV PSNR | Rustic Falls luma SSIM | Pooled PSNR ratio | Pooled SSIM ratio |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 65 | 9,167,233 | 43.773 dB | 0.996510 | 1.276× | 1.274× |
| 70 | 8,513,401 | 43.047 dB | 0.995870 | 1.284× | 1.290× |
| 75 | 7,945,004 | 42.309 dB | 0.995116 | 1.300× | 1.299× |
| 80 | 7,461,605 | 41.562 dB | 0.994239 | 1.328× | 1.330× |

Hierarchical coding can also emit explicit compound leaves with regular interpolation. The synthetic regression uses 288 compound blocks and matches both reference decoders. In a separate 14-picture trial on the boat, regular interpolation reduced the compound file from 8,578,793 to 7,946,011 bytes while PSNR changed from 40.281 to 40.273 dB. The same setting increased the waterfall file from 7,230,349 to 7,411,705 bytes while PSNR changed from 41.061 to 41.049 dB. The current compound mode and the stronger local single-reference mode use different encoder settings, so this trial leaves the preset unchanged.

The distance-weighted compound mode compares the AV1 distance-weighted blend with the equal blend on each candidate block. With `-CompoundResidual 5`, the generated blend fixture used 10,917 bytes compared with 20,650 for the equal-blend encoder. On the first 30 frames of the Colorado River boat and Elk Fire clips, the new mode saved 0.25% and 0.26% at Q80, with YUV PSNR changes of +0.006 and −0.0002 dB. Both reference decoders matched across these trials.

With regular interpolation, `-CompoundResidual 6` also tries both polarities of the AV1 difference-weighted mask. Its generated blend fixture used 11,522 bytes compared with 15,189 for mode 4. On the first 30 pictures of Elk Fire and the coastal survey, the four Q80 and Q90 comparisons saved 0.15–0.36%. The largest YUV PSNR change was −0.0045 dB. Both reference decoders matched these outputs. The mode remains optional.

### Third reserved camera set

The [source manifest](../scripts/third-held-out-camera-sources.psd1) pins three USGS public-domain clips that had not informed the texture rule. Use the same input preparation command and the second-set benchmark options with `-TextureLookahead`, the new manifest and scenes `chukchi-pilot,elk-fire-flow,topo-bathy`. Both encoders used 120 frames at 1280×720 and placed their keyframes at 0, 30, 60 and 90. The managed Windows x64 NativeAOT binary had SHA-256 `891687e5a7204cce4a814b860dfceed5cc40f8bf82e9af7a65eeffca831b7103`. Both reference decoders matched the managed pictures on all 12 encodes.

| Managed Q | Pooled PSNR ratio | Chukchi pilot | Elk Fire debris flow | California coastal survey | Pooled luma SSIM ratio |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 65 | 1.424× | 1.220× | 1.472× | 1.381× | 1.319× |
| 70 | 1.437× | 1.218× | 1.492× | 1.386× | 1.334× |
| 75 | 1.453× | 1.219× | 1.510× | 1.406× | 1.367× |
| 80 | 1.466× | 1.232× | 1.522× | 1.422× | 1.372× |

| Scene at Q75 PSNR | AV1Sharp keyframe bytes | Estimated libaom keyframe bytes | AV1Sharp predicted bytes | Estimated libaom predicted bytes | Excess bytes |
| --- | ---: | ---: | ---: | ---: | ---: |
| Chukchi pilot | 612,296 | 576,095 | 94,520 | 3,335 | 127,386 |
| Elk Fire debris flow | 674,492 | 695,800 | 4,805,676 | 2,933,910 | 1,850,458 |
| California coastal survey | 98,640 | 80,363 | 1,931,988 | 1,363,449 | 586,815 |

The third set misses the 1.25× transition target at all four points. In the equal-cadence low-delay control, pooled PSNR ratios were 1.005×, 0.999×, 0.999× and 0.983×. The luma SSIM ratios were 0.994×, 0.985×, 0.987× and 0.979×. Use `-Quantizers @() -CompareLibaom -LowDelay` with the same CRF sweep to reproduce that control.

### Comparing prediction structures per GOP

The optional `-CompareLookahead` mode also encodes a second prediction structure for each GOP. It keeps the alternate stream when it is smaller and its decoded YUV PSNR is within 0.1 dB of the original choice or higher. At Q75, it reproduced the Chukchi and Elk Fire streams byte for byte. It reduced the coastal survey from 2,032,100 to 2,012,328 bytes while PSNR rose from 45.325 to 45.351 dB and luma SSIM rose from 0.982782 to 0.982826. The pooled matched-PSNR ratio moved from 1.453× to 1.448× and the matched-SSIM ratio from 1.367× to 1.362×. Both reference decoders agreed across all three outputs.

On the first 30 Elk Fire pictures, the Q75 adaptive output used 1,128,968 bytes at 37.208 dB and 0.981541 luma SSIM. An independent quantizer sweep of ten-picture lookahead used an estimated 1,007,780 bytes at that PSNR and 1,080,970 bytes at that SSIM. The two savings were about 11% and 4%. The earlier GOP comparison missed this option because its alternate quantizer was fixed. `-TuneLookaheadQuantizer` tests an adjusted alternate quantizer and verifies the decoded PSNR before selecting the result.

On the full Elk Fire clip, the tuned comparison reduced Q75 from 5,481,640 to 5,248,178 bytes at 39.503 and 39.505 dB respectively. Luma SSIM fell from 0.984416 to 0.983524. At Q80 the file shrank from 5,112,073 to 4,913,909 bytes while PSNR rose from 39.148 to 39.161 dB and luma SSIM fell from 0.983106 to 0.982185. The Q75 pooled result across the three development scenes was 1.406× against libaom at matched PSNR and 1.362× at matched luma SSIM. All managed outputs in the comparison matched both reference decoders.

At Q75, the tuned Elk Fire file's mean luma-gradient error was 3.647 sample levels, down from 3.703 in the original managed encode. Its mean frame-to-frame error rose from 3.010 to 3.289. libaom CRF 30 measured 3.408 and 3.442 respectively, at 39.591 dB. The crops at pictures 24–26 show softening in the fine debris texture in both outputs. This inspection covers one motion boundary and three successive pictures.

On the same Elk Fire excerpt, `-InterAdaptiveQuantization 16` reduced Q75 from 1,128,968 to 1,111,976 bytes while PSNR rose 0.020 dB and luma SSIM fell from 0.981541 to 0.981042. On the coastal excerpt, Q80 with adaptive quantization used 207,655 bytes at 43.681 dB and 0.981980 luma SSIM. The earlier Q75 result used 208,718 bytes at 43.674 dB and 0.982369 luma SSIM. Both reference decoders matched. These short trials keep adaptive quantization optional.

An in-memory rerun of the fixed 480-frame suite measured a median of 353 fps on the current NativeAOT build and 404 fps on the older tenth-pass build. Each paired measurement uses five warmed runs per clip. The current build allocated about 16.6 kB less per decoded picture. The 13% throughput regression remains open.

A subsequent paired trial moved residual addition and bilinear interpolation into SSE2 for the legacy 8-bit path. The median rose from 353 to 365 fps across three sets of five warmed runs per clip. The four clip hashes matched byte for byte. The earlier 404 fps result remains above this measurement.

On the first 30 pictures of Elk Fire and the coastal survey, a trial used the previous displayed leaf as a reference for the next leaf in the same prediction branch. At Q99 it saved 0.55% and 0.50% respectively, with slightly higher PSNR and luma SSIM. Another trial saved entropy contexts on hidden references and loaded them into pictures predicted from those references. It saved 0.46% and 1.14% at Q99. The tested streams matched both reference decoders. Both trials remain outside the encoder path.

An offline search across the measured quantizer and prediction choices preserved both aggregate PSNR and luma SSIM. On the third set at Q75, it saved 0.72% on Elk Fire, 2.20% on the coastal survey and zero on Chukchi. The pooled reduction was 0.96%. Wider searches would need further encodes.

The optional `-ParallelGops 4` benchmark setting processes four independently decodable GOPs at once and writes them in timestamp order. On Skagit at Q80, the Windows x64 NativeAOT encode took 75 seconds compared with 282 seconds in the recorded serial run. On the coastal aerial at Q75 it took 282 seconds compared with 1,036 seconds. Each paired IVF file was byte-identical. These are single CLI timings, taken during other benchmark work.

### Fourth reserved camera set

The [source manifest](../scripts/fourth-held-out-camera-sources.psd1) pins three USGS public-domain clips chosen before comparing the tuned GOP rule. Use the same options as the third set with `-CompareLookahead -TuneLookaheadQuantizer`, the fourth manifest and scenes `aerial,marsh,skagit`. Both encoders used 120 frames at 1280×720 and placed keyframes at 0, 30, 60 and 90. The serial Windows x64 NativeAOT binary had SHA-256 `d97568dd2fdc3f7151850eb6b59d3afa6f20662bb8360f31e54b67501a26e470`. A four-worker binary with SHA-256 `7b9284b6179f120bcaa72bb9a4fcf62c483e657bf0d460c912db7721a844d3b6` reproduced the aerial Q75 and Q80 streams and the marsh and Skagit Q80 streams byte for byte. Both reference decoders matched the managed pictures on all 12 encodes.

| Managed Q | Pooled PSNR ratio | Coastal aerial | Marsh erosion time lapse | Underwater fish survey | Pooled luma SSIM ratio |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 65 | 1.377× | 1.399× | 1.304× | 2.541× | 1.420× |
| 70 | 1.388× | 1.418× | 1.307× | 2.695× | 1.431× |
| 75 | 1.407× | 1.450× | 1.315× | 2.768× | 1.457× |
| 80 | 1.425× | 1.489× | 1.320× | 2.845× | 1.463× |

The fourth set misses the 1.25× target at all four points. At Q75, 2.77 MB of the 2.87 MB pooled excess came from predicted packets. Counting frame payloads shows that libaom spent about 2.24 MB on hidden aerial references and 1.85 MB on hidden marsh references. AV1Sharp spent about 0.76 MB and zero respectively. AV1Sharp spent about 2.99 MB more on shown aerial pictures and 2.89 MB more on shown marsh pictures. The comparable Skagit difference was about 0.24 MB on shown pictures. The libaom counts interpolate the two CRFs that bracket each managed YUV PSNR.

In the equal-cadence low-delay control, pooled PSNR ratios were 1.078×, 1.068×, 1.064× and 1.051×. The luma SSIM ratios were 1.082×, 1.072×, 1.074× and 1.058× in the same Q order.

Increasing chroma quantization or applying a temporal filter to displayed pictures reduced the raw sizes on development excerpts. The associated loss in PSNR or luma SSIM absorbed the savings when quality was matched. A denser 29-picture hierarchy narrowly improved one coastal-survey comparison. On Elk Fire it cost about 4% more at matched PSNR. These trials left the preset unchanged.

A motion refinement trial rescored nearby vectors using the quantized residual and motion signalling costs. Against the same eighth-pixel encoder, it saved 0.31–0.34% on the 30-picture Elk Fire excerpt and 0.02–0.04% on the coastal excerpt, with small increases in PSNR and luma SSIM. The two Elk Fire encodes took about 45% longer. The tested streams matched both reference decoders, and the trial remains outside the encoder path.

An experimental frame could choose either local single-reference prediction or a stationary difference-weighted compound prediction. Using the same 32×32 partition trial settings, the first 30 pictures of Elk Fire used 1,379,018 bytes at Q90 compared with 1,396,503. Its YUV PSNR rose 0.044 dB and luma SSIM rose 0.000102. The coastal excerpt grew from 311,406 to 315,098 bytes with a 0.026 dB increase. Both reference decoders matched. These results leave the encoder preset unchanged.

An experimental reference built from a five-picture trimmed mean saved space on the 120-picture Skagit sequence. At Q75 its direct output used 328,023 bytes, with a decrease of 0.071 dB and 0.000128 luma SSIM from the adaptive preset's 361,291 bytes. Linear interpolation between the measured Q70 and Q75 background runs gives 338,171 bytes at the preset's PSNR and 337,401 at its luma SSIM. An adaptive trial that required both quality scores to meet the original GOP used 359,662 bytes at Q75, up 0.048 dB and 0.000099 luma SSIM. On the first 30 marsh pictures the direct background approach grew the file at matched quality. These variants remain experimental.

### Fifth reserved camera set

The [source manifest](../scripts/fifth-held-out-camera-sources.psd1) pins three USGS public-domain clips chosen before comparing any managed preset on them. The 120-picture extracts cover salmon in flowing water, a seafloor survey and a stationary thermal time lapse. The thermal source is 850×480 and is resampled to 1280×720. Use the same input preparation command and 30-picture keyframe cadence as the fourth set.

The fixed adaptive preset used the same settings as the fourth set. Both encoders placed keyframes at 0, 30, 60 and 90. The Windows x64 NativeAOT benchmark executable had SHA-256 `160bd38b918cba796bb976dfd5726e608cab3e5e7615f56640eef6ddc352538f`. Each ratio divides actual AV1Sharp bytes by the libaom bytes interpolated at the same score. Pooled ratios use the sums of those bytes across all three clips.

| Managed Q | Pooled YUV PSNR ratio | Clackamas River | Phosphorites survey | Thermal time lapse | Pooled luma SSIM ratio |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 65 | 1.436× | 1.405× | 1.636× | 1.492× | 1.526× |
| 70 | 1.452× | 1.420× | 1.640× | 1.527× | 1.523× |
| 75 | 1.467× | 1.432× | 1.645× | 1.562× | 1.542× |
| 80 | 1.484× | 1.452× | 1.656× | 1.564× | 1.582× |

The fifth set misses 1.25× at all four points under both metrics. At Q75, predicted packets accounted for 2,039,568 of the 2,152,152 excess bytes at the matched YUV PSNR. This includes 1,446,516 predicted bytes on Clackamas, 263,536 on phosphorites and 329,516 on thermal. The phosphorites and thermal encodes used fewer keyframe bytes than the matched libaom encodes.

The same AV1Sharp outputs used 0.937×, 0.923×, 0.910× and 0.889× the pooled bytes of libaom with lookahead disabled at matched PSNR. The luma SSIM ratios were 0.947×, 0.930×, 0.924× and 0.905×. The libaom control used the same keyframe positions and CRFs 12, 20, 24, 28, 32, 36, 40, 44, 48 and 56. This control measures the combined effect of libaom's temporal decisions. AV1Sharp still used its buffered preset.

On separate 640×360 development excerpts, disabling libaom's alternate references increased matched-PSNR bytes by 29.9% on Elk Fire and 36.2% on the coastal aerial. Disabling only its temporal noise reduction increased bytes by 12.6% and 2.0% respectively. Each estimate uses the two CRFs that bracket the same managed Q75 YUV PSNR. The normal libaom sweep did not bracket the Skagit PSNR target.

Motion-compensated filtering of AV1Sharp's hidden references saved 2.55% at matched PSNR and 2.37% at matched luma SSIM on the first 30 Skagit pictures downscaled to 640×360. The same setting saved 0.13% and 0.11% on Elk Fire and increased the coastal aerial by less than 0.1% under both measures. Raising the strength improved the PSNR result on Skagit and widened the regression on the coastal aerial. The trial used six-picture groups.

A paired 480-picture NativeAOT decode test measured median throughput of 385.6 fps before adding the SIMD four-point inverse transform and 402.3 fps after. The separate paired comparison against the tenth-pass build measured 429.1 fps for that build and 401.3 fps for the current one. The current build remains 6.5% slower in that comparison and reproduced the native output of the scalar path.

Keeping the most recent shown picture as a reference within the hierarchical branches saved 0.94% on Elk Fire, 0.43% on the coastal aerial and 1.82% on Skagit at the original Q75 YUV PSNR. Matched luma SSIM savings were 0.36%, 0.62% and 1.86%. The trial uses the first 30 pictures of each 720p source. All outputs match both reference decoders.

Use `-LeafReferenceSpan 6` to reproduce the rolling reference choice. It keeps the most recent shown picture available within the branch until the next hidden anchor is needed. The mode retains exact display of every referenced picture.

An offline search over all four GOP quantizers at Q65, Q70, Q75 and Q80 on the fifth reserved set saved at most 0.76% at the original Q75 PSNR, on Phosphorites. At Q70 the best PSNR saving was 0.60%, on the thermal time lapse. Clackamas had the same smallest file as the fixed choice at both PSNR targets. The finer trial that encoded independent leaf pictures at three quantizers reproduced the Elk Fire and coastal aerial files. On Skagit it saved 1.70% at Q80, with YUV PSNR rising 0.006 dB and luma SSIM rising 0.000027. Further trials will concentrate on prediction rather than distributing the same quantizers across GOPs.

### Mixed local and compound motion

The buffered mixed mode can select a single reference or two independently translated references per block. Both modes share the adaptive motion-vector and reference-index probabilities. Place it in a six-picture hierarchy using `-BufferedGroup 6 -HierarchicalAnchors -RegularFilter -LargeLocalPartitions -WideLocalMotion -CompoundResidual 6`. The trials also used an anchor quantizer delta of −15, luma and chroma deblocking strength 12, adaptive luma CDEF and chroma CDEF strength 4.

| First 30 pictures at 640×360 | Stationary compound saving at matched YUV PSNR | Local compound saving at matched YUV PSNR | Local compound saving at matched luma SSIM |
| --- | ---: | ---: | ---: |
| Elk Fire | 4.69% | 4.78% | 4.35% |
| Coastal aerial | 2.79% | 3.56% | 2.95% |
| Skagit | 4.38% | 4.41% | 4.22% |

These are interpolated against the same buffered single-reference encoder at Q85, with candidate brackets from Q75, Q85 and Q95. Both independent decoders and AV1Sharp returned identical native samples across the nine local compound encodes.

On the fifth reserved camera set at 720p, the same mixed configuration saved 0.93% on Clackamas River and 1.53% on the thermal time lapse at matched Q85 PSNR. Phosphorites grew 1.67%. The corresponding luma SSIM changes were 1.06% smaller, 1.48% smaller and 1.95% larger. Both reference decoders matched all three managed sweeps. The benchmark compares this option with the same six-picture buffered encoder using single-reference prediction. The normal libaom transition target still requires a stronger preset.

Changing the anchor quantizer delta from −15 to −42 in the mixed mode saved 3.17% on Clackamas, 2.67% on Phosphorites and 1.25% on thermal at the same Q85 PSNR targets. The matched luma SSIM savings were 3.52%, 3.92% and 1.98%. This fixed buffered configuration used 2.02–2.31× normal libaom's bytes across four PSNR targets, so the adaptive preset remained the better baseline.

The mixed encoder also accepts 32×32 compound blocks and can choose local warp or overlapped motion on single-reference blocks in the same picture. Across the three 640×360 excerpts, changing that configuration from fixed regular interpolation to per-block switchable interpolation saved 0.88% on Elk Fire and 1.79% on the coastal aerial at matched Q105 PSNR. Skagit grew 0.23%. At matched luma SSIM the changes were 0.80% smaller, 1.44% smaller and 0.16% larger. The trials used `-CompoundResidual 6 -BufferedGroup 6 -HierarchicalAnchors -LargeLocalPartitions -WideLocalMotion -AnchorQuantizerDelta -42 -EighthPel -FullResolutionMotionCost -SearchBothPartitionReferences -SplitTransforms -LocalWarp -OverlapMotion`. All 18 encodes matched both reference decoders.

Precomputing the luma interpolation weights used in compound motion search reduced the median encode time from 4.261 to 4.037 seconds on 12 coastal aerial pictures at 640×360. Five alternating Windows Release CLI runs followed warm-up. Every run produced the same file hash.

The wedge-mask trial changed matched-PSNR bytes by at most 0.11% across Elk Fire, the coastal aerial and Skagit. Adding 4×4 luma transform splits saved 0.15% on Elk Fire and increased bytes 0.44% on the coastal aerial and 3.00% on Skagit. Retaining both the nearest displayed picture and its preceding anchor changed matched bytes by under 0.05% on all three excerpts. All three experiments passed the same native-sample comparison with both independent decoders.

### Clackamas frame structure

The first 30 pictures of Clackamas use 1,127,162 managed bytes at 38.983 dB, with luma SSIM 0.976279. The frame headers show a keyframe and 29 directly displayed inter pictures. At CRF 32, libaom used 12 hidden references, 17 directly displayed inter pictures and 12 displays of existing references after the keyframe. The median signalled quantizer was 101 on its hidden references and 128 on directly displayed inter pictures. The managed inter pictures all used Q75. At the same PSNR, interpolation between the first 30 pictures of the CRF 28 and 32 encodes gives about 819 KB for libaom, including IVF overhead.

Some adjacent source pictures differed from one another by 0.04–0.37 mean squared sample levels. Reusing an earlier decoded picture on sufficiently similar input reduced the current preset's size by 1.23% at Q75, while PSNR fell 0.017 dB and luma SSIM fell 0.000177. A single-reference hierarchy spanning all 29 predicted pictures was larger than the fixed preset. It used 1,481,132 bytes at Q82 and 39.050 dB. Compacting near-identical source pictures within that hierarchy reduced it to 1,427,929 bytes and 39.027 dB. The expanded file retained the original 30 timestamps.

On 2,850 sampled luma blocks from changing pictures, extending an integer motion search from 32 to 64 pixels reduced prediction mean squared error from 44.82 to 37.03. The study allowed past and future source references at distances of one, two and four pictures. It sampled 16 positions per 16×16 block and used original rather than reconstructed references. An encoder trial searched downsampled reference pictures and refined the best candidates at full resolution. It reduced the compacted 29-picture hierarchy to 1,268,415 bytes at Q82 and 39.023 dB. Interpolating the original hierarchy's Q82 and Q94 results at 39.023 dB gives about 1.47 MB. The deeper hierarchy still exceeded the fixed preset.

Luma Wiener restoration improved the fixed Clackamas excerpt from 38.983 to 39.109 dB and luma SSIM from 0.976279 to 0.977015 at Q75, with 710 fewer bytes. In the smaller development excerpts, it changed matched-PSNR bytes by under 0.24%. Restoring all three planes saved 2.63% at matched PSNR and 2.58% at matched SSIM on Clackamas, interpolating the Q75 and Q77 results. Windows Release reproduced the Q77 file with the opt-in `-WienerRestoration` benchmark setting. Both reference decoders matched all completed trials.

On the three full fifth-set clips, we interpolated the opt-in Q75 and Q79 results at each clip's original Q75 quality and summed the estimated bytes. All encodes had 120 pictures and keyframes at 0, 30, 60 and 90. Both reference decoders and AV1Sharp returned identical planes for each file.

| Clip | Matched YUV PSNR saving | Matched luma SSIM saving | Bytes relative to libaom at matched PSNR | Bytes relative to libaom at matched SSIM |
| --- | ---: | ---: | ---: | ---: |
| Clackamas River | 1.41% | 1.44% | 1.412× | 1.458× |
| Phosphorites survey | 0.06% | 0.27% | 1.644× | 1.754× |
| Thermal time lapse | 0.99% | 0.68% | 1.546× | 1.819× |
| Pooled | 1.22% | 1.23% | 1.449× | 1.523× |

The Q75 encodes took 1.17–1.23× as long as the original runs. These are single-run times. The development result uses footage already measured with the fixed preset. It leaves the 1.25× target open.

Doubling the coefficient rate penalty in the mixed buffered preset increased matched PSNR bytes by 5.2–7.4% on Elk Fire and the aerial excerpt and by 0.5–5.4% on Skagit. A penalty 3.3× as large increased matched PSNR bytes on every excerpt. The original penalty stays in the preset.

On the three full fifth-set clips, raising the chroma quantizer by 12 with Wiener restoration reduced pooled bytes by 0.94% at matched PSNR and 2.54% at matched luma SSIM, compared with the original Q75 targets. Those outputs still used 1.453× and 1.503× normal libaom's bytes. The thermal clip saved 5.95% at matched luma SSIM. Combining wider and temporal motion search with restoration and chroma coefficient optimization in the 29-picture hierarchy still used about 11% more bytes than the original preset on the Clackamas excerpt at matched quality.

The deeper hierarchy remains experimental. The adaptive mixed-prediction trial was stopped after 22 minutes without a complete first GOP.

On 2026-12-18, a picture-reuse trial compared the previous decoded picture with the newly encoded candidate. It allowed up to 25% more squared error in luma and across all planes and bounded additional error within each 32×32 region before emitting a display-existing header. The fixed cadence kept all 120 timestamps and four keyframes per clip. Across the completed brackets, dav1d, libaom and AV1Sharp returned identical samples for every trial output.

| Clip | AV1Sharp bytes at matched Q75 PSNR | Saving over original preset | Saving over Wiener alone | Saving over original preset at matched luma SSIM |
| --- | ---: | ---: | ---: | ---: |
| Clackamas River | 5,066,496 | 2.71% | 1.32% | 2.44% |
| Phosphorites survey | 658,776 | 0.45% | 0.39% | 0.65% |
| Thermal time lapse | 882,960 | 0.99% | 0.00% | 0.68% |
| Pooled | 6,608,232 | 2.26% | 1.05% | 2.03% |

These are interpolated on the same three clips used to develop the preset. The pooled files use 1.434× libaom's bytes at matched PSNR and 1.511× at matched luma SSIM. The Q75 trial reused 34 Clackamas pictures, 37 Phosphorites pictures and zero thermal pictures. Across the full Q75 Clackamas clip, the minimum per-frame PSNR rose from 36.45 dB with Wiener alone to 36.69 dB with reuse. On the first 30 pictures at Q77, the minimum fell from 38.65 dB to 38.36 dB, with the 10th percentile changing from 38.67 dB to 38.68 dB. The option remains off by default.

The Windows Release CLI reproduced all three Q75 trial files byte for byte with `--reuse-similar-pictures 1 --wiener-restoration 1`. The benchmark script exposes the same settings as `-ReuseSimilarPictures -WienerRestoration`.

A separate Clackamas development trial used quantization matrices on inter DCT coefficients. Two settings saved roughly 3% at the original 30-picture PSNR target with Wiener enabled. Stronger weighting fell below the target at both quantizers tested. The lighter matrices gave a saving similar to the chroma quantizer adjustment.

On the first 30 pictures, an experimental 64×64 motion block with four 32×32 luma transforms used 0.43% more bytes on Clackamas and 2.21% more on thermal at matched Q75 PSNR with Wiener. At matched luma SSIM the increases were 0.20% and 3.52%. All verified brackets matched native samples through dav1d and libaom. The experiment remains outside the preset.

A spatial and motion prediction study sampled 4,350 blocks per clip. It compared two past source pictures through integer searches with a ±32-pixel coarse window and used original neighbouring samples for the intra modes. Allowing an intra and motion blend reduced sampled luma squared error by 19.61% on Clackamas, 23.48% on thermal and 18.89% on Phosphorites. These are prediction errors before quantization and signalling. At matched Q75 PSNR the regular-filter prototype saved 0.20% on the first Clackamas GOP and 1.66% on the first thermal GOP. Both reference decoders matched the completed brackets.

The adaptive-preset prototype passed the three-decoder check on the Clackamas excerpt. At Q75 it used 1,123,186 bytes at 39.122 dB, compared with 1,121,360 bytes at 39.128 dB for the Wiener preset.

On the thermal excerpt, the adaptive encoder tried a Q77 low-delay GOP and all three decoders rejected picture 10. Recording blend eligibility separately from affine motion candidates fixed the reference stack and all three decoders agreed across that GOP. The 30-picture adaptive Q74 and Q75 outputs also matched. At the Wiener preset's Q75 target of 46.047652 dB YUV PSNR, interpolation puts the blend prototype at 218,353 bytes, a 0.83% saving from 220,189 bytes. These clips informed the prototype. The next comparison needs longer clips and a fresh reserved set.

At the same baseline luma SSIM on thermal, the Q75 and Q76 bracket gives 217,831 bytes, a 1.07% saving. On Phosphorites, the Q75 and Q76 bracket gives 95,345 bytes at matched PSNR and 95,166 bytes at matched luma SSIM, compared with 95,347 bytes for the Wiener preset. All three decoders agreed across both brackets.

The corrected Clackamas prototype used 1,124,051 bytes at matched PSNR and 1,125,735 bytes at matched luma SSIM. These are interpolated from Q74 and Q76 against the same 1,121,360-byte Wiener result. Across the three 30-picture excerpts, the prototype used 0.06% more bytes at matched PSNR and 0.13% more at matched luma SSIM.

On the same thermal excerpt at Q75, adding wedge-shaped blends increased the file from 218,202 to 218,875 bytes. YUV PSNR rose from 46.044590 to 46.045737 dB, and luma SSIM rose from 0.992070 to 0.992094. All three decoders agreed on the wedge output. This single point leaves the matched-quality effect open.

A separate Q75 trial used the current entropy distributions to price the blend flag, mode and wedge index. Its 30-picture outputs matched all three decoders. It used 218,308 bytes at 46.038313 dB on thermal, 95,654 bytes at 45.955804 dB on Phosphorites and 1,122,366 bytes at 39.124350 dB on Clackamas. Those results leave the adaptive blend experimental. The implementation agent will prioritize stronger temporal prediction for the next size comparison.

### Selecting hidden reference positions

The hidden-reference trial compared the midpoint and its immediate neighbours as references within each buffered branch. It ranked positions by sampled prediction error with a four-pixel motion search. The Q75 trial reproduced all three 720p Wiener adaptive outputs byte for byte.

Forcing ten-picture buffered groups at 640×360 exposed the effect of the change. At the original Q75 YUV PSNR, the first 30 pictures used 4.28% fewer bytes on Clackamas and 0.45% fewer on thermal. Phosphorites grew 0.68%. At matched luma SSIM, the changes were 4.34% fewer, 0.32% fewer and 0.66% more bytes, respectively. All nine encodes matched across AV1Sharp, libaom and dav1d. The buffered trial remains outside the preset.

Allowing the buffered group to end up to two pictures earlier also reproduced all three 720p adaptive outputs byte for byte. With buffered groups forced at 640×360, combining the two reference searches saved 2.70% on Clackamas, 1.83% on Phosphorites and 0.81% on thermal at the original Q75 PSNR. The matched luma SSIM savings were 2.60%, 1.46% and 0.21%. All six encodes matched across the three decoders.

### Intra prediction inside predicted pictures

The prototype compares spatial prediction with motion compensation for a block, then estimates both reconstruction errors and coefficient rates. It can write intra and inter blocks in the same picture. A nine-picture generated clip with a temporary occlusion shrank from 11,586 to 10,593 bytes at Q70, with YUV PSNR changing from 25.521794 to 25.521662 dB. The three decoders agreed with transform splitting, global and local warp, overlapped prediction and restoration enabled.

On the three 30-picture 640×360 camera excerpts with loop filters disabled, this prototype saved 0.17% in pooled bytes at matched Q75 PSNR and 0.13% at matched luma SSIM. Clackamas saved 0.31% at matched PSNR. Phosphorites was effectively flat, and the thermal clip grew 0.36%. At 720p, the adaptive prototype used 0.04% more pooled bytes after interpolating its Q75 and Q76 results at the Wiener preset's Q75 YUV PSNR. All six 720p files matched across the three decoders. The implementation remains experimental.

### Sixth reserved camera set

The [source manifest](../scripts/sixth-held-out-camera-sources.psd1) pins three USGS public-domain clips chosen on 2026-12-18 before encoding with either benchmark preset. The 120-picture extracts cover an orbit around a quarry face, a fixed camera overlooking a rising glacial lake and a loggerhead turtle's underwater view. Use the same 30 fps and 720p conversion as the fifth set. [Quarry footage](https://www.usgs.gov/media/videos/uas-footage-marsh-felch-quarry-site-colorado) · [Glacial lake time lapse](https://www.usgs.gov/media/videos/hivis-captures-glacial-lake-rise-alaska) · [Sea turtle footage](https://www.usgs.gov/media/videos/sea-turtle-underwater-pov)

The fixed picture-reuse and Wiener preset missed the 1.25× target at all four matched YUV PSNR points. All 24 scene, metric and quality combinations had valid brackets. Each comparison uses the same 120-frame input and keyframes at 0, 30, 60 and 90. AV1Sharp, libaom and dav1d decoded each managed output to the same samples.

| AV1Sharp quantizer | Glacial lake at matched PSNR | Quarry at matched PSNR | Turtle at matched PSNR | Pooled PSNR | Pooled luma SSIM |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 65 | 1.127× | 1.359× | 1.345× | 1.294× | 1.408× |
| 70 | 1.093× | 1.372× | 1.351× | 1.290× | 1.429× |
| 75 | 1.102× | 1.386× | 1.363× | 1.300× | 1.459× |
| 80 | 1.112× | 1.418× | 1.363× | 1.315× | 1.447× |

At Q65, the quarry accounts for about 1.51 MB of the 2.49 MB excess at matched PSNR. Its hidden reference payloads account for 1.14 MB of that gap. The turtle clip spends about 1.26 MB more on displayed inter pictures and about 0.59 MB less on hidden references at matched PSNR. At Q75, the quarry spends about 0.98 MB more on hidden references, while the turtle clip spends about 1.15 MB more on displayed inter pictures. At Q80, the excess in those two categories is 0.98 MB and 1.10 MB respectively.

### Reference and quantizer follow-up on development footage

Changing the hidden-picture quantizer adjustment from −48 to −24 in ten-picture buffered groups saved 4.05% on the 640×360 marsh excerpt at matched PSNR. The aerial excerpt grew 2.09%, and Skagit was effectively flat. At matched luma SSIM, marsh saved 4.19% and Skagit saved 0.60%, while aerial grew 5.87%. All completed brackets agreed across AV1Sharp, libaom and dav1d.

On the three 640×360 low-delay excerpts from the fifth set, a prototype allocated more bits to regions expected to predict the next three source pictures. Compared with the existing spatial quantizer allocation at Q75, it saved 0.91% on Clackamas and 0.93% on thermal at matched PSNR. Phosphorites grew 1.07%. All three decoders agreed across the brackets.

Searching up to eight reconstructed pictures for a display reuse candidate reduced a generated 25-picture alternating clip from 20,800 to 19,652 bytes, with YUV PSNR falling 0.005 dB. The three 640×360 camera excerpts used the same bytes and decoded to the same samples as the two-reference baseline. Their reference slot numbers changed. The larger cache remains experimental.

In forced buffered groups, reusing each hidden reference's entropy context saved 4.19% on the Skagit excerpt at matched PSNR. Aerial was effectively flat and marsh saved 0.27%. Letting the encoder compare two more GOP structures and adjust their quantizers against measured reconstruction error saved 12.32% at matched PSNR on Skagit. Its Q75 output used 25,262 bytes at 45.633 dB, compared with 29,944 bytes at 45.587 dB for the baseline. This trial took 44.68 seconds versus 23.50 seconds. Interpolation between Q72 and Q68 estimates 27,992 bytes at the baseline's luma SSIM of 0.977618, a 6.52% saving.

The same search at Q75 reproduced the fixed preset byte for byte on the first 30 pictures of all three 720p clips from the sixth camera set. AV1Sharp, libaom and dav1d agreed on the decoded samples. These excerpts are now development inputs. The additional GOP search remains experimental.

| First 30 pictures, Q75 | IVF bytes, either setting | YUV PSNR | Luma SSIM |
| --- | ---: | ---: | ---: |
| Glacial lake | 534,223 | 42.160 dB | 0.979012 |
| Quarry | 1,038,171 | 38.259 dB | 0.974235 |
| Turtle | 337,506 | 47.464 dB | 0.988661 |

A separate probe fitted affine motion to each reconstructed reference using matches from the whole picture and from each half of the picture. It compared the best single model with the best pair, accounting for the translation candidates each would replace. Over all 36 hidden-picture evaluations in the quarry excerpt, including candidates the preset discarded, the best pair reduced sampled luma prediction error by 18.12% relative to the single-model option. The corresponding reductions were 0.16% for glacial lake and 2.01% for turtle. The probe measured squared error before residual coding and left the three encoded streams byte-identical.

On the first ten quarry pictures downscaled to 640×360, an encoder trial wrote both models when the probe predicted at least a 3% reduction in squared error. After correcting the chroma predictor to use eighth-pixel motion precision, the Q75 and Q76 streams matched the encoder reconstruction in AV1Sharp, libaom and dav1d. Interpolation between those two points put the trial 0.21% above the original Q75 bytes at matched PSNR and 0.19% above at matched luma SSIM. This forced buffered encode measures a short excerpt. The trial remains experimental.

On the first 30 quarry pictures at 720p, the corrected Q75 trial used two models on 11 of the 12 hidden pictures. Hidden payloads fell from 532,668 to 531,771 bytes, and payloads for directly displayed inter pictures rose from 260,545 to 261,807 bytes. The fixed preset used 1,037,188 bytes at 38.259 dB and luma SSIM 0.974232. Interpolation puts the trial at 1,036,116 bytes at matched PSNR using Q75 and Q76, and 1,038,212 bytes at matched luma SSIM using Q74 and Q75. All three decoders agreed across the four files, and every displayed picture matched an encoder reconstruction.

### Filtering, quantizing and displaying hidden references

These trials use the first 16 quarry and turtle pictures downscaled to 640×360. Each encode uses six-picture buffered groups and hierarchical references. The filter aligns up to three neighbouring source pictures on each side before blending them. Coarser hidden references raise the outer anchor quantizer by 16 and apply a smaller increase to each inner anchor according to its depth. The overlay trial can display a separately coded correction while continuing to predict from the filtered hidden reference.

| Change from the forced Q75 baseline | Quarry at matched PSNR | Quarry at matched luma SSIM | Turtle at matched PSNR | Turtle at matched luma SSIM |
| --- | ---: | ---: | ---: | ---: |
| Coarser hidden references | +7.67% | +6.36% | −0.23% | +0.02% |
| Motion-compensated filtering | +4.30% | +4.63% | +2.97% | +0.69% |
| Filtering and coarser quantization | +15.52% | +14.07% | +4.21% | +2.43% |
| Filtering and coarser quantization with overlays | +18.65% | +17.79% | +3.84% | +3.06% |

The percentages give the change in bytes after interpolation within each trial's quantizer sweep. All benchmark files matched the encoder reconstruction in AV1Sharp, libaom and dav1d. At Q75, adding overlay trials to the combined filter and quantizer setting added 1.25 seconds on quarry and 0.42 seconds on turtle in one encode per setting.

On the same excerpts without temporal filtering, inter quantization matrix levels 9 for luma and 13 for chroma saved 1.58% at matched YUV PSNR and 5.44% at matched luma SSIM on quarry when the keyframe quantizer could move with the inter quantizer. Holding the keyframe packet byte-identical across the sweep changed those results to a 1.42% increase at matched PSNR and a 0.60% saving at matched luma SSIM. On turtle the files grew 0.44% at matched PSNR and 0.47% at matched luma SSIM with the key quantizer varying as usual. AV1Sharp, libaom and dav1d matched every displayed reconstruction across the tested levels.

On the first 30 pictures at 720p, using level 13 for both luma and chroma saved 0.03% on quarry at either quality target and grew turtle by 0.52% at matched PSNR and 0.37% at matched luma SSIM. Levels 9 and 13 on quarry grew the file by 2.08% at matched PSNR and saved 2.90% at matched luma SSIM. These comparisons use the older experimental matrix encoder with the optional similar-picture reuse mode disabled on both sides. The matrix setting remains experimental.

The corrected Q75 preset spent most of its inter-picture tile bits coding residuals. The estimates use the arithmetic coder's symbol probabilities for each coded frame in the final stream.

| First 30 pictures at 720p | Coded frames | Tile bytes | Luma residual | Chroma residual | Motion | Partitioning | Skip flags |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Quarry hidden inter pictures | 12 | 532,059 | 88.97% | 2.33% | 7.43% | 0.76% | 0.10% |
| Quarry displayed inter pictures | 17 | 259,754 | 83.91% | 1.61% | 10.64% | 1.53% | 0.46% |
| Turtle displayed inter pictures | 29 | 322,377 | 75.94% | 8.09% | 13.29% | 0.84% | 0.47% |

An encoder trial compared the cost of coding a residual with the predicted error and signalling cost of skipping it after local motion search. It saved 0.54% at matched PSNR and 1.08% at matched luma SSIM on downscaled turtle. At 720p the turtle file grew 0.16% at matched PSNR and saved 0.10% at matched luma SSIM. On downscaled quarry with a byte-identical keyframe, it saved 0.94% and 2.11% respectively. At 720p, quarry grew 2.91% at matched PSNR and 0.21% at matched luma SSIM. The quarry trial needed the skipped blocks to use regular interpolation when their local vectors had fractional precision. With that correction, the encoder's displayed reconstructions and the three decoders agreed across the size comparisons.

### Alternative luma residuals

The encoder reoptimized two shorter coefficient sequences and chose among them and the original using reconstructed block error and estimated coding cost. On the first 16 downscaled quarry pictures, with a byte-identical keyframe, the trial saved 1.79% at matched PSNR and 1.84% at matched luma SSIM. On turtle it saved 0.25% and 0.46%. For the direct quarry comparison, at a PSNR difference of 0.017 dB, mean luma-gradient error moved from 4.857 to 4.875 and mean frame-to-frame error moved from 3.313 to 3.320 sample levels across the 15 predicted pictures.

A separate trial reoptimized the identity-transform candidate and compared its reconstruction and coding cost with DCT. On the same downscaled excerpts it saved 1.04% at matched PSNR and 0.36% at matched luma SSIM on quarry, and 0.44% and 0.62% on turtle. The encoder reconstructions and all three decoders matched across these comparisons.

On the first 30 quarry pictures at 720p, the shorter-sequence trial saved 1.52% at matched PSNR and 1.65% at matched luma SSIM using the Q73 and Q75 bracket. The runs took 298–299 seconds, compared with 278 seconds for the corrected fixed preset. AV1Sharp, libaom and dav1d agreed on the displayed pictures, and each picture matched an encoder reconstruction.

On downscaled quarry, enabling the shorter-sequence trial only on displayed pictures saved 1.54% at matched PSNR and 2.15% at matched luma SSIM. Enabling it only on hidden pictures saved 0.26% at matched PSNR and increased luma-SSIM-matched bytes by 0.07%. Reusing the hidden references' entropy contexts alongside the shorter-sequence search saved 0.44% at matched PSNR and increased luma-SSIM-matched bytes by 1.74%. On turtle that combination saved 1.15% and 1.77%, compared with 1.15% and 1.66% for context reuse alone.

On the 720p excerpts, restricting the shorter-sequence search to displayed quarry pictures saved 1.02% at matched PSNR and 1.80% at matched luma SSIM. Searching all inter pictures saved 0.07% at matched PSNR and 0.15% at matched luma SSIM on turtle and changed glacial lake by +0.25% and −0.01%. The mixed compound GOP trial selected the original streams on quarry and turtle and took 549 and 173 seconds respectively, about twice the fixed preset time in those runs.

### Refining local motion using the coded residual

After local motion search, a trial estimates the coefficient and vector cost and the reconstructed error of the winning vector, its four neighbouring fractional phases, and the nearest inherited vector. On each 720p excerpt below, the comparison includes the first 30 pictures and one keyframe. The Q74–Q76 points bracket the applicable baseline quality. Each displayed picture matched an encoder reconstruction, and AV1Sharp, libaom and dav1d agreed on the decoded samples.

| Scene and trial | Fixed Q75 bytes | Matched YUV PSNR bytes | Matched luma SSIM bytes |
| --- | ---: | ---: | ---: |
| Glacial lake, local refinement | 534,269 | 516,797 (−3.27%) | 515,101 (−3.59%) |
| Turtle, local refinement | 337,658 | 320,308 (−5.14%) | 323,650 (−4.15%) |
| Turtle, local refinement and low-delay CDF reuse | 337,658 | 318,597 (−5.65%) | 319,749 (−5.30%) |

At Q75, local refinement took 197 seconds on glacial lake and 105 seconds on turtle, compared with 187 and 85 seconds respectively for the fixed preset. These are individual runs. The turtle slowdown exceeded 20%, so the next timing comparison will use five warmed pairs. Trying only the inherited vector on downscaled turtle saved 2.88% at matched PSNR and 2.43% at matched luma SSIM, compared with 3.69% and 3.33% for the full check.

On the 720p quarry excerpt, local refinement alone changed Q75 from 1,037,188 to 1,038,475 bytes and raised PSNR by 0.010 dB. Adding the shorter-coefficient search only on displayed pictures saved 1.14% at matched PSNR and 1.92% at matched luma SSIM. Interpolation used Q74 and Q75. At Q75, the combined trial took 363 seconds compared with 278 seconds for the fixed preset. These are development results.

Five alternating, warmed in-memory pairs on the 30-picture 720p turtle excerpt reproduced the selected low-delay stream for each setting. The fixed path's median was 39.71 seconds, 0.756 fps and 4.984 GB allocated. Local refinement with CDF reuse measured 51.15 seconds, 0.587 fps and 5.017 GB allocated. The process peaked at 438 MB across both modes. Reference encodes were active during these measurements.

A separate encoder build caches the motion-vector stack across candidates and stops scoring a candidate when its running cost reaches the current best. It reproduced the trial files byte for byte on the 720p quarry, glacial lake and turtle excerpts. Five warmed in-memory turtle pairs in that build measured 30.56 seconds, 0.982 fps and 4.984 GB allocated for the fixed path, and 36.37 seconds, 0.825 fps and 5.011 GB allocated for the candidate. The process peaked at 432 MB. The candidate took 19.0% longer within this series. The machine’s workload differed from the earlier timing series.

Trying the first three legal NEWMV predictor indices in that cached search saved another 0.21% at matched PSNR on the 720p turtle excerpt. Matched luma SSIM bytes changed by 0.01%. At Q75, the glacial lake file changed from 516,050 to 515,620 bytes and gained 0.004 dB. All three decoders agreed with the encoder’s displayed reconstructions. The predictor-index trial remains experimental.

### Seventh reserved camera set

The [source manifest](../scripts/seventh-held-out-camera-sources.psd1) pins a flyover of a survey boat, a lava fountain time lapse and an underwater diver collecting samples. The timestamps and crop settings were set before running either encoder. The crop settings remove the original border on the boat and diver footage. Each clip contributes 120 I420 pictures at 1280×720 and 30 fps. Both encoders will use keyframes at 0, 30, 60 and 90. [USGS survey boat](https://www.usgs.gov/media/videos/beach-haven-nj-flyover) [USGS lava fountain](https://www.usgs.gov/media/videos/timelapse-video-episode-16-lava-fountaining) [USGS underwater sampler](https://www.usgs.gov/media/videos/handheld-underwater-suction-sampler)

The candidate uses the fixed preset with residual-based local motion refinement and low-delay CDF reuse across all three scenes. The options were fixed before the first candidate encode. Both managed encoders use Q65, Q70, Q75 and Q80. The comparison uses normal libaom with lookahead enabled and matches YUV PSNR and luma SSIM separately.

The fixed preset missed the 1.25× pooled matched-PSNR milestone at every point. The Q75 ratio was 1.256× on the survey boat, 1.444× on the lava fountain and 1.255× on the underwater sampler. All 12 managed files preserved the scheduled keyframes and decoded to identical samples in AV1Sharp, libaom and dav1d.

| Quantizer | Fixed at matched PSNR | Candidate at matched PSNR | Fixed at matched luma SSIM | Candidate at matched luma SSIM |
| ---: | ---: | ---: | ---: | ---: |
| 65 | 1.277620× | 1.251166× | 1.424528× | 1.397752× |
| 70 | 1.287067× | 1.260524× | 1.452607× | 1.424200× |
| 75 | 1.319775× | 1.290815× | 1.482057× | 1.451579× |
| 80 | 1.327388× | 1.300565× | 1.501292× | 1.471678× |

The candidate reduced the pooled ratios by about 2% across the four checkpoints. All four PSNR points remain above 1.25×. At Q75 it used 1.256× libaom's bytes on the survey boat, 1.374× on the lava fountain and 1.184× on the underwater sampler at matched PSNR. All 12 outputs preserved the scheduled keyframes and matched all three decoders.

From Q65 through Q75 the managed candidate selected low delay on all three clips. At Q75, libaom spent an estimated 1.90 MB on hidden references for the survey boat and 0.80 MB for the lava fountain at matched PSNR. AV1Sharp used 0.82 MB and 0.69 MB more total frame payload on those two clips, respectively.

Against libaom with lookahead disabled, the same candidate files used 1.017×, 1.011×, 1.019× and 1.010× at matched PSNR. At matched luma SSIM the ratios were 1.058×, 1.057×, 1.069× and 1.053×. The control kept the same input and keyframe schedule. The milestone uses normal libaom with lookahead enabled.

```powershell
$camera = 'artifacts/seventh-camera-holdout-20261218'
$entries = Import-PowerShellDataFile 'scripts/seventh-held-out-camera-sources.psd1'
New-Item -ItemType Directory -Force $camera | Out-Null
foreach ($scene in $entries.Keys) {
    $item = $entries[$scene]
    $video = Join-Path $camera "$scene.mp4"
    $raw = Join-Path $camera "$scene.yuv"
    if (!(Test-Path -LiteralPath $video)) {
        curl.exe -fLsS $item.Source -o $video
        if ($LASTEXITCODE) { throw "USGS download failed for $scene" }
    }
    if ((Get-FileHash -LiteralPath $video).Hash -ne $item.DownloadSHA256) {
        throw "Unexpected source video for $scene"
    }
    if (!(Test-Path -LiteralPath $raw)) {
        ffmpeg -v error -nostdin -n -ss $item.StartSeconds -i $video -frames:v $item.Frames `
            -vf $item.VideoFilter -an -f rawvideo $raw
        if ($LASTEXITCODE) { throw "Could not extract pictures for $scene" }
    }
    if ((Get-FileHash -LiteralPath $raw).Hash -ne $item.SHA256) {
        throw "Unexpected benchmark input for $scene"
    }
}
```

On 2026-12-18, five paired Windows x64 NativeAOT decode runs across the same 480 fixed pictures measured median throughput of 401.2 fps for the build with sequence orientation and wrapped reference selection and 435.8 fps for the tenth-pass build. The newer build was 7.9% slower in this comparison.

### Why the survey boat and lava fountain stayed in low delay

These are development trials on scenes already used in the seventh reserved set. The test re-encoded the first 30 pictures of each 720p source with one keyframe. The GOP selector measured decoded YUV squared error for each trial, then tried two quantizer offsets for its textured hierarchy. Both offsets together bracketed the Q75 low-delay PSNR. Interpolating bytes between those points gives the following estimates.

| Scene | Low-delay bytes | Textured hierarchy at matched YUV PSNR | Change |
| --- | ---: | ---: | ---: |
| Survey boat | 977,023 | 1,021,823 | +4.59% |
| Lava fountain | 679,468 | 712,301 | +4.83% |

The smallest textured files lost 0.74 dB on the boat and 0.16 dB on the fountain. Both exceeded the selector’s 0.1 dB allowance. Trying a lighter ten-picture hierarchy and a fourteen-picture hierarchy also returned the low-delay streams byte for byte.

A separate test downscaled the first 16 pictures to 640×360. The rolling structure used one hidden reference per eight-picture group and retained the most recent displayed picture for prediction. Reusing the entropy context of that displayed picture saved 0.59% on both clips at matched PSNR within the rolling structure. The table compares each structure with the Q75 low-delay files using measured brackets.

| Scene | Rolling, PSNR | Rolling with CDF reuse, PSNR | Rolling, luma SSIM | Rolling with CDF reuse, luma SSIM |
| --- | ---: | ---: | ---: | ---: |
| Survey boat | +4.26% | +3.65% | +1.38% | +1.55% |
| Lava fountain | +1.35% | +0.75% | +1.19% | +0.50% |

Allowing the selector to try rolling references in groups of eight and twelve, hierarchical CDF reuse, or mixed local and compound prediction returned the same low-delay streams at 640×360. Each final stream decoded identically in AV1Sharp, libaom and dav1d. Every displayed picture matched an encoder reconstruction, including those in the forced rolling streams used for the table.

On those 16-picture excerpts, disabling alternate references in libaom while keeping lookahead enabled increased matched-PSNR bytes by 10.45% on the boat and reduced them by 2.65% on the fountain. The boat’s rolling managed stream spent about 50 KB on hidden frames and 133 KB on directly displayed inter frames. Normal libaom spent about 89 KB and 35 KB respectively at the same PSNR. On the fountain, displayed inter frames used about 75 KB in managed low delay and 51 KB in the libaom run with alternate references disabled. These are interpolated frame OBU payloads, with keyframes and show-existing headers counted separately.

Seeding motion search with vectors projected from the hidden anchor changed matched-PSNR bytes by less than 0.01% on each excerpt compared with rolling CDF reuse alone. Matched luma SSIM bytes fell by 0.28% on the boat and 0.08% on the fountain.

The full 120-picture, 720p rerun kept libaom’s lookahead enabled and set FFmpeg’s `-auto-alt-ref 0`. It preserved the four scheduled keyframes on each clip. The matched Q75 results distinguish the cost of hidden references from the remaining displayed-frame gap.

| Scene | AV1Sharp / normal libaom at matched PSNR | AV1Sharp / libaom without alternate references at matched PSNR | Excess displayed inter payload against libaom without alternate references |
| --- | ---: | ---: | ---: |
| Survey boat | 1.256× | 1.126× | 0.374 MB |
| Lava fountain | 1.374× | 1.364× | 0.638 MB |
| Underwater sampler | 1.184× | 1.186× | 0.069 MB |
| Pooled | 1.291× | 1.206× | 1.082 MB |

Across all three clips, the matched luma SSIM ratio moved from 1.452× to 1.248× when alternate references were disabled. The lava fountain still accounted for 59% of the remaining displayed inter payload excess at matched PSNR. No hidden frames appeared in the libaom streams used for those PSNR brackets.

On the lava fountain, all 116 managed inter frames signalled base quantizer 75. At the two libaom bracket endpoints, the median inter base quantizer was 93 at CRF 24 and 109 at CRF 28. The managed file spent more on displayed inter frames throughout the four GOPs. The largest single-frame excess was 10.9 KB, on picture 29. These quantizer indices are frame-header values and do not account for block-level adjustments.

An instrumented encode reproduced the first 30-picture managed file byte for byte. Of its 639,905 inter tile bytes, the estimated syntax costs were 83.04% luma coefficients, 7.92% chroma coefficients and 7.07% motion. The coefficient estimates use the encoder’s entropy model.

Simulating entropy adaptation while pricing the existing residual choices reproduced the Q75 file byte for byte. On the 640×360 excerpt, enabling directional inter transforms saved 0.05% at matched PSNR and 0.53% at matched luma SSIM. The directional streams also matched the encoder reconstruction in all three decoders.

### Pricing luma coefficients and split transforms

On the first 16 lava fountain pictures at 640×360, changing the luma coefficient rate weight moved the two quality measures in different directions. With a fixed keyframe, halving the weight increased matched-PSNR bytes by 0.87% and reduced matched luma SSIM bytes by 2.55%. Doubling or quadrupling the weight increased matched bytes under both measures. Revisiting the luma levels in forward scan order increased matched bytes by 0.51% at PSNR and 0.37% at SSIM. Trying two additional starting level sets produced the same Q75 stream as the control.

Halving the rate weight only for low-frequency luma coefficients saved 0.11% at matched PSNR and 0.33% at matched luma SSIM. Applying it only to higher frequencies increased matched-PSNR bytes by 1.43% and reduced matched luma SSIM bytes by 1.97%. Two light source filters that modified luma by at most one or two sample levels increased matched bytes under both metrics on the fountain and survey boat.

The split-transform trial compared a single 32×32 luma transform with four 16×16 transforms while pricing each 32×32 motion partition. The encoder kept the motion vector fixed for the transform comparison. The following 720p trials use the first 30 pictures and hold the keyframe byte for byte. Each estimated size interpolates between encodes that bracket the control quality for that metric.

| Scene and trial | Low-delay Q75 bytes | Change at matched YUV PSNR | Change at matched luma SSIM |
| --- | ---: | ---: | ---: |
| Survey boat, split-transform pricing | 977,023 | −2.08% | −2.53% |
| Lava fountain, split-transform pricing | 679,468 | −0.64% | −0.67% |
| Lava fountain, half luma rate weight | 679,468 | +0.26% | −2.37% |
| Survey boat, split-transform pricing and half luma rate weight | 977,023 | −1.33% | −0.85% |
| Lava fountain, split-transform pricing and half luma rate weight | 679,468 | −1.23% | −3.98% |
| Underwater sampler, split-transform pricing and half luma rate weight | 104,942 | −1.63% | −1.18% |

Across the three excerpts, combining the two changes saved 1.31% at matched PSNR and 2.08% at matched luma SSIM. At Q75, split-transform pricing took 61.07 seconds on the fountain, compared with 59.00 seconds for the control. These are individual runs. The streams decoded identically in AV1Sharp, libaom and dav1d, and all displayed samples matched the recorded encoder reconstructions.

On the three full 120-picture seventh-set clips, split-transform pricing saved 1.24% at matched PSNR and 1.46% at matched luma SSIM against the previous motion candidate. At the new Q75 quality points, the pooled size was 1.270× normal libaom at matched PSNR and 1.425× at matched luma SSIM. The survey boat reached 1.228× at PSNR, the fountain reached 1.365× and the sampler reached 1.177×. The tests reuse scenes from the seventh set. All twelve keyframe packets reproduced the earlier hashes and all 360 displayed pictures matched the encoder reconstruction in AV1Sharp, libaom and dav1d.

The combined preset used 1.267161× normal libaom at the previous Q75 PSNR targets and 1.419799× at the previous luma SSIM targets. Its estimated pooled file size fell 1.83% and 2.19% respectively from the previous motion candidate. Both Q81 and Q89 encodes preserved all four keyframes byte for byte on each clip. All 720 displayed pictures matched in the three decoders and against the encoder reconstructions.

On the 640×360 excerpts, including split-transform costs when refining the final motion vector saved another 0.57% at matched PSNR on the fountain and changed the boat by less than 0.01%. Using the optimized luma levels to price partitions reproduced both Q75 files byte for byte with that additional motion refinement either on or off. Estimating the split syntax from the current entropy contexts saved another 0.26% at matched PSNR on the fountain and increased the boat by 0.18%. These trials are separate from the frozen preset.

### Switchable luma restoration

The experimental encoder can choose Wiener, self-guided restoration or no filter for each luma restoration unit. Chroma uses the existing Wiener path. The trial fits projection weights against the uncompressed source and checks each candidate with the same integer filter used by the decoder.

| First 30 lava fountain pictures at 720p | Bytes saved at matched YUV PSNR | Bytes saved at matched luma SSIM | Q75 encode seconds |
| --- | ---: | ---: | ---: |
| Wiener and single-radius self-guided choices | 0.51% | 1.00% | 65.56 |
| Wiener and single- or two-radius self-guided choices | 0.63% | 1.35% | 74.25 |

Both rows compare with the Wiener-only split-transform preset, which took 61.07 seconds at Q75. At 640×360, the two-radius trial saved 1.10% at matched PSNR and 1.69% at matched luma SSIM on the fountain. The survey boat changed by +0.03% and +0.20%. On the Q75 720p fountain trial, the bitstream contained 2,396 self-guided luma units, including 888 with two radii. All short trial outputs matched their encoder reconstructions in AV1Sharp, libaom and dav1d. The restoration trial is separate from the eighth-set preset.

Sliding the box-filter sample sums across each row reproduced the two-radius Q75 file byte for byte. The encode took 69.03 seconds compared with 74.25 seconds before that change. These are individual runs. The Windows Release video suite passed, including independent restoration checks.

### Eighth reserved camera set

The [source manifest](../scripts/eighth-held-out-camera-sources.psd1) pins three unused public-domain clips and records hashes for the downloads and prepared inputs. Each contributes 120 distinct I420 pictures at 1280×720 and 30 fps. The scenes show ducks feeding on shallow water, Kīlauea’s summit plume at dawn and a jet boat crossing the Salmon River’s China Rapid. [USGS Northern Shovelers](https://www.usgs.gov/media/videos/northern-shovelers-tranquil-waters) [USGS summit plume](https://www.usgs.gov/media/videos/october-17-2026-video-kilauea-summit-lava-fountaining-episode-55) [USGS Salmon River survey](https://www.usgs.gov/media/videos/salmon-river-redd-surveys)

The fixed low-delay preset uses the earlier local motion refinement and CDF reuse, split-transform costs for 32×32 motion partitions and half the luma coefficient rate weight. The four inter quantizers are 74, 79, 84 and 89. They are nine above the preceding sweep. The −21 key quantizer delta preserves the preceding key quantizers of 53, 58, 63 and 68. All clips use this configuration, with keyframes scheduled at 0, 30, 60 and 90. The normal libaom comparison keeps lookahead enabled and matches YUV PSNR and luma SSIM separately. The managed library SHA-256 is `47698A121AE8155B385E0C990570D6187EF7873AB69593EB6A9392295069E39C`. The inputs and preset were fixed before scoring.

The summit plume was the first clip to complete the baseline sweep. Its matched PSNR ratios at Q74, Q79, Q84 and Q89 were 1.822×, 1.836×, 1.874× and 1.879×. Matched luma SSIM ratios were 2.847×, 2.860×, 2.923× and 2.924×. All four managed streams matched both independent decoders and preserved the scheduled keyframes.

At the Q84 PSNR point, the managed stream spent 512.8 KB on directly displayed inter pictures. Libaom spent an estimated 5.0 KB on those pictures and 137.2 KB on hidden frames. Both libaom encodes bracketing the PSNR target used 52 hidden frames. The pooled result still needs both remaining scenes.

At that same PSNR, libaom with lookahead enabled and alternate references disabled used an estimated 448.3 KB, compared with 377.6 KB for normal libaom and 707.7 KB for AV1Sharp. The comparison with libaom in low-delay mode was 839.0 KB. Its estimated keyframe payload was about 607 KB, compared with 193 KB for AV1Sharp. Both libaom controls, including the lookahead run without alternate references, spent less on displayed inter pictures than AV1Sharp.

On the first 30 plume pictures, 95.0% of sampled 16×16 regions had an inter-picture luma RMS difference of at most two sample values. The same test measured 45.5% on the survey boat and 22.3% on the lava fountain. Comparing the estimated cost of coding a residual with the cost of skipping it saved 7.10% at matched PSNR and 11.60% at matched luma SSIM on that plume excerpt. The trial preserved the frozen Q84 keyframe byte for byte through the quantizer sweep. All six trial streams matched their encoder reconstructions in AV1Sharp, libaom and dav1d. This development trial followed the frozen plume comparison.

On the full 120-picture plume clip, the Q77 skip trial used 663,946 bytes against the frozen Q84 file’s 707,733. PSNR fell by 0.0016 dB and luma SSIM rose by 0.000118. The 6.19% size difference is a direct comparison. The four keyframe packets were byte-identical, and all 120 displayed pictures matched the encoder reconstruction in all three decoders.

The Q76 result completed the PSNR bracket. Interpolated savings on the full plume clip were 6.15% at matched PSNR and 9.81% at matched luma SSIM. An adaptive trial enabled the skip decision when at least 85% of sampled 16×16 regions had an inter-picture luma RMS difference of at most two sample values. It enabled the decision on all 116 inter pictures of the plume and reproduced the Q77 skip file byte for byte. It enabled the decision on one inter picture of shovelers and on 20 inter pictures of the salmon rapids. At Q84 their files changed by less than 0.07% in size and 0.003 dB in PSNR. All three full streams preserved their keyframe packets and matched their encoder reconstructions in AV1Sharp, libaom and dav1d.

The completed eighth-set comparison exceeded the 1.25× target at all four points. All 12 managed streams preserved the scheduled keyframes and matched both reference decoders. Each comparison has measured libaom endpoints on both sides of the target quality.

| Inter quantizer | Pooled ratio at matched YUV PSNR | Pooled ratio at matched luma SSIM |
| ---: | ---: | ---: |
| 74 | 1.563152× | 1.889161× |
| 79 | 1.575589× | 1.942604× |
| 84 | 1.598995× | 1.997544× |
| 89 | 1.652056× | 2.056929× |

Shovelers accounted for 1.61 MB of the 2.57 MB pooled Q84 excess at matched PSNR. Normal libaom encoded 47 hidden pictures on that clip. Its estimated frame payload was 738 KB on hidden frames and 396 KB on directly displayed inter pictures. AV1Sharp used 2.76 MB on directly displayed inter pictures. The Q84 PSNR ratios were 2.024× for shovelers, 1.874× for the summit plume and 1.271× for the salmon rapids.

The Q84 controls kept the same input and keyframe schedule. With lookahead enabled, disabling alternate references narrowed the pooled PSNR ratio from 1.599× to 1.329×. With lookahead disabled, the ratio was 0.947×. The corresponding pooled luma SSIM ratios were 1.998×, 1.535× and 1.091×. The 1.25× milestone uses normal libaom with lookahead.

| Scene | Normal libaom | Libaom without alternate references | Libaom without lookahead |
| --- | ---: | ---: | ---: |
| Salmon rapids | 1.271× | 1.130× | 0.865× |
| Shovelers | 2.024× | 1.529× | 1.073× |
| Summit plume | 1.874× | 1.579× | 0.844× |

These are separate development trials on the first 30 pictures of completed benchmark clips. Fourteen-picture hierarchical lookahead with filtered references saved 13.25% at matched PSNR and 19.70% at matched luma SSIM on the summit plume. It saved 4.39% and 4.57% on shovelers. Pricing skip on both local and global motion blocks saved 8.99% and 13.17% on the plume. Retaining an older reference for four pictures saved 3.83% on shovelers at Q84, with PSNR rising by 0.036 dB. The keyframe packet stayed byte-identical across these 720p trials, and all displayed pictures matched the encoder reconstruction in AV1Sharp, libaom and dav1d.

On the full shovelers clip, the fourteen-picture filtered hierarchy used 3,061,916 bytes at 42.030958 dB and 2,886,904 bytes at 41.777358 dB. Interpolating to the frozen Q84 score of 41.798703 dB gives 2,901,634 bytes, an 8.59% reduction from 3,174,216 bytes. At Q84, retaining an older reference for four pictures used 3,087,512 bytes, a direct 2.73% reduction with PSNR 0.040 dB higher and luma SSIM 0.000219 higher. Both approaches preserved all four keyframe packets and matched the encoder reconstruction in AV1Sharp, libaom and dav1d. These runs reuse a benchmark clip for development.

On the full summit plume clip, the same hierarchy saved 10.68% at matched PSNR and 15.65% at matched luma SSIM from the frozen Q84 file of 707,733 bytes. The PSNR match uses Q94 and Q98 and the luma SSIM match uses Q98 and Q102. All three streams preserved the four keyframe packets and matched the encoder reconstruction in AV1Sharp, libaom and dav1d.

On the first 30 plume pictures, an experimental selector compared the low-delay encode with three filtered hierarchy trials. It chose 142,511 bytes instead of 163,006, a 12.57% direct reduction with PSNR 0.025 dB higher and luma SSIM 0.000149 higher. The keyframe packet remained byte-identical and all three decoders matched the encoder reconstruction. The comparison encodes each candidate and decodes it to measure error. It remains a development tool while a cheaper selection rule is evaluated.

The same selector cut 3.71% from the first shovelers group, with PSNR up 0.044 dB and luma SSIM up 0.000118. On the first rapids group it returned the low-delay file byte for byte. The full fixed-hierarchy rapids trial at Q90 used 14.52% more bytes than the frozen Q84 low-delay file while scoring 0.044 dB lower in PSNR and 0.000471 lower in luma SSIM. On full shovelers, adding the Q92 point measured a 9.56% saving at matched luma SSIM, interpolated from Q90 and Q92. All of these trials preserved the scheduled keyframe packets and matched decoded samples in AV1Sharp, libaom and dav1d.

A single-encode prototype samples adjacent luma pictures before each group, then uses the fraction of nearly unchanged blocks to choose its inter quantizer. It checks spatial detail and uses low delay on near-duplicates and on groups with widespread motion. At the frozen Q84 setting it reduced the full plume by 9.83% and the full shovelers clip by 6.00%, with higher scores on both. The rapids file stayed byte-identical.

| Scene | Frozen bytes | Selected bytes | YUV PSNR change | Luma SSIM change |
| --- | ---: | ---: | ---: | ---: |
| Salmon rapids | 2,981,409 | 2,981,409 | 0.000 dB | 0.000000 |
| Shovelers | 3,174,216 | 2,983,781 | +0.111 dB | +0.000435 |
| Summit plume | 707,733 | 638,184 | +0.023 dB | +0.000148 |

These are direct comparisons on the eighth-set clips. The twelve scheduled keyframe packets stayed byte-identical and all 360 displayed pictures matched the encoder reconstruction in AV1Sharp, libaom and dav1d.

On the full shovelers clip, using the same hierarchy without temporal filtering saved 10.86% at matched PSNR and 14.68% at matched luma SSIM against the frozen Q84 file. The matches use Q92 and Q94 for PSNR and Q94 and Q96 for luma SSIM. Selecting between filtered and unfiltered references based on motion saved 10.60% at matched PSNR on shovelers. On the full plume, testing skip on local and global motion within the filtered hierarchy saved 15.40% at matched PSNR and 23.03% at matched luma SSIM. The matches use Q81 and Q82 for PSNR and Q88 and Q90 for luma SSIM.

The motion rule kept the earlier turtle and Beach Haven excerpts byte-identical. On the first 30 bison pictures, it selected the unfiltered hierarchy and grew the file from 504,646 to 628,318 bytes with PSNR down 0.079 dB. A second encode serves as a check when the rule proposes a hierarchy. It kept the original bison output byte for byte and still accepted the smaller plume group. The check allows up to 0.1 dB lower PSNR and requires the hierarchy to use fewer bytes.

### Ninth reserved camera set

The [source manifest](../scripts/ninth-held-out-camera-sources.psd1) pins a drone view of biocrust plots, underwater coral sampling and a fixed webcam view of Yellowstone Lake. The three unused public-domain clips contribute 120 distinct pictures each at 1280×720. The coral source runs at 24 fps. Its test excerpt uses 120 consecutive source pictures retimed to 30 fps. Both encoders receive those same pictures. [USGS biocrust survey](https://www.usgs.gov/media/videos/mapping-biocrust-uas-technology-moab-utah) [USGS coral coring](https://www.usgs.gov/media/videos/coral-coring-usgs-scientists) [USGS Yellowstone Lake time lapse](https://www.usgs.gov/media/videos/time-lapse-yellowstone-lake-2019-2020)

The 2026-12-18 run froze the guarded selector before preparing these sources. Both encoders placed keyframes at 0, 30, 60 and 90. The managed library SHA-256 is `AE595F19839EFAA39A4812D3C3520445876978F7887EE7F082AB767C16347953`. All 24 quality matches have measured libaom endpoints on both sides. All 12 managed streams passed an independent keyframe and native sample check in AV1Sharp, libaom and dav1d. The pooled result exceeds the 1.25× target at each PSNR point.

| Inter quantizer | Pooled ratio at matched YUV PSNR | Pooled ratio at matched luma SSIM |
| ---: | ---: | ---: |
| 74 | 1.684661× | 1.802801× |
| 79 | 1.702713× | 1.803135× |
| 84 | 1.708609× | 1.823374× |
| 89 | 1.728716× | 1.829622× |

Biocrust used 2.077–2.274× normal libaom's bytes at matched PSNR and accounted for 72.5% of the Q84 excess. On coral coring, the four measured PSNR ratios range from 1.579× to 1.620×. Yellowstone Lake used 1.234–1.244×. At Q84, the guarded and eighth-set files were byte-identical on all three scenes.

At matched Q84 PSNR the packet estimates assign 2,008 KB of biocrust's excess to predicted pictures and 28 KB to keyframes. Normal libaom used 718 KB for hidden frames and 36 KB for directly displayed inter frames at that quality. AV1Sharp used 2,763 KB for directly displayed inter frames. On coral coring, the estimated excess was 376 KB for predicted pictures and 22 KB for keyframes. On Yellowstone Lake the corresponding amounts were 217 KB and 157 KB. Yellowstone's source repeats nearly identical pictures in groups of three despite the distinct sample hashes. Of the 116 inter packets, AV1Sharp used stored-picture displays on 73. The 40 packets with mean luma change at least two sample values used 1.64 MB.

With alternate references disabled in libaom and lookahead still enabled, the Q84 PSNR ratios were 1.603× on biocrust, 1.488× on coral coring and 1.204× on Yellowstone Lake. The pooled ratio was 1.446×. All matches use the same four scheduled keyframes and measured CRF30 and CRF34 endpoints.

On the first 30 Yellowstone pictures, using Q69 for the keyframe with adaptive quantization strength 16 saved 1.54% at matched PSNR and 1.96% at matched luma SSIM against the initial Q63 keyframe and Q84 inter setting. The matched estimates use inter Q82–83 for PSNR and Q83–84 for luma SSIM. On the final 30 coral pictures, estimated coefficient costs account for 89.59% of inter tile bytes. Searching directional transforms there saved 0.63% at matched PSNR and 0.46% at matched luma SSIM.

On the full Yellowstone clip, the Q69 keyframe setting saved 2.27% at matched PSNR and 2.79% at matched luma SSIM. The estimates use inter Q82–83 for PSNR and Q83–84 for luma SSIM. The scheduled keyframes stayed at 0, 30, 60 and 90. All 360 displayed pictures across the three trials matched the encoder reconstruction in AV1Sharp, libaom and dav1d.

Low-delay CDF reuse now works with intra-only refresh. A selected refresh discards the entropy state from the inter candidate so the next picture starts with the default context. A Windows Release regression test covers an inter picture before the refresh and two after it. Both reference decoders match, and all 168 existing IVF fixtures retained identical bitstream hashes. On the first 30 Yellowstone pictures the combined mode selected two intra-only refreshes and used 1.63% fewer bytes at Q84, with PSNR up 0.191 dB. The exhaustive refresh trial took 355 seconds against 69 seconds for the control. This is a direct comparison with other encodes active.

Interpolating Q84 and Q88 on that same excerpt puts the exhaustive refresh trial at 4.14% smaller at matched PSNR and 4.81% smaller at matched luma SSIM. Using the shorter intra search for refresh pictures kept the two refreshes and saved 3.24% at matched PSNR and 3.60% at matched luma SSIM. At Q84 it took 71 seconds. All streams matched through both reference decoders.

On the full 120-picture Yellowstone development clip, the shorter search saved 2.03% at matched PSNR and 2.19% at matched luma SSIM. Both estimates use the measured Q84 and Q88 streams with keyframe Q63. All four keyframe packets were byte-identical to the control at both settings. AV1Sharp, libaom and dav1d agreed on all displayed samples, and the decoded samples matched the encoder reconstruction. The shorter search is available through `--intra-only-refresh 2` and the benchmark script's `-FastIntraRefresh` switch. Windows Release and NativeAOT tests cover buffered refresh and low-delay refresh with CDF reuse and extended keyframe search. The 169 existing IVF fixtures reproduced their bitstream hashes. All 171 current fixtures matched between Release and NativeAOT.

The eighth-set and guarded builds decoded identical native samples from the fixed 480-frame suite. Three alternating Windows Release pairs used five warmed in-memory runs per clip. The pooled median was 610.1 fps for the eighth-set build and 598.8 fps for the guarded build. The individual measurements ranged from 540.7 to 612.7 fps with other encodes active. Mean managed allocations were 73,135 and 73,159 bytes per frame.

### Biocrust lookahead and reference choices

Each row compares the same 3,722,462-byte AV1Sharp Q84 stream with libaom on the 120-picture clip. The comparisons use measured CRF endpoints on both sides of each quality target and keyframes at 0, 30, 60 and 90. Each libaom change was tested separately.

| libaom setting | AV1Sharp/libaom at matched YUV PSNR | AV1Sharp/libaom at matched luma SSIM |
| --- | ---: | ---: |
| Normal | 2.208× | 2.507× |
| Alternate references disabled | 1.603× | 1.717× |
| Lookahead limited to four pictures | 1.468× | 1.555× |
| Lookahead disabled | 0.940× | 0.965× |
| Warped and global motion disabled | 2.128× | 2.410× |
| Temporal motion-vector prediction disabled | 2.215× | 2.508× |
| Temporal dependency modelling disabled | 2.311× | 2.194× |

libaom's CRF34 stream used a reference hierarchy spanning the 30-picture group. It coded 50 hidden reference pictures at a median base quantizer of 108 and 70 directly shown pictures at a median of 136. Within those 120 displays, 46 reused stored pictures. The four keyframes had a median quantizer of 68. The AV1Sharp control used Q84 for inter pictures. The longer AV1Sharp hierarchy trials keep the first decoded keyframe identical to the control at Q63.

On the first 30 pictures, the 29-interval filtered single-reference trial at Q88 used 1,240,393 bytes, up 12.1%, while PSNR fell from 38.213 to 37.916 dB. The shorter 14-picture trial at Q92 saved 0.59% by allowing compound prediction on hidden midpoint anchors, with PSNR up 0.003 dB against the same filtered hierarchy with single-reference anchors. Both were below the low-delay control's PSNR and luma SSIM. Widening local motion search and testing two regional affine models each changed size by about 0.3% at Q84, with PSNR within 0.005 dB of the control.

The full-group compound trial with reference-slot CDF reuse used 11.40% more bytes at matched PSNR on the first 30 pictures, interpolating Q85 and Q89. Neither endpoint reached the control's luma SSIM. At Q85, CDF reuse raised PSNR by 0.008 dB and added 1,565 bytes compared with the same compound hierarchy without reuse. AV1Sharp, libaom and dav1d decoded the same samples. The CDF changes remain experimental.

AV1Sharp spent an average of 40.6 KB on biocrust's predicted pictures at indexes divisible by four. Those 28 pictures accounted for 41.6% of the predicted packet bytes among the 114 pictures sampled. The other three positions averaged 16.4–19.9 KB. On the expensive pictures the average absolute luma difference was 4.79 sample values from the previous source picture and 3.47 from the following one.

Aligning hidden midpoint references with that four-picture cadence saved 5.51% at matched PSNR against the unaligned Q89 hierarchy and 6.04% at matched luma SSIM against the unaligned Q83 hierarchy on the first 30 pictures. At the higher quality of the low-delay control, the aligned hierarchy used 13.77% more bytes at matched PSNR and 19.57% more at matched luma SSIM. Short groups with one hidden reference every four pictures used 1.57% fewer bytes at matched PSNR and 1.40% more at matched luma SSIM. Allowing the anchor filter to use up to three pictures from the following group raised the short-group estimates to 0.32% and 4.27% above low delay. Both short-group comparisons interpolate Q83 and Q89. All of these trials matched the encoder reconstruction in AV1Sharp, libaom and dav1d.

Giving the expensive phase finer quantization worked better on the same excerpt. The low-delay trial reduced the inter quantizer by 12 at display indexes divisible by four and raised it by 4 on the other inter pictures. It saved 7.51% at matched YUV PSNR and 9.50% at matched luma SSIM. The matches use Q84 and Q88 for PSNR and Q88 and Q90 for SSIM. All three streams kept the first keyframe byte-identical and matched the encoder reconstruction in all three decoders. At the near-match Q88 point, the lowest per-picture PSNR fell from 37.76 to 37.53 dB, while the mean for the expensive phase rose from 38.08 to 38.80 dB. Reversing the offsets added 4.71% to the Q84 file and lowered PSNR by 0.008 dB. A separate source-only cadence probe found this phase in all four biocrust GOPs and selected no phase in the four coral or four Yellowstone GOPs. The probe was tuned on the ninth set and requires testing on unused footage.

Increasing the offsets to −18 and +6 saved 10.90% at matched PSNR and 14.49% at matched luma SSIM on the same excerpt. Both estimates use the Q88 and Q92 endpoints. The keyframe remained byte-identical and the three decoders matched the encoder reconstruction. On the six earlier seventh- and eighth-set clips, the source-only cadence probe selected two of 24 GOPs. Generated four-picture patterns selected the expected phase across keyframes, and the static and three-picture patterns disabled the adjustment.

The two selected GOPs gave different results with the moderate offsets. At Q84, shovelers used 1.66% fewer bytes with PSNR up 0.164 dB, and lava fountain used 0.69% more with PSNR down 0.036 dB. These are direct comparisons at the same quantizer. AV1Sharp, libaom and dav1d agreed on the decoded samples in both cases.

On the full biocrust clip, the moderate offsets saved 8.88% at matched PSNR and 10.71% at matched luma SSIM. The Q88 source-only detector recovered the same stream as forcing the measured phase. The stronger offsets saved 12.65% at matched PSNR and 16.24% at matched luma SSIM, which brought the PSNR ratio against normal libaom to 1.928×. The PSNR match uses Q90 and Q93, and the SSIM match uses Q93 and Q96. At Q93 the stronger mode used 14.05% fewer bytes with PSNR down 0.052 dB and luma SSIM up 0.000717. The lowest per-picture PSNR fell from 37.76 to 36.87 dB, and 29 of 120 pictures lost more than 0.5 dB. All four keyframe packets reproduced their hashes, and AV1Sharp, libaom and dav1d matched the encoder reconstruction.

The four-picture reference groups saved 12.97% at matched PSNR and 10.40% at matched luma SSIM on the full clip, using Q89 and Q92 for PSNR and Q86 and Q89 for SSIM. Choosing among already encoded GOPs after scoring each one saved 12.30% over low delay with PSNR up 0.114 dB and luma SSIM up 0.000615. The selected GOPs included three short reference groups and one group with stronger quantizer offsets. The independently joined stream kept keyframes at 0, 30, 60 and 90. All three decoders matched the selected native samples. This comparison measures the result of searching multiple completed encodes.

Giving the four-picture reference groups a −24 hidden-reference quantizer offset saved 21.82% at matched PSNR and 20.94% at matched luma SSIM on the full biocrust clip. The matches use Q98 and Q100 for PSNR and Q95 and Q98 for luma SSIM. The matched PSNR ratio against normal libaom was 1.726×. At Q98 the file was 21.03% smaller with PSNR up 0.030 dB and eleven pictures losing more than 0.5 dB. Selecting among measured GOPs with the same or higher GOP PSNR and luma SSIM and a 0.5 dB per-picture limit saved 14.21%. The resulting 120-picture stream raised PSNR by 0.200 dB and luma SSIM by 0.001209. Its worst per-picture drop was 0.390 dB. AV1Sharp, libaom and dav1d decoded the joined stream to the expected samples at all 120 positions.

The Q98 stream put 1,642 KB into 30 hidden reference pictures and 338 KB into 86 directly displayed inter pictures. At the original Q84 PSNR target, normal libaom's interpolated payload was about 718 KB for hidden pictures and 36 KB for directly displayed inter pictures. The remaining difference is concentrated in the hidden references.

The automatic short-reference trial at Q84 saved 13.95% on the full biocrust clip, with PSNR up 0.292 dB and luma SSIM up 0.002075. The largest per-picture PSNR loss was 0.395 dB. All 120 pictures matched the encoder reconstruction in AV1Sharp, libaom and dav1d. The four keyframe positions and their decoded samples matched the low-delay control. This development run took 1,700 seconds with other encodes active.

The shovelers GOP saved 5.06% at matched PSNR and 6.84% at matched luma SSIM with the moderate low-delay offsets. Four-picture reference groups with a −24 hidden-reference quantizer offset saved 16.58% at matched PSNR and 18.08% at matched luma SSIM on the same GOP. The estimates use the Q95 and Q98 endpoints and the original low-delay Q84 targets.

In the development preset, testing the four-picture structure under the 0.5 dB per-picture limit produced an 8.62% smaller shovelers GOP with PSNR up 0.358 dB. Using the worst picture's error to choose the next quantizer increased the shovelers saving to 13.22%, with GOP PSNR up 0.105 dB and a worst picture drop of 0.498 dB. Both trials kept the lava fountain GOP byte-identical.

The optional cadence quantizer now compares shorter GOPs against both the original GOP PSNR and a 0.5 dB per-picture loss limit. In the shipping CLI, it saved 3.62% on shovelers at Q84 with PSNR up 0.067 dB and a maximum per-picture drop of 0.281 dB. It reproduced the lava fountain control byte for byte. Single timed trials took 2.94× as long on shovelers and 2.03× as long on lava fountain, with other encodes running. The CLI benchmarks used the normal Release encoder settings instead of the separate development preset.

A separate trial assigned finer quantization to individual biocrust pictures where source change rose and then fell, independent of cadence. It saved 9.89% at matched PSNR and 12.32% at matched luma SSIM on the first 30 pictures. Across the full clip it saved 10.67% at matched PSNR and 14.02% at matched luma SSIM, using Q89 and Q92 for PSNR and Q92 and Q94 for luma SSIM.

Measuring reuse of each hidden reference region from up to three subsequent pictures changed its superblock quantizers without changing the displayed inter quantizers. On the shovelers excerpt, this saved a further 2.20% at matched PSNR and increased matched luma SSIM bytes by 0.19% against the same four-picture reference structure. All three decoders agreed across the measured brackets. This trial stays separate from the frozen tenth preset.

Moving the four-picture group boundaries two pictures later saved 2.54% on the first biocrust GOP at Q94. PSNR rose by 0.005 dB and luma SSIM fell by 0.000102. Hidden-picture payload fell from 545 KB to 541 KB and directly displayed inter payload fell from 207 KB to 185 KB. The shifted structure saved 15.83% at matched PSNR and 14.43% at matched luma SSIM against low delay on that GOP, using Q94 and Q97 for both matches.

On the full clip, shifted timing saved 18.80% at matched PSNR and 17.45% at matched luma SSIM against the Q84 low-delay control. Both estimates use the Q96 and Q98 encodes. The shifted files were 3.87% and 4.41% larger, respectively, than the corresponding matched estimates with the original timing. At Q98 the shift increased the number of pictures losing over 0.5 dB against low delay from 11 to 22 and increased the largest loss from 0.921 to 1.104 dB. All three shifted streams matched encoder reconstruction in AV1Sharp, libaom and dav1d, including the original decoded samples at all four keyframes.

A filter trial also blended from source pictures four positions away. On the first biocrust GOP, hidden payload fell from 541 KB to 495 KB at Q94. At matched quality around the filtered Q94 point, the file grew 1.15% by PSNR and 3.38% by luma SSIM compared with the original filter. Holding the three-picture future window in both controls, adding the four-picture neighbours still grew matched files by 0.86% and 1.71%. AV1Sharp, libaom and dav1d matched the encoder reconstruction on the measured camera streams. With the new filter disabled, the Windows Release video suite reproduced all 166 previous IVF hashes.

Another trial used a coarser hidden reference and could encode a separate correction when that reference was displayed. The generated stream exercised the correction and preserved the three scheduled keyframes. On the first biocrust GOP, the correction added 2.24% at matched PSNR and 2.36% at matched luma SSIM compared with the same coarser reference without correction. The matches use Q94 and Q97, with eight corrections in each endpoint. AV1Sharp, libaom and dav1d matched the encoder reconstruction for the generated and camera streams.

An experimental hidden anchor can also combine two earlier reference pictures using AV1's LAST and LAST2 pair. The generated test exercised that pair with independent local vectors and three scheduled keyframes. Its 27 decoded pictures matched the encoder reconstruction in AV1Sharp, libaom and dav1d. On the shovelers excerpt, the new prediction saved a further 1.41% at matched PSNR and 1.77% at matched luma SSIM against the four-picture structure with one past reference per anchor. Both matches use Q95 and Q98. The biocrust Q94 trial changed size by 0.05% at nearly identical quality. With the mode disabled, 166 existing IVF fixtures retained identical bitstream hashes in the Windows Release development builds. [AV1 specification](https://aomediacodec.github.io/av1-spec/)

### Tenth reserved camera set

The [source manifest](../scripts/tenth-held-out-camera-sources.psd1) pins three unused public-domain clips with 120 distinct pictures each at 1280×720. The Barter Island time lapse starts at 30 seconds, the Mud Creek drone excerpt at 18 seconds and the Canning River underwater excerpt at 24 seconds. The Canning River clip uses 120 consecutive source pictures retimed from 30000/1001 fps to 30 fps. [USGS Barter Island video](https://www.usgs.gov/media/videos/time-lapse-video-bluff-erosion-barter-island-alaska) [USGS Mud Creek video](https://www.usgs.gov/media/videos/uas-video-july-19-2017-mud-creek-landslide-big-sur) [USGS Canning River video](https://www.usgs.gov/media/videos/under-ice-habitat-canning-river-delta)

The frozen candidate adds four-picture groups with difference-weighted compound prediction, motion-compensated anchor filtering and a −24 hidden-reference quantizer offset to the ninth-set preset. It tests short groups in each GOP with at least 14 pictures. The source cadence probe can align the group boundaries. A trial requires fewer bytes, at least the incumbent GOP PSNR and a maximum 0.5 dB loss per picture. An additional quantizer trial uses both GOP and per-picture error to choose its offset. The AV1Sharp library SHA-256 is `C54328A517D96E90C610E143094C6BD9A25A19D70A0CE31D7530BA4C27BC8BED`. The 2026-12-18 run uses Q74, Q79, Q84 and Q89 with keyframes at 0, 30, 60 and 90. The previous preset also runs at Q84 on each source.

The candidate missed the 1.25× pooled PSNR target at all four points. Each result sums measured managed bytes and interpolated reference bytes across all three scenes. Every estimate is bracketed by libaom CRF26, CRF30 or CRF34.

| Managed quantizer | Bytes vs. libaom at matched PSNR | Bytes vs. libaom at matched luma SSIM |
| --- | ---: | ---: |
| Q74 | 1.488× | 1.615× |
| Q79 | 1.496× | 1.661× |
| Q84 | 1.514× | 1.674× |
| Q89 | 1.552× | 1.702× |

The candidate reproduced the Q84 Canning River control byte for byte. Across the four points, Canning River used 1.265–1.304× normal libaom's bytes at matched PSNR and 1.232–1.285× at matched luma SSIM. Barter Island used 1.526–1.583× and 1.602–1.671×. Mud Creek used 1.560–1.654× and 1.832–1.981×.

At Q84, the candidate used 2,208,335 bytes on Barter Island, 0.067% less than the previous preset. PSNR rose by 0.045 dB, luma SSIM rose by 0.000288 and the largest per-picture loss was 0.479 dB. On Mud Creek it used 3,320,164 bytes, down 4.43%, with PSNR up 0.053 dB, luma SSIM up 0.000388 and a maximum 0.169 dB picture loss. All twelve managed candidate files decoded with identical samples in AV1Sharp, libaom and dav1d. Each contained 120 displayed pictures and four scheduled keyframes.

At the Q84 PSNR target, AV1Sharp spent 1,700 KB on directly displayed inter pictures and 263 KB on hidden references on Barter Island. The corresponding libaom estimates were 330 KB and 897 KB. On Canning River, AV1Sharp spent 1,162 KB on displayed inter pictures and used no hidden references. The corresponding libaom estimates were 209 KB and 682 KB. On Mud Creek, AV1Sharp spent 2,345 KB on directly displayed inter pictures and 406 KB on hidden references. The corresponding libaom estimates were 361 KB and 1,121 KB.

Mud Creek accounted for 54% of the Q84 excess. With libaom alternate references disabled, AV1Sharp used 1.277× its bytes at matched Q84 PSNR. With lookahead also disabled, the ratio fell to 0.918×. The corresponding luma SSIM ratios were 1.431× and 1.008×. The largest absolute GOP excess on Mud Creek came from pictures 90–119, with 1,129,714 managed bytes against an estimated 789,679 for libaom at the same GOP PSNR.

On the first Canning River GOP, forcing retained groups of four, six or eight pictures gave files of 381–424 KB at 45.015–45.076 dB. The existing Q84 stream used 300 KB at 45.184 dB, with luma SSIM also higher than all three trials. An offline search on the full Q84 stream found no directly coded inter picture that could be replaced within 0.5 dB by another directly coded reconstruction up to eight timestamps away in the same GOP. The 31 stored-picture displays already in the stream were excluded as replacement candidates because they depend on earlier coded pictures.

An experimental six-picture group on Canning River could predict from the preceding displayed picture while keeping the hidden forward reference. At Q94 it selected that option six times. The Q94–Q96 brackets saved 15.02% against the fixed six-picture group at matched PSNR and 14.95% at matched luma SSIM. At Q94 the result was still 10.01% larger and 0.098 dB lower than the existing Q84 stream. On Barter Island at Q94 the four-picture version selected it once and saved 89 bytes at nearly identical quality. All three decoders matched the encoder reconstruction for the camera trials and the 27-picture generated test. With the experiment disabled, Windows Release reproduced all 166 previous IVF hashes.

### Reference spacing on Mud Creek

On the last GOP, the frozen AV1Sharp preset had no hidden references and spent 994 KB on the 29 displayed inter pictures. At both libaom endpoints around its PSNR, libaom used ten hidden references about three pictures apart and showed eight stored pictures. At CRF30, for example, it spent 362 KB on hidden frames and 130 KB on the 21 directly displayed inter pictures. These are coded frame payloads.

Using six-picture groups and offering the previous displayed picture as a reference increased bytes by 12.25% at matched PSNR and 11.05% at matched luma SSIM at the Q94 trial point. The previous displayed picture was never selected in the last GOP. Three-picture groups grew by 3.43% at matched PSNR and 2.29% by luma SSIM. Fourteen-picture compound groups also grew by 7.57% at the Q94 trial's luma SSIM. All three decoders matched the encoder reconstruction for these trials.

Spacing references every three pictures in a full-GOP hierarchy put ten hidden references into the same window. It increased bytes by 3.10% at matched PSNR and 2.78% at matched luma SSIM against splitting at the midpoint. The estimates use the Q94 and Q98 encodes and match the original hierarchy at Q94. With three-picture groups and a finer Q58 hidden reference, Q98 through Q112 changed matched PSNR bytes by −0.05% to +1.19% and saved 5.00–9.52% at matched luma SSIM against the frozen preset. Compared with the frozen Q84 file, one picture at Q98, six at Q104 and seventeen at Q112 lost more than 0.5 dB. The largest loss was 1.450 dB.

A separate experiment checks neighbouring compound motion vectors with the estimated residual and signalling cost before choosing the final prediction. On a generated 27-picture sequence, the trial saved 6.82% at matched PSNR and 6.88% at matched luma SSIM against the same three-picture reference spacing without refinement. Both estimates use the refined Q91 and Q95 files and the unrefined Q91 target. The two Q91 streams matched encoder reconstruction in AV1Sharp, libaom and dav1d. With refinement disabled, Windows Release reproduced all 166 previous IVF hashes.

On the Mud Creek GOP, the same search saved 1.06% at matched PSNR and 1.09% at matched luma SSIM against the full-GOP hierarchy with three-picture spacing. The Q94 encode took 159.20 seconds compared with 125.79 seconds in single runs alongside other encodes. The Q94 short-group version saved 0.87% against its unrefined control and used 2.40% more bytes than the frozen low-delay stream at matched PSNR. Its worst picture loss against the frozen Q84 stream was 0.385 dB. All 30 displayed pictures in each refined stream matched the encoder reconstruction in the three decoders.

Combining the search with the finer Q58 hidden reference saved 0.55% at matched PSNR and 8.45% at matched luma SSIM against the frozen preset at the Q104 trial point. At Q112 the file grew 0.11% at matched PSNR and saved 10.49% at matched luma SSIM. Five pictures at Q104 and seventeen at Q112 still lost more than 0.5 dB against the frozen Q84 stream. The largest losses were 0.982 and 1.401 dB, respectively, both on picture 91. All three decoders agreed with the encoder reconstruction.

The quality-limited trial retries a displayed picture at finer quantization when its measured error exceeds the corresponding frozen reconstruction by about 0.5 dB. All 30 displayed pictures stayed within 0.5 dB of the frozen Q84 stream in the Q104, Q112 and Q120 trials. The Q120 trial saved 1.48% at matched PSNR and 9.90% at matched luma SSIM, with a maximum per-picture drop of 0.492 dB. Coarser hidden references at Q64 and Q70 increased the matched-PSNR file by 0.22–1.20% against the frozen preset across the tested points. Applying spatial adaptive quantization to the Q64 hidden references also increased matched-PSNR bytes, by 0.25%.

Ending compound searches when their partial rate and distortion already exceed the best candidate reproduced the Q104 quality-limited file byte for byte. It took 164.18 seconds instead of 185.80 seconds in two single runs with other encodes active. On the generated 27-picture sequence, the median of five alternating Windows Release CLI pairs after one warm-up moved from 1.058 to 1.026 seconds, with every output hash identical. The Windows Release video suite also reproduced 166 existing IVF hashes.

On Canning River pictures 60–89, both Q64 hidden-reference trials kept all pictures within 0.5 dB of the frozen Q84 stream. At Q104 the file grew 4.19% by matched PSNR and 8.56% by matched luma SSIM. AV1Sharp, libaom and dav1d matched encoder reconstruction on the measured quality-limited streams from both scenes.

Starting each displayed picture near the quantizer used at the same position in the previous group reduced the number of pictures retried from 19 to 11 in two Mud Creek trials. With Q58 hidden references at Q120, matched PSNR bytes fell 0.99% against the frozen preset, compared with 1.48% without the starting estimate. With Q64 hidden references at Q112, the estimate saved 0.83% at matched PSNR and 9.90% at matched luma SSIM against the frozen preset. The corresponding guarded encode without the estimate grew 0.22% at matched PSNR and saved 5.31% at matched luma SSIM. The Q112 runs took 179.64 and 222.74 seconds, respectively, with other encodes active. Both estimated trials kept every picture within 0.5 dB of the frozen Q84 stream.

Increasing the starting margin from four to eight quantizer steps saved 1.19% at matched PSNR against the frozen preset with Q58 hidden references, with a maximum picture loss of 0.482 dB. Offering one more past anchor to each displayed picture kept the same byte count and reconstruction in this GOP. The additional reference was selected in the generated regression test, where all three decoders matched the encoder reconstruction.

Comparing a 32×32 compound block with its smaller partitions reduced the Q120 guarded Mud Creek file from 1,166,871 to 1,134,302 bytes. PSNR rose by 0.009 dB. Against the frozen preset, the trial saved 4.43% at matched PSNR and 12.52% at matched luma SSIM. The biggest individual loss against the frozen Q84 file was 0.480 dB and all three decoders matched the encoder reconstruction.

Across all 120 Mud Creek pictures, the same trial used 3,588,725 bytes at 40.049745 dB and 0.952467 luma SSIM. It saved 4.20% at matched PSNR and 8.19% at matched luma SSIM against the frozen AV1Sharp preset. It used 1.499× libaom's bytes at matched PSNR and 1.699× at matched luma SSIM. Each candidate GOP grew in a direct comparison with the frozen Q84 stream while producing higher PSNR. All pictures stayed within the 0.5 dB limit, and AV1Sharp, libaom and dav1d agreed on the joined file's 120 pictures and four scheduled keyframes.

A separate GOP selection test required fewer bytes, at least the frozen GOP's PSNR and the 0.5 dB per-picture limit. With Q61 hidden references on the last GOP, the selected full file used 3,301,156 bytes, down 0.57% from the frozen Q84 file, with PSNR up 0.033 dB. The matched savings were 1.45% at PSNR and 3.22% at luma SSIM. The selection kept the other three GOPs from the frozen file. All three decoders reproduced the selected 120 pictures.

On Canning River pictures 60–89, adding both 16×16 and 32×32 choices reduced the guarded Q104 file from 418,024 to 417,065 bytes with PSNR down 0.003 dB. It remained 4.03% larger at matched PSNR than the frozen preset.

On Mud Creek pictures 90–119, adding the 16×16 choice brought the saving against the frozen preset to 5.21% at matched PSNR and 13.29% at matched luma SSIM. The worst picture lost 0.488 dB. A single encode took 347.71 seconds, up from 288.78 seconds with the 32×32 search alone. The first GOP on Barter Island saved 3.44% at matched PSNR and 7.06% at matched luma SSIM with the 32×32 search. Three Barter Island pictures lost more than 0.5 dB.

A sampled prediction error check before the compound partition search reduced the Mud Creek encode from 347.71 to 272.29 seconds in single runs. It retained savings of 4.11% at matched PSNR and 12.34% at matched luma SSIM against the frozen preset and kept every picture within 0.5 dB. An exact squared-error check put the largest loss in the original Barter Island trial at 0.514 dB. A launcher error left several Barter Island trial options unset. The results here use corrected runs.

On the first Barter Island GOP, a minimum four-step quantizer adjustment on quality retries saved 3.95% at matched PSNR and 6.73% at matched luma SSIM. The worst picture lost 0.486 dB against the frozen Q84 stream. A tighter internal quality limit saved 3.85% at matched PSNR, with a maximum loss of 0.428 dB. A single-reference fallback also brought every picture within 0.5 dB and saved 3.63% at matched PSNR. All three decoders matched the encoder reconstruction for these trials.

On the full Barter Island clip, the four-step trial used 2,309,649 bytes at 43.635804 dB and 0.975906 luma SSIM. This saved 1.34% at matched PSNR and 4.60% at matched luma SSIM against the frozen AV1Sharp preset. The corresponding ratios against normal libaom were 1.532× and 1.566×. Compared directly with the frozen Q84 file, the candidate was 4.59% larger with PSNR up 0.214 dB. All 120 pictures stayed within 0.5 dB of Q84, and the three decoders agreed on all pictures and the four scheduled keyframes.

An experimental residual skip lets a compound block retain its coded motion and omit transform coefficients when the estimated cost is lower. The generated 27-picture trial matched the encoder reconstruction in AV1Sharp, libaom and dav1d. On Mud Creek it saved 5.36% at matched PSNR and 12.66% at matched luma SSIM against the frozen preset, with one picture losing 0.565 dB. [AV1 bitstream specification](https://aomediacodec.github.io/av1-spec/)

On Barter Island, the residual-skip trial saved 3.48% at matched PSNR and 7.58% at matched luma SSIM. Two pictures lost more than 0.5 dB. The 16×16 partition trial saved 3.27% at matched PSNR, with five pictures losing more than 0.5 dB.

Including split-transform costs when comparing compound partitions saved 5.46% by PSNR and 13.51% by luma SSIM against the frozen preset on the same Mud Creek GOP. Every picture stayed within 0.5 dB, with a maximum loss of 0.479 dB. This encode took 329.02 seconds in a single run. All three decoders matched the encoder reconstruction.

Combining that transform search with compound residual skip saved 4.81% at matched PSNR and 12.46% at matched luma SSIM on Mud Creek, with one picture losing 0.514 dB. Seeding the compound search by projecting a local vector toward the other reference saved 5.31% and 13.29% against the frozen preset, with one picture losing 0.508 dB. On Barter Island the projected seed saved 3.47% and 7.19%, with three pictures losing over 0.5 dB. AV1Sharp, libaom and dav1d matched the encoder reconstruction for these streams.

Using a fitted affine model to seed local compound vectors produced essentially the same rate and quality as the screened compound search on Mud Creek. The file used 1,138,525 bytes at 39.888 dB and kept every picture within 0.5 dB of Q84. It took 284.04 seconds in a single run, compared with 272.29 for the screened search.

An adaptive reference quantizer tested a coarser quantizer when a hidden reference was reconstructed well above its quality target. On the first Barter Island GOP, a 0.9 dB reserve saved 2.38% at matched PSNR and 7.36% at matched luma SSIM against the frozen preset. Its worst picture lost 0.471 dB. The fixed-reference trial saved 3.95% and 6.73%, respectively.

On the last Mud Creek GOP, the 0.9 dB reserve saved 6.18% at matched PSNR and 11.21% at matched luma SSIM, with a maximum picture loss of 0.479 dB. Lowering the reserve to 0.6 dB saved 5.74% and 9.68%, with a maximum loss of 0.492 dB. Against fixed-transform Q120, the 0.9 dB trial cut hidden payload from 766 KB to 676 KB and increased displayed inter payload from 218 KB to 257 KB. Both trials preserved the original keyframe and matched encoder reconstruction in all three decoders.

Starting each hidden reference near the previous reference's chosen quantizer reduced retries from ten to eight on the same GOP. The trial saved 6.18% at matched PSNR and 10.53% at matched luma SSIM against the frozen preset. Measured from the decoded samples, its worst picture lost 0.476 dB against Q84. All three decoders matched the encoder reconstruction. The single-run encode took 351.61 seconds, compared with 383.93 for the fixed starting quantizer. With the experiments disabled, all 166 video fixture hashes were unchanged.

On the last Shovelers GOP, the three-picture trial saved 19.93% at matched PSNR and 21.64% at matched luma SSIM against the frozen preset. One picture lost 0.502 dB against frozen Q84. Four-picture groups saved 23.13% and 25.57%, with two pictures outside the 0.5 dB limit and a worst loss of 1.562 dB on the final picture. At matched PSNR the two candidates still used 1.824× and 1.797× libaom's bytes. All three decoders matched the encoder reconstruction. The final single-picture group used the repeat path, which bypassed the experimental quality check. A generated 27-picture test exercised a retry in that path and matched the encoder reconstruction in all three decoders.

Tightening the three-picture trial's internal limit to 0.45 dB brought the largest measured loss down to 0.463 dB. The 522,857-byte stream saved 19.64% at matched PSNR and 21.23% at matched luma SSIM against the frozen preset. It used 1.826× libaom's bytes at matched PSNR. All three decoders agreed with the encoder reconstruction.

Across all four Shovelers GOPs, the tighter three-picture trial reduced the stream from 3,174,216 to 2,804,184 bytes, with YUV PSNR up 0.212 dB. It saved 15.40% at matched PSNR and 16.40% at matched luma SSIM against the frozen encoder. It used 1.684× libaom's bytes at matched PSNR and 2.454× at matched luma SSIM. All 120 pictures stayed within 0.5 dB of Q84, and all three decoders agreed on the samples and keyframes.

On the last GOP, applying the quality retry to the final single-picture group restored the four-picture trial to within 0.5 dB on every picture. It saved 21.89% at matched PSNR and 24.09% at matched luma SSIM against the frozen preset, with a worst loss of 0.476 dB. It used 1.819× libaom's bytes at matched PSNR. Its keyframe used 99 KB, compared with 100 KB for libaom CRF 30. Hidden and displayed inter payloads used 200 KB and 186 KB, compared with 117 KB and 52 KB for libaom. Those encodes were within 0.050 dB of each other.

Replacing the last four- and one-picture groups with three- and two-picture groups saved 21.96% at matched PSNR and 24.22% at matched luma SSIM against the frozen preset. The worst loss was 0.458 dB, and all three decoders matched the encoder reconstruction. The new schedule used 1.813× libaom's bytes at matched PSNR. It spent an additional 19 KB on hidden payload and saved 14 KB on displayed inter payload compared with the four-picture trial that kept a final singleton.

Using that four-picture trial for the final GOP brought the full clip down to 2,766,133 bytes, a direct reduction of 12.86% from Q84 with PSNR up 0.158 dB. It saved 15.64% at matched PSNR and 16.86% at matched luma SSIM against the frozen encoder. The libaom ratios were 1.686× and 2.451×. The three decoders agreed across all 120 pictures. This used an offline choice of the final GOP.

An offline selection of four-picture groups for the first and last GOPs and three-picture groups for the middle two saved 17.58% at matched PSNR and 18.85% at matched luma SSIM against the frozen encoder. That version used the revised final-group schedule and reached 2,697,459 bytes at 41.947145 dB, with all 120 pictures within 0.5 dB of Q84. All three decoders agreed. It used 1.649× libaom's bytes at matched PSNR and 2.394× at matched luma SSIM.

On the first GOP alone, four-picture grouping saved 15.42% against the frozen preset at matched PSNR, compared with 10.46% for the three-picture trial. The four-picture stream used 1.403× libaom's bytes at matched PSNR and stayed within 0.322 dB of Q84 on every picture.

The first-GOP quality sweep used the same offsets at four operating points. The higher-quality interpolation endpoint came from the frozen build after a byte-for-byte replay at Q74. AV1Sharp, libaom and dav1d agreed on all four streams.

| Frozen comparison quantizer | Saving at matched PSNR | Saving at matched luma SSIM | Libaom bitrate ratio at matched PSNR | Largest per-picture YUV PSNR loss |
| ---: | ---: | ---: | ---: | ---: |
| 74 | 15.22% | 15.74% | 1.341× | 0.343 dB |
| 79 | 15.05% | 15.70% | 1.371× | 0.253 dB |
| 84 | 15.42% | 16.58% | 1.403× | 0.322 dB |
| 89 | 16.59% | 17.65% | 1.427× | 0.401 dB |

Using four-picture groups throughout Shovelers produced a 2,610,873-byte stream, down 17.75% directly from Q84 with PSNR up 0.048 dB. It saved 18.56% at matched PSNR and 20.04% at matched luma SSIM against the frozen encoder. The libaom ratios were 1.642× and 2.384×. All four GOPs used the same settings, all 120 pictures stayed within 0.5 dB of Q84 and the three decoders agreed across the full stream.

The same four-picture settings saved 18.15% at matched PSNR and 18.61% at matched luma SSIM on the first Biocrust GOP. The 976,706-byte stream used 1.512× libaom's bytes at matched PSNR. Its worst picture lost 0.481 dB against Q84, and all three decoders agreed. The three-picture trial saved 18.02% at matched PSNR and one picture lost 0.504 dB. This transfer test used an earlier development clip.

Across Biocrust, the picture guard accepted three candidate GOPs and kept frozen Q84 for pictures 30–59. Picture 32 in the rejected candidate lost 0.521 dB. The selected stream used 3,235,183 bytes and saved 18.71% at matched PSNR and 18.78% at matched luma SSIM against the frozen encoder. It used 1.773× and 1.990× libaom's bytes at those quality points. All 120 selected pictures passed the 0.5 dB limit, and all three decoders agreed.

A third quantizer attempt and a single-reference fallback each brought picture 32 within the limit. The single-reference GOP used 705,333 bytes, compared with 705,788 bytes after the third quantizer attempt. Replacing the frozen GOP with the smaller retry produced a 3,090,232-byte stream at 38.499028 dB. It saved 24.10% at matched PSNR and 24.01% at matched luma SSIM against the frozen preset. Its libaom ratios were 1.648× and 1.848× using the original brackets. All 120 pictures passed the 0.5 dB limit and decoded identically in AV1Sharp, libaom and dav1d.

Closer libaom points put the full Shovelers and Biocrust matched-PSNR ratios at 1.660× and 1.665×. The luma SSIM ratios were 2.384× and 1.869×. The original source and keyframe cadence matched. The nearest libaom stream was 0.170 dB above the Shovelers candidate and 0.011 dB below the Biocrust candidate at YUV PSNR.

The motion column measures the change in luma reconstruction error on pixels where source luma changed by at least eight levels between frames. The table uses 120 displayed pictures per stream and shows sample levels.

| Clip | Stream | Mean gradient RMSE | Mean temporal RMSE | Motion-pixel temporal RMSE |
| --- | --- | ---: | ---: | ---: |
| Shovelers | Frozen Q84 | 3.149 | 2.555 | 5.389 |
| Shovelers | Four-picture groups | 3.157 | 2.581 | 5.589 |
| Shovelers | libaom CRF 27 | 3.164 | 2.715 | 6.293 |
| Biocrust | Frozen Q84 | 5.125 | 3.125 | 5.514 |
| Biocrust | Four-picture groups with retry | 4.968 | 3.109 | 5.868 |
| Biocrust | libaom CRF 31 | 4.953 | 3.189 | 6.511 |

The Shovelers picture 42 crop showed slight softening in the finest reeds in the candidate. The Biocrust picture 36 crop retained the canopy, equipment and shadow boundaries. Both are still-frame spot checks from public-domain footage. To reproduce the motion column, add `--motion-minimum-delta 8` to `--video-detail source.yuv reconstructed.yuv 1280x720` and weight the squared per-picture RMSE by `Motion_Pixels`. [USGS Northern Shovelers](https://www.usgs.gov/media/videos/northern-shovelers-tranquil-waters) · [USGS Biocrust](https://www.usgs.gov/media/videos/mapping-biocrust-uas-technology-moab-utah)

Coarser starting quantizers for the hidden references saved 12.83% with four-picture groups and 16.48% with six-picture groups at matched PSNR against the frozen preset. Both kept every picture within 0.5 dB, with largest losses of 0.448 dB and 0.435 dB, respectively. Their matched-PSNR savings were smaller than the 21.89% achieved by the four-picture trial with finer references.

An eight-picture hierarchy with a 0.9 dB reserve for outer references and 0.25 dB for inner references saved 19.12% at matched PSNR and 20.96% at matched luma SSIM against the frozen preset. Every picture stayed within 0.5 dB of Q84, and all three decoders matched the encoder reconstruction. Its 502,556 bytes at 41.825 dB exceeded the four-picture trial's 484,806 bytes at 41.820 dB.

On the last Mud Creek GOP, the 14-picture hierarchy used 3.69% more bytes at matched PSNR than the frozen preset. The final picture lost 1.186 dB. Both 29-picture hierarchy trials produced streams rejected by AV1Sharp, libaom and dav1d. Prefix decoding with dav1d isolated the first rejection to packet 16 in both files, counting the opening keyframe as packet zero. The 29-picture configuration remains experimental while the reference and entropy state at that boundary is investigated.

Both external decoders rejected the first hidden picture in packet 16, at order hint 21, including when every picture started with fresh entropy tables. The same hierarchy with fixed hidden quantizers decoded in all three decoders, including a prefix ending with that hidden picture. Its 38.198 dB score was below the frozen Q84 score for the GOP, so the control only establishes where the experimental path fails.

Restricting hidden pictures to a single reference preserved compound prediction for displayed pictures and gave three-decoder agreement on all 30 reconstructions. This control used 8.20% more bytes at matched PSNR than the frozen preset.

Keeping compound prediction for hidden pictures and disabling the 16×16 and 32×32 compound partition trials and transform-cost comparison also produced three-decoder agreement. This control used 11.21% more bytes at matched PSNR than the frozen preset. With transform costs enabled, 32×32 on its own used 8.21% more and 16×16 on its own used 8.06% more. Turning off transform costs with both partition sizes enabled used 6.76% more. All three controls decoded in all three decoders. In this experiment the rejection required both partition sizes and the transform-cost comparison.

Tracing the failing stream reproduced the encoded bytes and located the first syntax divergence at a motion-reference index near the right edge. The encoder kept a predictor at 257 eighth-pixels where the decoder clamped it to 256. At the next block, that difference left the encoder with one distinct candidate and the decoder with two. The encoder now applies the AV1 bound to both compound motion predictors. A generated regression checks clamping at the edge and preserves in-bounds vectors. All 172 production video fixtures retained their hashes. [AV1 specification, context and clamping process](https://aomediacodec.github.io/av1-spec/av1-spec.pdf#page=248)

The corrected Mud Creek Q106 and Q112 hierarchy trials matched the encoder reconstruction in all three decoders. Both kept every picture within 0.5 dB of Q84, with a worst loss of 0.490 dB. They used 6.29% and 6.71% more bytes at matched PSNR than the frozen preset. The shorter adaptive groups remained smaller.

On the three-picture Mud Creek trial, allowing a cheaper rolling reference within the quality budget saved 6.45% at matched PSNR and 11.09% at matched luma SSIM against the frozen preset. The stricter reference choice saved 6.18% and 11.21%. The worst loss fell from 0.476 dB to 0.438 dB, and all three decoders matched the encoder reconstruction. On Shovelers' final GOP, the two reference rules produced the same stream.

On the first Shovelers and Biocrust GOPs, allowing compound blocks to omit their residual saved 14.40% and 19.19% at matched PSNR against the frozen preset. The ordinary four-picture trial saved 15.42% and 18.15% on the same GOPs. The Shovelers skip trial passed the picture limit. One Biocrust picture lost 0.505 dB, so the guard kept the ordinary trial.

Increasing the chroma quantizer on displayed pictures by eight and optimizing their chroma coefficients changed matched-PSNR bytes by −0.17% on Shovelers and +0.35% on Biocrust compared with the four-picture trial. Both stayed within the picture limit. Motion-pixel temporal RMSE changed from 5.848 to 5.841 on Shovelers and from 5.712 to 5.696 on Biocrust.

### Guarded buffered encoding in the managed CLI

The managed CLI can now compare short buffered groups with a low-delay encode in one command. With a Q84 low-delay reference, a Q112 buffered trial, a shared Q63 keyframe quantizer and four-picture rolling references, the first Shovelers GOP fell from 886,806 to 781,292 bytes with YUV PSNR up 0.066 dB. The first Biocrust GOP fell from 745,657 to 681,353 bytes with PSNR up 0.354 dB. The worst per-picture losses were 0.441 dB and 0.416 dB, respectively, and all three decoders agreed on both outputs. The two guarded runs took 195 and 312 seconds, compared with 63 and 137 seconds for their respective low-delay controls. These were single runs.

The guard compares against the low-delay encode made with the selected CLI options. The first-GOP tests used regular interpolation and two low-delay references. The 172 previous Windows Release video fixtures retained their hashes. Generated checks exercised a smaller accepted GOP, a smaller rejected GOP, a trial that fails decoding and a rolling reference across two keyframes. [CLI options](../README.md#buffered-encoding)

With global warp, repeat handling, CDF reuse and chroma coefficient optimization enabled in the low-delay control, the guarded Shovelers GOP fell from 874,303 to 775,302 bytes. This saved 11.32%, with YUV PSNR up 0.087 dB and a worst picture loss of 0.447 dB. Biocrust fell from 715,773 to 679,311 bytes, saving 5.09% with PSNR up 0.415 dB and a worst picture loss of 0.391 dB. AV1Sharp, libaom and dav1d agreed on the decoded samples.

The CLI can run guarded GOPs in parallel. On a generated 27-picture clip, one and two workers produced identical files with keyframes at pictures 0, 7, 14 and 21. All three decoders agreed on the output. The Windows Release video suite passed and reproduced the 172 previous fixture hashes. The benchmark script exposes the guarded mode with `-RollingLeafReferences -BufferedReferenceQuantizerDelta -28 -ParallelGops 2` alongside the buffered group and reference options. The full Shovelers and Biocrust comparisons use low-delay Q74, Q79, Q84 and Q89, with the buffered trial 28 quantizer steps higher and a 30-picture keyframe interval.

On the full Shovelers clip at the Q84 comparison point, the guarded stream fell from 2,431,383 to 2,332,382 bytes, a direct saving of 4.07%. YUV PSNR rose from 40.747863 to 40.769526 dB and luma SSIM rose from 0.980621 to 0.980796. The first GOP accounted for the entire reduction. The next three GOPs matched the low-delay bytes, and the worst picture loss on the clip was 0.45 dB as reported by FFmpeg. AV1Sharp, libaom and dav1d agreed on all 120 displayed pictures in each stream.

At Q74, the guarded Shovelers stream saved 7.63%, falling from 2,966,550 to 2,740,182 bytes with PSNR up 0.055 dB. The first two GOPs supplied the savings and the other two matched the low-delay bytes. The worst picture loss was 0.47 dB.

The full Shovelers sweep gives the direct size change against the managed low-delay control and the interpolated sizes against normal libaom at equal quality. The largest per-picture loss at any measured point was 0.48 dB.

| Comparison Q | Guarded bytes | Savings against low delay | PSNR change | Size vs libaom at matched PSNR | Size vs libaom at matched luma SSIM |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 74 | 2,740,182 | 7.63% | +0.055 dB | 1.852× | 2.667× |
| 79 | 2,478,878 | 7.69% | +0.064 dB | 1.914× | 2.835× |
| 84 | 2,332,382 | 4.07% | +0.022 dB | 2.082× | 3.182× |
| 89 | 2,031,963 | 8.81% | +0.040 dB | 2.011× | 3.165× |

At the same comparison point on Biocrust, the guarded stream fell from 2,538,522 to 2,301,751 bytes, a direct saving of 9.33%. YUV PSNR rose from 36.912958 to 37.454378 dB and luma SSIM rose from 0.949531 to 0.954872. The guard selected buffered output for all four GOPs. The largest reduction was 111,435 bytes at picture 60. The worst picture loss was 0.39 dB as reported by FFmpeg. All three decoders agreed across both streams.

The full Biocrust sweep uses the original guarded anchor offset. Each guarded run used fewer bytes and had higher PSNR than its managed low-delay control. The largest per-picture loss across the sweep was 0.46 dB as reported by FFmpeg.

| Comparison Q | Guarded bytes | Savings against low delay | PSNR change | Size vs libaom at matched PSNR | Size vs libaom at matched luma SSIM |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 74 | 2,837,340 | 11.89% | +0.460 dB | 1.697× | 1.937× |
| 79 | 2,552,560 | 10.56% | +0.521 dB | 1.730× | 1.973× |
| 84 | 2,301,751 | 9.33% | +0.541 dB | 1.768× | 1.999× |
| 89 | 2,074,404 | 8.59% | +0.521 dB | 1.803× | 2.023× |

With adjacent libaom CRFs as PSNR brackets, the guarded Q84 operating points used 2.082× libaom's bytes on Shovelers and 1.768× on Biocrust. The matched luma SSIM ratios were 3.182× and 1.999× using the refined brackets. These were development comparisons with equal keyframe cadence.

FFmpeg's frame header trace separates payload spent on pictures encoded for immediate display from payload spent on hidden pictures. In each guarded GOP, seven pictures were coded as hidden references and subsequently displayed with short reuse headers. Shovelers used 280,700 bytes for hidden pictures and 386,685 bytes for directly displayed inter pictures. Biocrust used 384,079 and 45,562 bytes, respectively. Hidden pictures accounted for 89% of Biocrust's inter-picture payload, making their residuals a higher priority than adding another anchor. These figures exclude IVF framing and OBU headers.

The `--buffered-reference-study` check sampled 8×8 blocks using decoded pictures from Shovelers, Biocrust and Mud Creek. Searching one farther future anchor in the same keyframe interval reduced the estimated block rate by 1.57%, 1.03% and 0.47%, respectively. The estimate uses quantized residuals and a fixed charge for selecting the farther anchor. It measures block choices and does not include encoded reference pictures or AV1 syntax overhead.

Rolling references can also use adaptive quantization on hidden pictures. At strength 12 on the first Biocrust GOP, it reduced the guarded stream from 679,311 to 678,325 bytes, a direct saving of 0.15%. With the same colour tags applied to both inputs before scoring, PSNR rose from 37.295800 to 37.303348 dB and luma SSIM rose from 0.954650 to 0.955045.

The optional reuse lookahead includes up to three pictures after each hidden reference when estimating which regions subsequent pictures can reuse. A generated 18-picture case placed consistent regions on opposite sides of the hidden reference so the additional pictures changed the allocation. AV1Sharp, libaom and dav1d agreed on the samples, and the Windows Release video suite preserved the 174 previous IVF fixture hashes. On the first Biocrust GOP, lookahead saved another 1,025 bytes, or 0.15%, against adaptive quantization alone. PSNR changed by −0.003 dB and luma SSIM by −0.000052.

Increasing the Biocrust hidden-reference quantizer from 64 to 72 reduced the first GOP to 636,428 bytes, 6.31% below the original buffered encode and 11.09% below the stronger low-delay control. It lost 0.263 dB against the original buffered encode and gained 0.152 dB against low delay. The worst picture lost 0.43 dB against low delay as reported by FFmpeg. AV1Sharp, libaom and dav1d agreed on all 30 pictures.

On the full Biocrust clip, the same change reduced the Q84 stream to 2,136,656 bytes. This was 15.83% below the low-delay control with PSNR up 0.236 dB and luma SSIM up 0.002129. All four GOPs passed the guard, every picture stayed within 0.43 dB by the rounded FFmpeg scores, and the three decoders agreed across all 120 pictures. The file used 1.825× normal libaom at its matched PSNR. At this setting it was 0.306 dB below the original buffered stream, so the two buffered results need a common-quality comparison.

The extra coarser-reference point used 2,390,066 bytes at 37.539084 dB. Interpolating the two points to the original buffered result at 37.454378 dB gives about 2,335,117 bytes, 1.45% more than the original. At matched luma SSIM it used 1.52% more bytes.

On Biocrust at these direct Q84 operating points, luma gradient RMSE was 5.894 for low delay, 5.592 for the original buffered encode and 5.781 with coarser hidden references. Temporal RMSE on moving pixels went from 6.457 to 6.567 and 6.710, respectively. The motion measure uses pixels whose source luma changes by at least eight levels between pictures. On Shovelers, the original guarded encode moved the same metric from 6.250 to 6.266.

At matched Q84 PSNR, Shovelers spent an estimated 1,404,132 more bytes than libaom on directly displayed inter pictures and 219,143 fewer bytes on hidden pictures. The managed stream had seven hidden pictures and both libaom brackets had 47. Biocrust spent an estimated 777,647 more bytes on hidden pictures and 124,128 more on directly displayed inter pictures, with 28 hidden pictures in the managed stream and 50 in both libaom brackets. These figures interpolate frame OBU payload bytes across the same CRF brackets as the file-size comparison.

The guarded trial can also refine a hidden reference when it would miss the per-picture quality limit at display. The Windows Release suite exercised the finer quantizer on a generated clip, verified the resulting stream in AV1Sharp, libaom and dav1d and preserved all 175 previous fixture hashes. On Shovelers pictures 30–59 at Q84, the output matched the low-delay GOP byte for byte after adjusting the timestamps to the excerpt. Refining hidden references recovered no savings on that GOP.

The encoder can try displaying a stored picture when its source error is at or below the corresponding low-delay picture's error. It checks the retained references and the most recent coded leaf in the group. In a generated 14-picture fixture with repeated leaves, the option replaced four directly coded pictures with show-existing headers. A second fixture exercised the same option with two-picture groups. All three decoders agreed on both outputs, and the Windows Release suite reproduced all 176 prior fixture hashes. On Shovelers pictures 30–59, both group sizes with this option produced the same low-delay GOP.

The guard report measured the discarded Shovelers trials at the same Q84 point with picture reuse disabled. The four-picture trial used 316,008 bytes against 418,214 bytes for low delay and gained 0.145 dB in overall PSNR. Picture 55 lost 0.501410 dB. The two-picture trial used 398,349 bytes and gained 0.510 dB overall. Picture 31 lost 0.501872 dB. Each GOP exceeded the 0.5 dB limit on one picture, so the encoder used low delay.

With a 0.35 dB target during quantizer refinement, both candidates passed the same final guard. Four-picture groups used 324,103 bytes, a saving of 22.50% against low delay. PSNR rose 0.190 dB and the worst picture lost 0.346 dB. Two-picture groups used 401,104 bytes, a saving of 4.09%, with PSNR up 0.522 dB and a worst picture loss of 0.342 dB. AV1Sharp, libaom and dav1d agreed on all 30 pictures in both outputs. The Windows Release suite preserved all 178 earlier fixture hashes. The four-picture preset is running on the full clip.

At Q84 on the full Shovelers clip, the tighter four-picture preset used 2,173,139 bytes. It saved 10.62% against low delay and 6.83% against the previous guarded result, with PSNR 0.069 dB above the latter. At matched quality against the previous guarded preset, it saved 7.72% by PSNR and 7.91% by luma SSIM. Three GOPs selected buffered output and the fourth matched low delay. The maximum measured picture loss was 0.35 dB using rounded FFmpeg scores. AV1Sharp, libaom and dav1d agreed on all 120 pictures. It used 1.896× normal libaom at matched PSNR and 2.867× at matched luma SSIM. Temporal RMSE on moving luma pixels rose from 6.250 in low delay to 6.371.

At Q89, the tighter preset used 2,056,668 bytes. It saved 0.18% against the previous guarded result at matched PSNR and used 0.20% more bytes at matched luma SSIM. Two GOPs selected buffered output. The stream used 2.016× libaom's bytes at matched PSNR.

The guard can compare a second hidden-reference offset in each GOP. When the primary buffered encode passes, the alternate must reduce bytes without increasing its total squared error. Otherwise the alternate is compared with low delay. Generated tests covered accepting an alternate after a decode failure in the primary trial and preserving report order under parallel encoding. On the first Biocrust GOP, the alternate used 636,428 bytes against the primary trial's 679,311 but reduced overall PSNR by 0.263 dB. The guard retained the bit-identical primary stream.

An encoder experiment compared a single-reference trial for each directly displayed buffered picture against the compound trial at the same quantizer. On Shovelers pictures 30–59 at Q84, it saved five bytes against the 324,103-byte guarded result. The three decoders agreed across all 30 pictures. The experimental mode was removed from the working encoder.

### Eleventh reserved camera set

The [source manifest](../scripts/eleventh-held-out-camera-sources.psd1) pins three USGS clips reserved on 2026-12-19. Each processed input contains 120 distinct pictures at 1280×720. The Missouri River excerpt starts at 8 seconds, the lakebed transect at 12 seconds and the Madeira Beach excerpt at 8 seconds. The river excerpt uses 120 consecutive source pictures retimed to 30 fps. The other excerpts sample at 30 fps. All three inputs matched their manifest hashes. [Missouri River](https://www.usgs.gov/media/videos/testing-new-drone-technology-measure-floodwaters) [Lakebed transect](https://www.usgs.gov/media/videos/partial-transect-dive-camera) [Madeira Beach](https://www.usgs.gov/media/videos/wave-runup-during-tropical-storm-colin-madeira-beach-florida)

The managed preset was frozen on 2026-12-19 before any managed encodes on these clips. It uses four-picture rolling groups with the existing −48 hidden-reference offset and a 0.35 dB refinement target, with the final guard still at 0.5 dB. Low-delay Q74, Q79, Q84 and Q89 use buffered Q102, Q107, Q112 and Q117. The AV1Sharp library SHA-256 is `7A6E00530B4BD87CB41B7ABA4EDA761FB2E14F1CC271BACF1340BDB57B6F4512`. The reference run covers CRF 18 to 46 at four-step intervals. All 24 libaom reference files and all 12 managed files used the manifest inputs and placed keyframes at 0, 30, 60 and 90.

The preset missed the 1.25× matched-PSNR target at all four points. At Q84, matched-PSNR ratios were 1.784× on Hermann Flood, 2.536× on Lakebed Transect and 2.283× on Madeira Runup. The aggregate divides the sum of managed bytes by the sum of interpolated libaom bytes across the three scenes. The original brackets span four CRF steps.

| Comparison Q | Pooled size vs libaom at matched PSNR | Pooled size vs libaom at matched luma SSIM |
| ---: | ---: | ---: |
| 74 | 2.131× | 2.201× |
| 79 | 2.149× | 2.247× |
| 84 | 2.202× | 2.282× |
| 89 | 2.240× | 2.323× |

Lakebed Transect accounts for about 422 KB of the 949 KB total Q84 excess. The managed output spent 554 KB on directly displayed inter pictures and contained zero hidden pictures. The estimated libaom payload at the same PSNR included 14 KB for directly displayed inter pictures and 154 KB for hidden pictures. Refining Lakebed's normal libaom bracket puts AV1Sharp at 2.538× its bytes. When libaom disables alternate references but keeps lookahead, the ratio falls to 1.809×. With lookahead disabled as well, it falls to 0.783×. These controls use the same source, picture count and keyframe cadence.

The Q84 Lakebed guard report reproduced the frozen stream byte for byte. All four buffered trials exceeded the low-delay GOP size by 24–28%, despite PSNR gains of 0.478–0.581 dB and a maximum picture loss of 0.317 dB. The source's mean luma difference was at or below one sample level for 79 of 119 transitions. In the first GOP, larger changes fell six pictures apart, starting at picture four. A development trial can end a group before an abrupt luma change or reuse an earlier anchor across a run of quiet pictures. The camera comparison uses the same Q84 low-delay control.

The 20 Lakebed inter packets at source changes of at least six mean luma levels used 516,330 bytes, or 93% of the frozen stream's inter payload. The other 96 inter packets included 72 stored-picture displays. On pictures 0–29, reuse at the start of buffered groups reduced the trial from 235,053 to 218,826 bytes at the original hidden-reference offset. The low-delay GOP still used 188,923 bytes. At offset −32, fixed six-picture groups with reuse used 204,242 bytes and aligned groups used 204,962 bytes. Both were larger than low delay.

The aligned six-picture trials remained larger than low delay as the anchor offset moved from −32 to −24 and −20. At −24, the 195,366-byte trial gained 0.160 dB overall but five pictures exceeded the 0.5 dB limit. The Windows Release video suite verified the aligned-group fixture and the revised reuse output in AV1Sharp, libaom and dav1d. Of the 179 previous fixtures, 178 retained their bitstream hashes. The changed fixture exercises reuse in two-picture groups.

A motion study sampled 2,260 blocks in the 20 Lakebed pictures with the largest source changes. Offering a prediction from the next decoded picture reduced the estimated block rate by 27.3% against the past-only search. It did not reduce the estimate for the 20 sampled pictures just before those changes. The estimate includes quantized residuals and assumed reference signalling costs. It leaves out the cost of coding and storing the future picture.

Two-picture groups put the anchor one picture ahead of the large transition. On the first Lakebed GOP with anchor offset −24, the trial used 189,564 bytes against 188,923 bytes for low delay, with five pictures beyond the quality limit. At offset −32 it satisfied the quality limit but used 199,026 bytes. Allowing intra-only refresh in low delay saved 0.46% on the full Q84 clip while raising PSNR by 0.044 dB. It still used 2.484× normal libaom's bytes at matched PSNR.

Another trial encodes one shared picture for a run of similar pictures and displays its stored reconstruction at the other timestamps. It starts with the average source picture and can give more weight to the picture nearest its error limit. Both each picture's error and the total squared error have to fit the budget before the GOP guard checks the rendered stream. On the 16 complete six-picture Lakebed runs following a large change, weighting reduced the worst raw per-picture error ratio from 1.118× to 0.709× the low-delay error. These figures measure source averages before quantization.

On the first Lakebed GOP, the weighted trial used 195,366 bytes against 188,923 bytes for low delay. It raised overall PSNR by 0.160 dB, but five pictures exceeded the quality limit. It reproduced the same candidate size and picture errors as the aligned trial without sharing. On full Yellowstone Lake, enabling sharing reproduced the control's 1,820,327-byte stream exactly. The shared-picture experiment was removed from the working encoder.

Extending local motion search from 32 to 64 pixels in the Lakebed Q84 low-delay preset reduced the full clip from 696,825 to 660,064 bytes, with PSNR down 0.022 dB. It saved 4.76% at matched PSNR and 4.80% at matched luma SSIM against the previous preset. The twenty large source changes accounted for 36,903 fewer inter-packet bytes, while the other inter packets gained 142 bytes. Motion-pixel temporal error rose from 2.809 to 2.827 RMSE. The stream still used 2.425× libaom at matched PSNR and decoded identically in AV1Sharp, libaom and dav1d.

In the first Lakebed GOP, the five large changes used 141,596 tile bytes. The encoder's entropy estimates assign 80.5% of those bits to luma coefficients, 8.1% to chroma coefficients and 9.5% to motion. The instrumented encode reproduced the corresponding low-delay GOP. A separate trial retained motion search seeds across repeated displays. It gained 0.004 dB but added 0.30% to the full file against the same seed-enabled control, so the existing reset behaviour was restored.

The extended search can also cover 32×32 partitions when large-block refinement is enabled. On Lakebed pictures 0–29 it reduced the 64-pixel-search control from 152,645 to 146,658 bytes, saving 3.92% with PSNR up 0.014 dB and a maximum picture loss of 0.05 dB. The Release video suite added a fixture for large partitions and preserved the 180 preceding fixture hashes.

The full-clip trials held the four keyframe packets byte for byte and used the same 120 source pictures. Savings interpolate the previous guarded preset's curve at each trial's measured quality. The libaom ratios use the closer reference brackets.

| Lakebed Q84 development setting | IVF bytes | YUV PSNR | Luma SSIM | Saving at matched PSNR | Saving at matched SSIM | Size vs. libaom at matched PSNR |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 64-pixel search with chroma optimization | 660,064 | 43.366558 | 0.956955 | 4.76% | 4.80% | 2.425× |
| Extend the search to 32×32 blocks | 641,946 | 43.371969 | 0.956948 | 7.50% | 7.40% | 2.353× |
| Extended search with adaptive luma rates | 650,591 | 43.388798 | 0.957176 | 6.65% | 6.74% | 2.369× |
| Extended search with adaptive luma and chroma rates | 643,902 | 43.388875 | 0.957125 | 7.61% | 7.56% | 2.345× |

With the larger-block search and chroma optimization, the twenty Lakebed transitions used 54,817 fewer packet bytes than in the previous preset. The combined coefficient trial lost at most 0.33 dB on any picture against the previous preset at Q84. Interpolating between the larger-block Q83 and Q84 control encodes puts the extra saving from adaptive rates at 0.03% at matched PSNR and 0.07% at matched luma SSIM. AV1Sharp, libaom and dav1d agreed on all pictures in the trials. The 181 Release video fixture hashes were unchanged after exposing the combined option.

The earlier 64-pixel search saved 0.25% on Hermann Flood at matched PSNR and increased Madeira Runup by 0.15%. The matched luma SSIM changes were a 0.22% saving and a 0.13% increase, respectively. These used the guarded setting from the Lakebed comparison after the eleventh set entered development.

FFmpeg's `trace_headers` filter measured 152,469 bytes of hidden inter-frame OBU payload in the normal libaom CRF38 stream, compared with 13,574 bytes in directly displayed inter OBUs. The four keyframe OBUs contained 105,004 bytes. The managed larger-block trial used 499,601 bytes in directly displayed inter OBUs. These payload totals exclude OBU and IVF framing. Following libaom's reference slots through show-existing headers attributes 13,455 payload bytes to the twenty largest changes. Those pictures averaged 1.15 dB below the managed trial, with 13 losing more than 0.5 dB. Across the 96 other inter pictures, their average per-picture PSNR was 0.33 dB higher. The strongest libaom anchors sometimes occur several pictures after a transition. A candidate that redistributes quality needs a motion-boundary and per-picture check alongside the clip averages.

On Lakebed pictures 0–29, ten- and sixteen-picture rolling groups used 180,852 and 179,350 bytes. Their worst picture losses were 0.367 and 0.383 dB. Both guards chose the 147,385-byte low-delay stream at 43.307981 dB and 0.959530 luma SSIM because it was smaller.

The nine-picture hierarchy used 161,383 estimated bytes at matched PSNR and 160,887 at matched luma SSIM. That is 9.50% and 9.16% more than the low-delay control. The match interpolates between Q126 encodes with hidden-reference offsets of −48 and −38. The two endpoints lost 1.85 and 2.14 dB on their worst pictures, and their moving-pixel temporal error rose from 2.802 RMSE in low delay to 2.966 and 3.125. On the direct Q112 trials, allowing adaptive quantization on hidden references changed the nine-picture hierarchy from 192,312 to 191,818 bytes with PSNR down 0.013 dB. The sixteen-picture hierarchy grew from 178,031 to 179,450 bytes with PSNR down 0.003 dB. All scored outputs matched across the three decoders. The new generated fixture exercised adaptive hierarchical anchors, and all 181 prior Release video fixtures kept their hashes.

The earlier transition-based quantizer experiment gave finer quantization to Lakebed pictures 4, 10, 16, 22 and 28. With its archived source rebuilt for both sides of the comparison, the Q94 trial used 152,562 bytes at 43.269222 dB, compared with 152,645 bytes at 43.271695 dB for the Q84 control. At matched PSNR, interpolation between the Q90 and Q94 trials gives 152,671 bytes. The worst picture was 0.05 dB below the control. Moving-pixel temporal error changed from 2.8116 to 2.8091 RMSE. The trial stays outside the current preset.

A separate low-delay trial extended the search from 64 to 128 pixels. The first 30 Lakebed pictures took 136,267 bytes against the current 147,385-byte control, a direct saving of 7.54%. YUV PSNR dropped 0.028 dB to 43.279945 and luma SSIM dropped from 0.959530 to 0.959156. The checks CLI exposes the search as `--wide-local-motion 3`. The new generated fixture verifies vectors beyond 64 pixels and all 182 preceding video fixture hashes were unchanged.

On all 120 Lakebed pictures, the 128-pixel search used 514,313 bytes at 43.371070 dB and 0.956814 luma SSIM. Interpolating the 64-pixel control gives savings of 19.87% at matched PSNR and 19.64% at matched luma SSIM. Against the frozen preset, the savings were 25.87% and 25.54%. The result used 1.886× libaom's bytes at matched PSNR and 1.971× at matched luma SSIM. The twenty large source changes used 331,965 packet bytes, down from 516,330 in the frozen preset. Against the 64-pixel trial with adaptive luma and chroma rates, the worst picture lost 0.37 dB and moving-pixel temporal error rose from 2.814 to 2.857 RMSE. The four keyframe packets kept their size and cadence.

On pictures 0–29 of Hermann Flood, the 128-pixel setting reproduced the 64-pixel stream byte for byte. Madeira Runup grew from 158,712 to 159,854 bytes while YUV PSNR rose 0.007 dB and luma SSIM rose 0.000042. The short comparisons used the same adaptive luma and chroma settings as the full Lakebed trial. AV1Sharp, libaom and dav1d agreed on the samples from all compared streams.

The 256-pixel search trial used 137,453 bytes on Lakebed pictures 0–29, compared with 136,267 for the 128-pixel search. YUV PSNR rose 0.013 dB and the worst picture loss was 0.03 dB. On all 120 pictures the 256-pixel trial used 515,481 bytes, up from 514,313 while PSNR fell 0.004 dB. Restricting the 128-pixel search to pictures with a large sampled difference from the preceding reconstruction also grew the full clip, to 515,024 bytes with PSNR down 0.005 dB. Both trials ran in separate builds and matched all three decoders.

The two other eleventh-set scenes were also tested against libaom with alternate references disabled, then with both alternate references and lookahead disabled. The table shows ratios for the frozen managed Q84 equivalent at matched quality.

| Scene and metric | Normal libaom | Alternate references off | Lookahead and alternate references off |
| --- | ---: | ---: | ---: |
| Hermann Flood PSNR | 1.785× | 1.431× | 0.519× |
| Hermann Flood luma SSIM | 2.052× | 1.499× | 0.528× |
| Madeira Runup PSNR | 2.308× | 1.770× | 0.805× |
| Madeira Runup luma SSIM | 2.207× | 1.727× | 0.804× |

On Hermann, the frozen stream spent 241,216 bytes on 28 hidden inter-frame OBUs and 73,663 bytes on 88 directly displayed inter OBUs. The normal libaom CRF39 stream spent 101,110 bytes on 52 hidden inter OBUs and 9,418 bytes on 64 directly displayed inter OBUs. The managed hidden quantizers ranged from 64 to 67, compared with 86 to 148 for libaom. On the first GOP, raising the hidden quantizer from 64 to 84 at the same leaf setting reduced the buffered candidate from 104,357 to 92,783 bytes. The guard chose the 110,112-byte low-delay stream because the coarser candidate lost 0.250 dB across the GOP. Its worst picture loss was 0.362 dB. Hidden Q72 came closer at 96,842 bytes and a 0.026 dB loss against low delay. It passed the per-picture limit and fell short on total error. Finer leaf quantizers at hidden Q84 recovered at most 0.016 dB.

On Madeira, the frozen stream spent 387,102 bytes on directly displayed inter-frame OBUs and 70,586 bytes on hidden inter OBUs. Normal libaom at CRF36 spent 26,554 and 140,049 bytes, respectively. Its four keyframes averaged 3.06 dB below the managed keyframes. Testing a coarser keyframe on the first GOP with finer inter quantization raised the matched estimate from 158,712 to 160,144 bytes at PSNR and to 160,661 at luma SSIM. The keyframe lost 1.01 dB at both endpoints of the bracket. The three decoders agreed on the measured managed outputs.

On the first Madeira GOP, luma coefficients accounted for an estimated 67.0% of the 132,956 low-delay inter tile bytes. Motion syntax accounted for 25.3%, and chroma coefficients for 0.9%. Global warp was selected on 1,166 blocks. The instrumented release build reproduced the 64-pixel control byte for byte.

On that GOP, previous-picture motion seeds reduced 158,712 bytes to 157,721 and raised YUV PSNR by 0.008 dB. The estimated luma coefficient rate fell by 8,157 bits and estimated motion rate rose by 900 bits. Moving-pixel temporal error fell from 4.4772 to 4.4703 RMSE. Widening fractional refinement used 158,938 bytes at nearly the same PSNR. Fitting global affine motion from quarter-pixel correspondences used 159,417 bytes with PSNR up 0.010 dB. All three decoders agreed on all pictures.

On all 120 Hermann pictures, hidden Q70 passed the guard on every GOP. The resulting stream used 449,541 bytes, down from 476,534 with the previous wider-motion guarded setting. PSNR fell from 44.285128 to 44.082738 dB and luma SSIM fell from 0.982228 to 0.981646. At this quality it saved 0.13% at matched PSNR and 0.33% at matched luma SSIM against the frozen curve. It still used 1.785× normal libaom's bytes at matched PSNR. Moving-pixel temporal error rose from 7.173 to 7.416 RMSE against the previous wider-motion stream. AV1Sharp, libaom and dav1d agreed on all 120 pictures.

Hidden Q66 and Q68 with leaf Q109 improved matched-PSNR size by 0.34% and 0.14% against the frozen Hermann curve. At matched luma SSIM the savings were 0.49% and 0.40%. Hidden Q74 with refinement accepted one of the four GOPs. Its selected file had lower quality and used more bytes than the Q70 trial.

On the first Madeira GOP the neighboring motion predictor saved 232 bytes with PSNR up 0.010 dB. It saved 76 bytes on the first Lakebed GOP with PSNR down 0.003 dB. Pricing the residual against skip for integer motion also changed both files by less than 1%. Extending the skip decision to fractional local vectors cut the direct Q84 Madeira result from 158,712 to 144,199 bytes. PSNR fell from 44.885223 to 44.546633 dB, its worst picture lost 0.45 dB and moving-pixel temporal error rose from 4.4772 to 4.6412 RMSE. The Lakebed fractional skip trial saved 1.12% directly with PSNR down 0.019 dB. Each tested output matched across the three decoders.

The Madeira brackets put the higher skip rate weight at 1.56% more bytes at matched PSNR and 1.60% fewer at matched luma SSIM. Reducing the weight saved 1.42% at matched PSNR and 2.31% at matched luma SSIM, interpolating between Q81 and Q84 with the original keyframe. At Q84, moving-pixel temporal error rose from 4.4772 to 4.4864 RMSE and the worst picture loss was 0.10 dB. All three decoders agreed across the brackets.

On the full Madeira clip the lower weight saved 1.96% at matched PSNR and 2.93% at matched luma SSIM against the 64-pixel low-delay control. It used 2.273× normal libaom's bytes at matched PSNR. Both brackets kept the same four keyframe packets by holding the key quantizer at 63. At Q84, the trial used 547,153 bytes at 43.884773 dB, compared with 567,431 at 43.926171 dB. The worst picture lost 0.16 dB, and moving-pixel temporal error rose from 5.6808 to 5.6904 RMSE. The wave outline and dune edge looked similar in the side-by-side comparison of that picture. The checks CLI exposes the lower weight as `--rate-distortion-skip 1`. Its first-GOP stream matched the trial byte for byte, and the 183 preceding video fixtures kept their hashes.

On full Lakebed with the 128-pixel search, the same option cut the Q84 stream from 514,313 to 511,641 bytes, with PSNR down 0.007 dB. The largest picture loss was 0.04 dB and moving-pixel temporal error rose from 2.857 to 2.860 RMSE. The three decoders agreed across the Madeira and Lakebed comparisons. On the fixed 480-picture decode suite, the previous and current Windows Release builds reproduced the recorded hashes. The median throughput was 624.56 and 642.31 fps, respectively, across three alternating pairs with other encodes active. Both averaged 73,015 managed allocation bytes per picture.

The `--rectangular-motion-study source.yuv reconstructed.yuv 1280x720 84 30` diagnostic compared single-vector 16×16, 16×8, 8×16 and 8×8 choices on the first GOP. It scores all residuals as 8×8 luma transforms with fixed partition and motion costs. Offering the rectangles reduced estimated bits by 0.23% on Madeira and 0.15% on Lakebed across 3,260 sampled regions per clip. On Madeira, offering the next decoded picture reduced estimated block bits by 1.41% against the previous-picture search, before accounting for the cost of making that reference available. These are sample estimates for the development clips.

On the first 30 Madeira pictures, five alternating Windows Release CLI pairs after warm-up took a median of 31.93 seconds for the control and 31.01 seconds with rate-based skip. Median peak working sets were 291 MB and 193 MB during those runs. Both settings reproduced their file hashes in every run. The peak figures measure the whole process while other jobs were active.

Hermann's first buffered GOP fell from 97,982 to 94,921 bytes when the skip decision applied to displayed pictures. PSNR fell 0.023 dB. Applying skip to both hidden and displayed pictures made the buffered candidate smaller, at 93,114 bytes, and missed the total-error guard by 0.006 dB. With skip on displayed pictures, all four GOPs passed the guard at hidden Q70 and Q68. Their full streams bracket the previous same-structure control's 44.082738 dB target at 439,781 estimated bytes, a saving of 2.17%. The control's luma SSIM falls below the measured bracket. At Q70, moving-pixel error rose from 7.4164 to 7.4689 RMSE. The production CLI and benchmark script reproduced the 436,854-byte Q70 trial byte for byte. All three decoders agreed, and all 184 existing fixture hashes stayed the same. Both Madeira variants with skip only on displayed pictures failed the total-error guard.

A separate transform study allowed four 4×4 luma transforms inside an 8×8 inter block. With luma and chroma deblocking disabled on both sides, the first Madeira GOP fell from 162,075 to 161,607 bytes, with PSNR down 0.001 dB. All three decoders agreed across 30 pictures. The trial measured that configuration with deblocking off. [AV1 variable transform-size syntax](https://aomediacodec.github.io/av1-spec/#var-tx-size-syntax)

A super-resolution study resized the first 30 source pictures horizontally from 1280 to 1024 pixels and applied the AV1 upscaler at display time. With no encoding in between, YUV PSNR was 56.902 dB for Lakebed, 56.022 for Madeira and 50.852 for Hermann using Lanczos downsampling. With actual 1024-pixel AV1 encodes between the resize stages, the Lakebed size estimate was 6.72% lower at matched PSNR and 7.11% lower at matched luma SSIM. Madeira grew 1.52% at matched PSNR and saved 0.66% at matched luma SSIM. The files are ordinary 1024-pixel IVF streams. This experiment applied the upscaler externally and used the narrower reconstructed pictures as references. [AV1 upscaling process](https://aomediacodec.github.io/av1-spec/#upscaling-process)

Across all 120 Lakebed pictures, the Q72 and Q76 proxy encodes bracketed the 1280-pixel control at 481,426 estimated bytes for matched PSNR and 479,704 for matched luma SSIM. Those estimates save 6.39% and 6.73% against the 514,313-byte control. This comparison still excludes prediction from the stored upscaled references used by signalled AV1 super-resolution.

The signalled prototype takes coded-width I420 and stores the upscaled reconstruction for inter prediction. Its four-picture fixture includes two keyframes, a scaled inter picture and a display-existing packet. AV1Sharp, libaom and dav1d returned the encoder's upscaled samples. All 184 preceding video fixture hashes were unchanged. [AV1 frame size and super-resolution syntax](https://aomediacodec.github.io/av1-spec/#superres-params-syntax)

On the first Lakebed GOP, the initial signalled encoder with a frame-wide translation used 425,995 bytes at 43.364505 dB. Adding local motion, directional keyframes and deblocking lowered the Q72 output to 158,296 bytes at 42.886660 dB. Reusing the prior upscaled picture lowered that to 152,167 bytes at 42.875105 dB. With key Q63 and inter Q68, the one-reference prototype used 159,904 bytes at 43.050168 dB and 0.957221 luma SSIM. The full-width 128-pixel search control used 136,267 bytes at 43.279945 dB and 0.959156 luma SSIM. All three decoders agreed across the measured Lakebed outputs.

The Q64 and Q62 super-resolution encodes bracketed the full-width wide-motion preset with estimated sizes of 167,529 bytes at matched PSNR and 166,267 at matched luma SSIM. That is 22.94% and 22.02% more than that preset. A separate 1280-pixel control used the prototype's single past reference, regular interpolation, deblocking, transform splitting and coefficient options. Its Q72 and Q76 encodes bracket the same quality targets at 173,744 and 173,238 bytes. The signalled experiment therefore saved 3.58% at matched PSNR and 4.02% at matched luma SSIM against the control with the same coding tools.

On that same GOP, adding a second stored upscaled reference reduced the Q68 signalled stream from 159,904 to 141,000 bytes while raising PSNR by 0.024 dB. Matching the stronger 128-pixel preset gives the following linear estimates, with PSNR and luma SSIM interpolated separately. The two-reference full-width control and the signalled row without CDEF use the same coding tools.

| Lakebed, pictures 0–29 | Bytes at 43.279945 dB | Bytes at 0.959156 luma SSIM |
|---|---:|---:|
| Full-width 128-pixel motion preset | 136,267 | 136,267 |
| Full-width control, two references | 153,955 | 153,154 |
| Signalled super-resolution, two references | 149,001 | 148,090 |
| Signalled super-resolution, two references and CDEF | 134,346 | 132,534 |

With CDEF at inter Q68 and key Q63, the 135,172-byte stream improved both aggregate measures over the 128-pixel preset. The matched estimates are 1.41% lower by PSNR and 2.74% lower by luma SSIM. The first four pictures lost more than 0.5 dB against the full-width preset, with the largest loss at the keyframe (0.74 dB). Quarter-pixel refinement of the scaled candidates saved 0.40% directly at Q68 without CDEF and changed both quality measures by less than 0.004. It remains experimental. AV1Sharp, libaom and dav1d agreed on the decoded samples in these comparisons.

Finer keyframes at Q57 kept all 30 pictures within 0.31 dB of the full-width preset at both measured inter settings. Interpolating between inter Q68 and Q72 gives 135,551 bytes at matched PSNR and 134,040 at matched luma SSIM, savings of 0.53% and 1.63%.

| Lakebed, all 120 pictures | Bytes at 43.371070 dB | Bytes at 0.956814 luma SSIM | Worst picture loss at both measured inter settings |
|---|---:|---:|---:|
| Full-width 128-pixel motion preset | 514,313 | 514,313 | 0.00 dB |
| Signalled super-resolution, two references and CDEF, key Q63 | 502,736 | 496,332 | 0.75 dB |
| Signalled super-resolution, two references and CDEF, key Q57 | 509,229 | 502,885 | 0.33 dB |
| Normal libaom | 272,692 | 260,906 | |

The Q57 brackets passed the 0.5 dB picture limit across the full clip and saved 0.99% at matched PSNR and 2.22% at matched luma SSIM over the full-width preset. At these targets the signalled stream used 1.867× and 1.927× normal libaom's bytes. Q63 offered larger aggregate savings, with 16 pictures losing more than 0.5 dB in both encodes. All three decoders agreed across the 120 pictures for each setting.

The 20 largest changes still dominate the signalled stream. Interpolating their payload at matched PSNR gives about 334 KB, compared with 332 KB in the full-width preset. The keyframe payload fell from 140,273 to 136,760 bytes, and both configurations emitted 72 short repeat packets.

The setting transferred poorly to the other clips. On Madeira's first 30 pictures, the Q68 and Q76 encodes with key Q57 bracketed frozen Q84. The estimates used 3.23% more bytes at matched PSNR and 4.81% more at matched luma SSIM. On Hermann's first 30 pictures, even inter Q62 used 154,787 bytes against frozen Q84's 104,534 and lost 0.819 dB. All three decoders agreed on these development encodes.

Sharing luma between the two scaled prediction surfaces and reusing the stationary chroma prediction brought the median Lakebed first-GOP encode time from 42.47 to 38.34 seconds across three Windows Release pairs. Other benchmark jobs were active during the early runs. All six encodes produced the same bytes. The optimization also reproduced all 187 IVF fixtures, including the new two-reference and CDEF fixtures.

A separate experiment re-encoded the 20 Lakebed transition pictures with fixed past and future references. Using the decoded picture from one to three positions later reduced transition OBU bytes from 334,228 to 46,737. In the control stream those later pictures depend on the transitions, so this measurement estimates prediction cost with the reconstruction already available. Coding a new Q84 anchor three positions later and then coding the transition from it used 367,891 combined bytes, 10.07% more than the past-only encodes. Coding the anchor at Q100 reduced the combined bytes by 7.48% and lost 0.815 dB across the sampled picture pairs.

With chroma CDEF enabled in the pair comparison, the Q92 anchor and difference-weighted compound transition used 0.45% more bytes at 0.383 dB lower PSNR across the pairs. Selecting only instances that cost fewer bytes and kept each picture within 0.5 dB accepted none of the Q92 pairs. At Q92, removing compound prediction increased the combined payload from 335,774 to 348,475 bytes. Displaying the anchor itself at the earlier timestamp exceeded the picture limit on all 20 transitions. These tests re-encoded isolated pictures and measured their OBU payloads.

The Q92 anchor tiles spent an estimated 83.11% of their bits on luma coefficients, 4.52% on chroma coefficients and 9.28% on motion and reference syntax. Enabling the existing coefficient-tail search only on the hidden anchor saved 189 anchor bytes and added 481 transition bytes. The paired PSNR difference was 0.004 dB.

A follow-up tested individual and paired luma level changes inside each hidden anchor's DCT blocks. It used the tile's coefficient-rate estimate and measured squared error after inverse transform and sample clipping. On the 20 Lakebed pairs, the stronger rate penalty saved 2,675 bytes on the Q92 anchors and added 1,729 bytes to their displayed pictures. Combined size fell 0.28% at 0.021 dB lower PSNR. The weaker rate penalty used 3.02% more bytes and raised PSNR by 0.100 dB. An offline search across the three settings saved 1.22% at essentially equal paired PSNR against the unchanged Q92 anchor configuration, within the 0.5 dB per-picture limit. This search selects from isolated pairs with fixed past references.

On the first guarded Hermann GOP, the weaker penalty with Q70 and Q72 hidden anchors bracketed the control's 44.455447 dB at an estimated 94,845 bytes versus 94,921. The stronger penalty with a Q70 anchor used 95,132 bytes at 44.456585 dB. Allowing 16×16 luma transforms to split only on hidden anchors used an estimated 95,297 bytes at matched PSNR. Both the weaker penalty and the split trial landed above the control's luma SSIM at both measured bracket points. AV1Sharp, libaom and dav1d agreed on the decoded samples across the guarded trials. Neither option entered the preset.

An instrumented run measured the luma error of the motion predictor selected by the full-width encoder, before adding the residual. On Lakebed's 20 largest changes, 90.33% of luma coefficient bits came from blocks with RMS prediction error below eight sample levels. Blocks at or above eight accounted for 4.31% of the coded luma area and 9.67% of its coefficient bits. The trace accounted for the full luma coefficient estimate and reproduced the 514,313-byte Lakebed file byte for byte. The share below eight was 87.34% on the 20 separately coded Q92 Lakebed anchors and 87.14% on inter pictures in the first Hermann GOP.

The intra refresh trial compared an intra prediction against the selected motion predictor and estimated both residual rates. The trial excludes already coded intra blocks from the motion-vector stack. With CDF reuse enabled on the first Lakebed GOP, testing intra where the sampled motion error reached four levels RMS saved 1,190 bytes at Q84 and raised YUV PSNR by 0.064 dB. Raising the threshold to eight saved 59 bytes. Testing all eligible blocks increased size by 924 bytes. The general AV1Sharp decoder, libaom and dav1d agreed on the threshold-four and threshold-eight streams, and libdav1d reproduced the encoder's per-picture hashes. [AV1 inter-frame mode syntax](https://aomediacodec.github.io/av1-spec/#inter-frame-mode-info-syntax)

Across all 120 Lakebed pictures, threshold four used 508,192 bytes at 43.430869 dB and 0.957457 luma SSIM at Q84. Q86 used 504,256 bytes at 43.328466 dB and 0.956517 luma SSIM. Interpolating between them saved 1.64% at matched PSNR and 1.71% at matched luma SSIM against the full-width 128-pixel search control. The corresponding ratios were 1.855× and 1.937× normal libaom. The largest picture loss was 0.18 dB in either bracket, and all 120 pictures matched the encoder reconstruction in the general AV1Sharp decoder, libaom and dav1d. The threshold-four Q84 Hermann excerpt matched the control's size and changed PSNR by 0.000080 dB.

On all 120 Madeira pictures, the threshold-four Q84 stream used 566,845 bytes versus 569,487 for the same-setting control. PSNR changed from 43.930231 to 43.928813 dB and luma SSIM from 0.966661 to 0.966647. This direct 0.46% size saving is within the roadmap's PSNR tolerance. Both candidate quantizers landed below the control on both quality metrics. The three decoders agreed across 120 pictures, and the Q84 candidate also passed the ordinary managed IVF decoder entry point, as did full Lakebed Q84.

The opt-in checks CLI reproduced the 508,192-byte full Lakebed intra refresh stream byte for byte. The Release video suite preserved the hashes of all 187 prior IVF fixtures. Two new fixtures exercise mixed intra and inter blocks with CDF reuse and with signalled super-resolution. Both pass the ordinary IVF decode path and the two independent decoders. When the full-width encoder uses intra block refresh without applying Wiener restoration, the sequence enables restoration syntax and each frame signals no restoration. That selects the general managed tile decoder. [AV1 loop restoration parameters](https://aomediacodec.github.io/av1-spec/#loop-restoration-params-syntax)

The combined intra refresh and super-resolution experiment kept two references, CDEF, key Q57 and a coded width of 1024 on full Lakebed. At the full-width control's quality, the combined stream measured an estimated 503,612 bytes by PSNR and 498,241 by luma SSIM. That saves 2.08% and 3.12% against the 514,313-byte full-width control, and 1.10% and 0.92% against super-resolution with CDEF alone. Q68 and Q72 bracketed the PSNR target. Q72 and Q74 bracketed the luma SSIM target. No picture in the three combined encodes lost more than 0.36 dB against the full-width control. All 120 pictures at each quantizer agreed in AV1Sharp, libaom and dav1d. The combined stream used 1.847× normal libaom at matched PSNR and 1.910× at matched luma SSIM.

The scaled encoder can carry entropy contexts from the latest coded reference. The first inter picture after each keyframe starts with default contexts. Display-existing packets keep the current reference and its contexts. The first Lakebed GOP saved an estimated 0.08% at matched PSNR and 0.29% at matched luma SSIM over the same encoder with per-picture resets. Across all 120 pictures the result was effectively tied at matched PSNR and 0.15% smaller at matched luma SSIM. All three decoders agreed across the full Q68, Q72 and Q74 streams. The one- and two-reference fixtures check the primary reference and refresh slot around a display-existing packet, then verify the reset after the next keyframe. All 189 earlier IVF fixtures kept their hashes. [AV1 uncompressed header syntax](https://aomediacodec.github.io/av1-spec/#uncompressed-header-syntax)

With the same Q68 inter and Q57 key settings on the first GOP, context reuse reduced Madeira by 0.67% with PSNR down 0.010 dB. It reduced Hermann by 0.59% with PSNR up 0.003 dB. Both use the scaled intra-refresh encoder on both sides of the comparison. AV1Sharp, libaom and dav1d decoded the same samples in all four files.

A separate experiment encoded a candidate with each available past reference's contexts, then chose the lower estimated cost using coded bytes and reconstruction error. The references available for motion prediction were the same in both candidates. On full Lakebed, the experiment used an estimated 500,807 bytes at 43.371070 dB and 494,974 bytes at 0.956814 luma SSIM. That saved 0.56% and 0.51% over always inheriting the latest context. Q72 signalled the older context in 27 of the 40 pictures that inherited one. Restricting the second trial to large source changes saved 0.18% against latest-only reuse in a direct Q72 comparison, with PSNR up 0.003 dB. All 120 pictures matched across AV1Sharp, libaom and dav1d in all four trial streams. The two-context selection stays experimental. At matched PSNR the best full-clip estimate was 1.837× normal libaom.

A separate full-clip trial used one stored reconstruction from the first picture of each quiet run. It coded the five stored pictures in each GOP in forward, reverse or center-out order before displaying them. Keyframes stayed at pictures 0, 30, 60 and 90. At Q84, the forward trial was smallest at 520,262 bytes and 41.448979 dB. The reverse and center-out trials used 548,096 and 552,307 bytes at 41.466533 and 41.481570 dB. All three used more bytes than the 514,313-byte full-width preset at 43.371070 dB. In each trial 84 pictures lost more than 0.5 dB, although the mean PSNR of the 20 transitions rose. AV1Sharp, libaom and dav1d reproduced the encoder's pixels across all 120 pictures in each order.

Making Madeira's hidden references coarser on the first GOP reduced the four-picture candidate from 160,259 to 156,427 bytes. The coarser result missed the total-error limit, so the guard kept the 159,033-byte low-delay stream.

Keeping the frozen first three Mud Creek GOPs and selecting the 0.9 dB trial for the last reduced the full clip from 3,320,164 to 3,260,049 bytes. YUV PSNR rose by 0.009 dB and luma SSIM rose by 0.000725. It saved 2.05% at matched PSNR and 3.45% at matched luma SSIM against the frozen encoder. The reference ratios were 1.565× against libaom at matched PSNR and 1.859× at matched luma SSIM. All three decoders reproduced the 120 selected pictures with the original keyframe cadence.

Extending the 0.9 dB reserve to all four GOPs produced a 3,369,176-byte stream at 39.868583 dB and 0.949965 luma SSIM. At that quality, it saved 5.60% at matched PSNR and 8.37% at matched luma SSIM against the frozen encoder. It used 1.485× and 1.745× libaom's bytes, respectively. All 120 pictures stayed within 0.5 dB of frozen Q84. All three decoders agreed on the samples and keyframes.

An offline search across the measured GOPs chose the first two frozen Q84 GOPs, the 0.9 dB reserve at picture 60 and the 0.6 dB reserve at picture 90. The search minimized bytes under the 0.5 dB per-picture limit and held total squared error at or below frozen Q84. The resulting stream used 3,225,297 bytes, a direct reduction of 2.86%, with PSNR up 0.009 dB. It saved 3.09% at matched PSNR and 5.22% at matched luma SSIM against the frozen encoder. AV1Sharp, libaom and dav1d agreed on all 120 pictures and four keyframes. This development result used the source and decoded samples to choose the GOPs after encoding.

A separate experiment can choose forward-only prediction for a group when the complete group is smaller, its total squared error stays within the frozen group’s error budget, and each picture meets the error limit. Two generated 27-picture streams exercised both structures, including a stream with keyframes at 0, 11 and 22. AV1Sharp, libaom and dav1d matched the encoder reconstruction, and all 166 previous video fixture hashes were unchanged with the experiment disabled.

On Canning River pictures 60–89, group-level selection narrowed the increase against the frozen preset from 4.03% to 2.67% at matched PSNR, and from 8.50% to 3.85% at matched luma SSIM. Every picture stayed within 0.5 dB. The selected GOP still used more bytes at matched quality than the frozen preset.

On the last Mud Creek GOP, the selector chose forward prediction for nine of ten groups. The stream used 0.04% more bytes at matched PSNR and 0.34% more at matched luma SSIM than the frozen preset. Measured from the decoded samples, the worst picture lost 0.452 dB against frozen Q84.

The previous and candidate decoders agreed on all 480 pictures in the fixed decode suite. Three alternating Windows Release pairs used five warmed runs per clip. The pooled medians were 566.31 fps for the previous decoder and 572.08 fps for the candidate, with other encodes active. Both averaged 73,159 managed allocation bytes per picture.

#### Super-resolution on buffered hidden references

A 2026-12-19 experiment reduced the coded width of hidden references and upscaled their reconstructions to the display width before dependent pictures used them. AV1Sharp, libaom and dav1d agreed on all 14 displayed pictures in each of two generated fixtures. The four hidden pictures in each fixture had a coded width of 128 or 142 samples in a 160-sample-wide stream. When those pictures were subsequently displayed, their samples also matched the encoder reconstruction. [AV1 super-resolution syntax](https://aomediacodec.github.io/av1-spec/#superres-params-syntax)

The table uses the first 30 pictures of each 720p source at leaf Q112 and hidden-reference Q70. IVF bytes include hidden packets, and quality scores include all displayed pictures. All three decoders agreed on the samples of every candidate in the table. The 1,024-wide Hermann trial and its control used deblocking and CDEF on the hidden references. The 1,138-wide trials and their controls disabled those filters on hidden references so the trial could handle a partial rightmost block.

| Scene | Hidden reference width and filter setting | IVF bytes | YUV PSNR (dB) | Luma SSIM |
|---|---|---:|---:|---:|
| Hermann Flood | 1,280, filtered | 96,543 | 44.4382 | 0.982382 |
| Hermann Flood | 1,024, filtered | 116,615 | 43.9897 | 0.981939 |
| Hermann Flood | 1,280, unfiltered | 97,385 | 44.4101 | 0.982123 |
| Hermann Flood | 1,138, unfiltered | 111,738 | 44.0511 | 0.981939 |
| Hermann Flood | Alternating 1,138 and 1,280, unfiltered | 102,615 | 44.1685 | 0.981922 |
| Shovelers | 1,280, unfiltered | 784,993 | 40.8483 | 0.980519 |
| Shovelers | 1,138, unfiltered | 846,266 | 40.4804 | 0.979303 |
| Shovelers | Alternating 1,138 and 1,280, unfiltered | 818,504 | 40.6679 | 0.979894 |

On filtered Hermann, narrowing all hidden references cut their coded frame payload from 45,294 to 38,102 bytes. The 22 displayed inter pictures grew from 15,266 to 42,530 bytes. Alternating widths narrowed the loss on both scenes. Against their corresponding full-width controls, the alternating GOPs still grew 5.37% on Hermann and 4.27% on Shovelers, with PSNR down 0.242 and 0.180 dB. The guard rejected every scaled candidate, including the additional Q66 trials. Hidden-reference scaling remains in the benchmark prototype.

#### Allocating quantization across buffered references and displayed pictures

The 2026-12-19 trials used the first 30 pictures of Hermann Flood and Shovelers with rolling four-picture groups and full-width references. Displayed inter pictures started at Q112. The hidden-reference quantizer in the table is the starting value before the encoder's existing refinement. The table shows each buffered candidate, including candidates the guard rejected.

| Scene | Hidden reference Q | IVF bytes | YUV PSNR (dB) | Luma SSIM | Guard |
|---|---:|---:|---:|---:|---|
| Hermann Flood | 56 | 105,979 | 44.7798 | 0.983342 | Buffered |
| Hermann Flood | 70 | 94,921 | 44.4554 | 0.982445 | Buffered |
| Hermann Flood | 82 | 91,157 | 44.2123 | 0.981688 | Low delay |
| Shovelers | 56 | 792,212 | 40.9555 | 0.981156 | Buffered |
| Shovelers | 70 | 785,835 | 40.8319 | 0.980569 | Buffered |
| Shovelers | 82 | 777,288 | 40.5975 | 0.979500 | Low delay |

Two searches retried each group from the same decoder reference state. One changed the hidden quantizer by ±12. The other moved the hidden and displayed quantizers in opposite directions, with hidden changes of ±5 or ±8. A candidate had to shrink the complete group, keep total squared error at or below the incumbent group's and keep every picture within 0.5 dB. The ordinary GOP guard still applied to the completed stream. All 84 retries kept the incumbent, and the four resulting streams reproduced their Q70 controls byte for byte.

An offline search allowed groups on Hermann to trade reconstruction error while keeping the sum within the incumbent's budget. Adding costs measured with each group's original references predicted a 1,475-byte saving. Re-encoding with the chosen quantizers changed those references and produced 97,376 bytes instead of 94,921. Pictures 13–16 used their original quantizers and still required 880 more bytes with the new references. YUV PSNR fell from 44.455447 to 44.436679 dB, and luma SSIM rose from 0.982445 to 0.982455. An earlier schedule also grew the GOP to 97,166 bytes.

On Shovelers, the same search predicted a 1,846-byte saving by changing two adjacent groups. Replaying the choices saved 1,028 bytes (0.13%), with YUV PSNR rising from 40.831925 to 40.846831 dB and luma SSIM from 0.980569 to 0.980668. The worst picture lost 0.32 dB against the Q70 control. The two changed groups saved 4,322 bytes, and later packets absorbed 3,294 bytes of that saving. Another two-group schedule, chosen using a looser reconstruction-error budget, grew the stream by 1,089 bytes. These schedules were selected from development measurements. The encoder preset stayed with its existing quantizer selection.

A sampled motion search used each decoded stream's past and future references to estimate luma prediction residuals on displayed inter pictures. The estimated residual cost moved in the same direction as displayed inter payload in 21 of 28 group comparisons between Q70 and the two other fixed settings. This estimate covers displayed inter payload only. The encoder still needs the hidden packet cost, the displayed reconstruction error and the effect on subsequent reference pictures.

The frozen eleventh set still had 948,514 excess bytes at the Q84 PSNR point. Interpolating each scene's existing libaom bracket puts 874,790 bytes of the gap in inter packets and 73,724 in keyframe packets. IVF framing was identical. The inter category includes hidden references as well as directly displayed pictures.

AV1Sharp, libaom and dav1d agreed on the candidate samples. A generated 28-picture stream also exercised quantizer changes on both sides of a keyframe and matched all three decoders. The production Windows Release video suite reproduced all 191 previous IVF hashes.

#### Measuring the following buffered group

The 2026-12-19 follow-up changed the quantizers in one four-picture group at a time and replayed the full 30-picture GOP. All other groups kept their original settings. The byte changes include all IVF packets for each range. In each scene, the comparison uses the full-width Q70 hidden-reference and Q112 displayed-picture control.

| Scene | First picture changed | Changed group bytes | Through following group bytes | Complete GOP bytes |
|---|---:|---:|---:|---:|
| Hermann Flood | 9 | −1,047 | −208 | +119 |
| Hermann Flood | 17 | −1,289 | −447 | −460 |
| Hermann Flood | 21 | −2,088 | −1,325 | −1,325 |
| Shovelers | 1 | −818 | +3,484 | +2,536 |
| Shovelers | 13 | +749 | −341 | +349 |
| Shovelers | 17 | −2,595 | −73 | +1,186 |

Two of the Hermann trials used fewer bytes over the complete GOP and lost enough quality to fail the total-error guard. The Shovelers change at picture 13 reduced both bytes and squared error over two groups. The rest of the GOP moved the final size above the control.

The adaptive prototype tries hidden-reference changes of ±5 and displayed quantizer changes of ∓2 for the current group. It re-encodes the following group at its original settings from each candidate reconstruction. The pair must use fewer bytes, keep total squared error at or below the incumbent pair's and keep each displayed picture within 0.5 dB. It commits the first group and then re-evaluates the next group with its new input state. A generated 28-picture stream exercised a selected change and decoded to the same samples in AV1Sharp, libaom and dav1d. With the experiment disabled, that fixture reproduced its original bitstream.

The adaptive search evaluated 12 alternatives on each scene. It reproduced Hermann's 94,921-byte control and changed three groups on Shovelers. The Shovelers GOP fell from 785,835 to 780,573 bytes (0.67%), with YUV PSNR rising from 40.831925 to 40.858661 dB and luma SSIM from 0.980569 to 0.980749. The worst picture lost 0.16 dB against the Q70 control. All six isolated candidates and both adaptive outputs matched in AV1Sharp, libaom and dav1d. The search stays experimental given the additional encodes and the small saving.

#### Entropy contexts across buffered pictures

A separate prototype saved the adapted cumulative distribution functions (CDFs) of each hidden reference and loaded them into the next hidden reference. On Hermann, Q68 and Q70 bracketed the control, with estimated size up 0.22% at matched PSNR and 0.36% at matched luma SSIM. On Shovelers, the same bracket saved 0.15% at matched PSNR and 0.17% at matched luma SSIM. The three decoders agreed across all four encodes.

Reusing entropy contexts on compound displayed pictures initially failed in all three decoders. Comparing the symbol intervals located the first mismatch at the intra/inter decision. In the compact encoder, that decision is coded by the compound mode when single and compound blocks can coexist. Carrying its adapted probabilities into the next picture restored decoder agreement. The generated fixtures exercised reuse from a previously displayed picture and from a future hidden reference, including switchable interpolation and Wiener restoration.

| Scene at hidden Q70 and displayed Q112 | IVF bytes | YUV PSNR (dB) | Luma SSIM |
|---|---:|---:|---:|
| Hermann Flood, control | 94,921 | 44.455447 | 0.982445 |
| Hermann Flood, reuse from the rolling past reference | 94,755 | 44.446100 | 0.982396 |
| Hermann Flood, reuse from the future hidden reference | 94,625 | 44.445011 | 0.982387 |
| Shovelers, control | 785,835 | 40.831925 | 0.980569 |
| Shovelers, reuse from the rolling past reference | 783,163 | 40.833789 | 0.980580 |
| Shovelers, reuse from the future hidden reference | 783,245 | 40.831949 | 0.980570 |

These are direct comparisons at fixed starting quantizers. The three decoders agreed across all 30 pictures of each output. The Windows Release checks reproduced all 191 existing IVF hashes with the CDF trial disabled. The changes remain in the experimental build.

#### Reference placement within Lakebed's quiet runs

The 2026-12-19 experiment used Lakebed pictures 0–29. It aligned buffered groups to the large source changes around pictures 4, 10, 16, 22 and 28. The control hid the final picture in each group. The interior setting hid the picture two places after the change when the group had room. Pictures following the hidden reference could predict from it in display order. A generated 28-picture stream exercised two interior references, and all three decoders agreed on the displayed samples.

The table gives complete candidate sizes, including hidden packets. The guard used the same low-delay Q84 control at 146,658 bytes, 43.285739 dB and 0.959218 luma SSIM. None of these candidates passed the guard.

| Placement and motion search | Hidden Q | Bytes | YUV PSNR (dB) | Luma SSIM |
|---|---:|---:|---:|---:|
| Group end, 64-pixel search | 80 | 161,227 | 43.719221 | 0.962839 |
| Interior, 64-pixel search | 80 | 161,465 | 43.706512 | 0.962742 |
| Group end, 64-pixel search | 88 | 154,897 | 43.350349 | 0.959453 |
| Interior, 64-pixel search | 88 | 154,678 | 43.328590 | 0.959210 |
| Interior, 128-pixel search on hidden references | 80 | 152,424 | 43.685795 | 0.962516 |
| Interior, 128-pixel search on hidden references | 88 | 147,740 | 43.326290 | 0.959134 |
| Group end, 128-pixel search on hidden references | 88 | 146,551 | 43.323359 | 0.959122 |

Moving the reference to the interior changed bytes by less than 0.2% with the 64-pixel search. At hidden Q88 and with the reference at the group end, wider search cut hidden frame payload from 104,904 to 95,435 bytes. Displayed inter payload grew from 12,485 to 13,608. The wider search made the full candidate 107 bytes smaller than low delay. Its five transition pictures still exceeded the 0.5 dB limit, with a worst loss of 0.632 dB. Restricting the transition to the future reference alone or moving the hidden reference to the transition itself did not produce an accepted GOP.

The interior Q80 candidate with wider search saved an estimated 5.01% at matched PSNR and 3.99% at matched luma SSIM against low delay. The PSNR match uses low-delay Q73 and Q74, and the SSIM match uses Q74 and Q79. The same candidate used 1.941× normal libaom's bytes at matched PSNR and 2.047× at matched luma SSIM. The reference estimates use the first GOP of the existing libaom CRF36 and CRF37 streams. Against low-delay Q74 directly, the buffered candidate lost more than 0.5 dB on all five transitions. The worst loss was 1.05 dB, and the mean PSNR of those five pictures fell from 44.28 to 43.36 dB.

Giving the transitions finer quantization under the Q74 guard used 176,503 bytes in the interior Q80 trial with a −30 displayed quantizer change. The same trial at the group end used 179,886 bytes and brought its worst picture loss to 0.423 dB. At Q84, raising the hidden quantizer and giving the transitions more bits reduced the hidden payload. The extra coded displayed pictures absorbed the saving. For example, hidden Q94 reduced hidden payload to 93,467 bytes with wider search and raised displayed inter payload from 13,608 to 47,578 bytes. Disabling rate-distortion skip on the transitions produced 157,028 bytes against the Q76 control's 157,257, with a worst picture loss of 0.636 dB.

On that last candidate, luma accounted for all excess squared error in the five transition pictures. Both chroma planes had lower error than the Q76 control. A calculation using the two decoded streams found that matching the control on the 10–23 superblocks with the largest excess per picture would have reached the 0.5 dB limit. Three trials used these measurements to assign finer quantizers to the highest-error 24 or 48 superblocks per transition picture. They used 159,383–162,447 bytes and the best worst-picture loss was 0.540 dB. All three kept low delay under the guard.

AV1Sharp, libaom and dav1d agreed on the candidate samples in the comparison. With the experiments disabled, the Windows Release video checks reproduced all 191 existing IVF hashes.

#### Luma coefficient rate and error on Lakebed transitions

The 2026-12-19 trace reproduced the Q76-guarded candidate byte for byte. It attributes range-coder interval costs to coefficient syntax, DC, low-frequency AC and higher-frequency AC. Low-frequency AC covers DCT positions whose horizontal and vertical frequency indices sum to three or less. Non-DCT transforms are counted separately.

| Five-picture role | Coefficient syntax (bits) | DC (bits) | Low AC (bits) | Higher AC (bits) | Other transforms (bits) |
|---|---:|---:|---:|---:|---:|
| Hidden references | 50,937 | 34,327 | 175,130 | 428,332 | 10,304 |
| Displayed transitions | 7,814 | 4,084 | 18,523 | 25,804 | 1,741 |

The displayed transitions skipped residuals on 4,205,312 of their 4,608,000 luma samples. Those skipped samples contributed 91.6% of the candidate's luma squared error before loop filtering. On the final decoded pictures, the mean-free error accounted for 72.9% of the excess luma squared error against low delay when measured in uniform 8×8 windows. The windows are a diagnostic and do not follow the coded partition tree.

Extending the coefficient scan on displayed transitions increased the candidate from 157,028 to 157,156 bytes and left the worst picture loss at 0.636 dB. Enabling directional transforms on those pictures produced 157,171 bytes at the same worst loss. Lowering the rate penalty for higher AC coefficients produced 164,777 bytes at the same worst loss. Halving the early skip error budget reduced the skipped share of luma squared error to 77.7% and brought the candidate to 160,823 bytes. Its worst picture loss remained 0.636 dB. Increasing the high-frequency rate penalty on hidden references, together with a tighter displayed skip budget, produced 190,212 bytes and a worst picture loss of 0.504 dB.

An alternate motion search on skipped blocks selected 44 local vectors on the five transitions. It produced 157,105 bytes and left the worst loss at 0.636 dB. Combining it with a higher rate penalty on hidden-reference AC coefficients produced 187,425 bytes, with a worst loss of 0.504 dB. The guard retained the 157,257-byte low-delay control throughout. AV1Sharp, libaom and dav1d agreed on the candidate samples. All 191 previous IVF fixtures reproduced their hashes with the experiments disabled.

#### Restoration on Lakebed's transition pictures

The 2026-12-19 comparison captured the deblocked luma and the post-CDEF luma from the Q76-guarded candidate. Capturing the planes reproduced the candidate bitstream. The captured output of the Wiener filter matched the decoded luma on all five transitions. The three decoders agreed across the complete 30-picture stream.

The restoration search fit the self-guided filter and refined the existing Wiener taps on the same captured samples. For each of the 220 luma restoration units per picture, it compared Wiener, self-guided restoration and leaving the unit unchanged. The price includes the filter choice and parameters per unit, with the original chroma Wiener parameters included in the running entropy estimate. The unpriced search removes the syntax penalty from the same candidate search. [AV1 loop-restoration unit syntax](https://aomediacodec.github.io/av1-spec/#read-loop-restoration-unit-syntax)

| Picture | Squared error to recover for the 0.5 dB limit | Recovered with rate priced | Recovered with rate ignored | Estimated extra restoration bits | Estimated loss after priced search (dB) |
|---|---:|---:|---:|---:|---:|
| 4 | 58,834 | 23,309 | 48,050 | 168 | 0.539 |
| 10 | 103,306 | 28,117 | 45,474 | 374 | 0.582 |
| 16 | 92,807 | 22,112 | 45,374 | 202 | 0.577 |
| 22 | 120,284 | 28,435 | 48,415 | 217 | 0.601 |
| 28 | 115,723 | 24,135 | 33,109 | 173 | 0.608 |

With Wiener refinement and signalling priced, the search recovered 20.9–39.6% of the deficit. The five transitions would add about 142 bytes of estimated restoration syntax. Even with the rate penalty removed, the best tested filters fell short on each picture. The test stopped at the sample and signalling estimates. The probing build reproduced all 191 existing Windows Release video fixture hashes with capture disabled.

A separate rate-free check searched integer translations of 16×16 luma blocks from up to four source pictures after each transition. It tested 4.39–4.65 million squared sample levels of prediction error per transition using those uncompressed pictures and a choice of reference for each block. The Q76 low-delay reconstruction used 2.66–2.94 million. This comparison measures integer prediction error before residual coding.

#### Wider motion candidate pools

The 2026-12-19 trial gave the existing final motion ranker 16 coarse candidates instead of six. A second trial also extended the full-pixel coarse grid from eight pixels to 16. The number of motion choices in the bitstream stayed the same. Both trials kept the frozen source and forced keyframes every 30 pictures.

On the first 30 Madeira pictures, widening the pool alone saved 0.43% at matched PSNR against the six-candidate control. Widening both the pool and the grid saved 0.76%. Both PSNR estimates interpolate between Q82 and Q84. On Lakebed's first GOP, widening the pool alone reproduced the Q84 control. Widening the grid added 289 bytes and raised PSNR by 0.009 dB.

Across all 120 Madeira pictures, widening both the pool and the grid reduced the Q84 stream from 565,277 to 560,358 bytes. PSNR moved from 43.893465 to 43.876204 dB and luma SSIM from 0.966430 to 0.966347. The worst picture lost 0.15 dB. The matched estimates interpolate the wider search's Q82 and Q84 outputs.

| Match on 120 Madeira pictures | Estimated bytes | Saving against six candidates | Size vs. normal libaom |
|---|---:|---:|---:|
| 43.893465 dB YUV PSNR | 564,204 | 0.19% | 2.340× |
| 0.966430 luma SSIM | 563,251 | 0.36% | 2.240× |

The wider Q84 search used about 42,638 fewer estimated luma coefficient bits and 493 more motion bits. AV1Sharp, libaom and dav1d agreed on the outputs. The full Madeira streams kept keyframes at 0, 30, 60 and 90. With the experiment disabled, Windows Release reproduced all 191 existing IVF hashes.

#### Pricing residuals when ranking motion candidates

The 2026-12-19 trials held the 16-pixel coarse search radius and 16-candidate pool fixed on Lakebed and Madeira. The first GOP comparison changed how the encoder ranked those candidates. The pixel-error variants measured 8×8 luma squares on 32- or 48-pixel grids. The first rate estimate added quantized luma coefficient cost. A second estimate used clipped reconstruction on all three planes and included the frame translation header. The block-level trial kept the original frame ranking. It compared each block's winning vector with the best alternate within 12.5% of its prediction error, pricing residuals, skip and motion with the block's current contexts.

On Lakebed's first GOP, the 32-pixel luma grid saved 0.96% at matched PSNR. The three-plane rate estimate saved 0.85% at matched PSNR and 0.92% at matched luma SSIM. Block-level rate scoring saved 1.09% and 1.15%. On Madeira's first GOP, the three-plane estimate changed matched size by less than 0.1% on both metrics. At Q84, block-level scoring saved 0.38%, with PSNR down 0.007 dB and luma SSIM down 0.000016.

| 120-picture comparison | Q84 bytes | Q84 YUV PSNR (dB) | Q84 luma SSIM | Saving at matched PSNR | Saving at matched luma SSIM |
|---|---:|---:|---:|---:|---:|
| Lakebed, original ranking | 641,000 | 43.363779 | 0.956860 | | |
| Lakebed, 48-pixel luma grid | 638,387 | 43.361854 | 0.956818 | 0.36% | 0.28% |
| Lakebed, block-level scoring | 634,679 | 43.355032 | 0.956775 | 0.77% | 0.75% |
| Madeira, original ranking | 560,358 | 43.876204 | 0.966347 | | |
| Madeira, block-level scoring | 559,154 | 43.881150 | 0.966387 | 0.21% (direct) | 0.21% (direct) |

Lakebed's matched estimates interpolate between Q82 and Q84. The block-level variant uses 2.336× normal libaom's bytes at matched PSNR and 2.431× at matched luma SSIM on Lakebed. At Madeira's measured block-level scores it uses 2.333× and 2.231×. Across Lakebed at Q84, block-level scoring cut 40,669 estimated motion bits and 6,634 estimated luma coefficient bits. Madeira saved 12,474 estimated motion bits and spent 6,245 more estimated luma coefficient bits.

The Lakebed rerun with the stronger 128-pixel local search reduced Q84 from 506,533 to 505,125 bytes. PSNR moved from 43.342667 to 43.341112 dB and luma SSIM from 0.956522 to 0.956498. Interpolating between Q82 and Q84 now puts the block-level gain at 0.24% at matched PSNR and 0.22% at matched luma SSIM. The estimated sizes are 1.871× and 1.961× normal libaom. At Q84 the change cut 24,456 estimated motion bits and spent 13,537 more estimated luma coefficient bits.

AV1Sharp, libaom and dav1d agreed on the decoded samples. The full streams kept keyframes at 0, 30, 60 and 90. The worst picture losses for block-level scoring were 0.06 dB on Lakebed with the 64-pixel search, 0.07 dB with the 128-pixel search and 0.12 dB on Madeira. All 191 Windows Release IVF fixtures retained their hashes with the trials disabled. The ranking experiments remain outside the preset.

#### Which libaom settings account for the difference

The same 120-picture Lakebed and Madeira sources were encoded with libaom at `-cpu-used 8`, one thread and the same four keyframes. Each row changes one set of options from the normal reference. The percentages compare interpolated libaom sizes at the measured Q84 scores of AV1Sharp's block-level trial. Both scores were bracketed on every curve.

| libaom change | Lakebed PSNR | Lakebed luma SSIM | Madeira PSNR | Madeira luma SSIM |
|---|---:|---:|---:|---:|
| Inter DCT only (`-use-inter-dct-only 1`) | −0.08% | −0.40% | +0.28% | +0.16% |
| Disable rectangular, 1:4 and A/B partitions | +1.19% | +0.77% | +2.15% | +1.09% |
| Disable masked, distance-weighted and one-sided compound | 0.00% | 0.00% | 0.00% | 0.00% |
| `-arnr-strength 0 -arnr-maxframes 1` | +3.30% | +2.31% | +12.45% | +12.85% |
| `-lag-in-frames 12` | +18.15% | +14.84% | +16.04% | +16.03% |
| `-lag-in-frames 6` | +29.05% | +30.92% | +35.22% | +32.26% |

The three compound switches reproduced the normal streams byte for byte at the sampled CRFs. This tests those switches on this preset. Lookahead length had the largest effect among the settings tested, with a larger effect from the temporal filtering settings on Madeira than on Lakebed. The controls measure how much these changes cost the reference encoder. Their sizes do not change the normal libaom acceptance baseline.

FFmpeg's frame headers show how the reference structure changes. The counts below are from one representative stream per setting near the target PSNR. The bytes are frame OBU payload and exclude keyframes and framing. At six-picture lookahead, both scenes coded every inter picture for immediate display.

| Scene and libaom lookahead | CRF | Hidden inter pictures | Hidden inter bytes | Directly displayed inter pictures | Directly displayed inter bytes |
|---|---:|---:|---:|---:|---:|
| Lakebed, default | 38 | 45 | 152,469 | 72 | 13,574 |
| Lakebed, 12 pictures | 33 | 28 | 102,510 | 91 | 84,974 |
| Lakebed, 6 pictures | 28 | 0 | 0 | 116 | 194,898 |
| Madeira, default | 36 | 45 | 140,049 | 71 | 26,554 |
| Madeira, 12 pictures | 30 | 28 | 97,500 | 88 | 123,125 |
| Madeira, 6 pictures | 29 | 0 | 0 | 116 | 239,763 |

#### Choosing the split in a hidden-reference hierarchy

The 2026-12-19 experiment kept the group endpoint fixed and compared the midpoint with up to two nearby positions at each branch. The ranking scored 8×8 luma blocks on an 80-pixel staggered grid. It estimated integer motion, quantized residual rate and clipped reconstruction error for coding the proposed hidden reference and for predicting the other pictures in the branch. Dependent pictures used the proposed anchor's source samples as a proxy until the full encode reconstructed it.

The test used the first 30 pictures of Lakebed and Madeira. Lakebed used nine-picture groups and Madeira used sixteen. Each row brackets the low-delay control's quality using complete GOPs. The same keyframe quantizer and 30-picture cadence applied to both hierarchy variants.

| Scene and match | Low-delay bytes | Fixed midpoint, estimated bytes | Sampled split, estimated bytes | Sampled split vs. fixed |
|---|---:|---:|---:|---:|
| Lakebed, 43.253618 dB YUV PSNR | 134,737 | 160,442 | 158,995 | −0.90% |
| Lakebed, 0.958913 luma SSIM | 134,737 | 159,699 | 157,433 | −1.42% |
| Madeira, 44.849358 dB YUV PSNR | 157,428 | 157,329 | 157,447 | +0.07% |
| Madeira, 0.975865 luma SSIM | 157,428 | 157,878 | 158,032 | +0.10% |

Lakebed's estimated matched-PSNR file still cost 18.00% more than the low-delay control with 128-pixel search. On Madeira, the nearest measured sampled-split encode below the target, at Q108, was byte-identical to the fixed split. Both used 150,582 bytes and lost more than 0.5 dB on nine pictures. The existing GOP guard kept the low-delay stream at every measured point.

On Madeira, the four pictures outside the 0.5 dB limit in the Q104 sampled hierarchy were coded displayed leaves. Giving those leaves and other pictures up to two finer-quantizer retries brought the worst loss below the 0.5 dB limit in the first Q104 and Q106 guarded trials. The Q104 candidate was 154,271 bytes against a 162,391-byte low-delay control using the same luma coefficient settings. The whole GOP still lost 0.104 dB. The guard requires both the per-picture limit and total squared error at or below low delay, so it kept the baseline.

The tighter retry sweep used the 159,033-byte low-delay control with chroma coefficient optimization enabled. The fixed hierarchy at Q106 produced 158,278 bytes, passed the per-picture limit with a worst loss of 0.408 dB and missed the total-error limit by 0.033 dB. The sampled Q104 split met both quality limits at 160,263 bytes. The guard kept the low-delay control for all five settings. These brackets leave room to test selective refinements on a few displayed leaves while keeping the hidden references fixed.

An alternate split can leave one picture between references. On Madeira at Q126, the branch used a slot before writing its pending hidden picture, so picture 26 displayed the old contents. The encoder now flushes pending references before the display instruction. The repaired experimental stream kept its byte count and raised picture 26 from 31.80 to 43.31 dB. FFmpeg's frame headers confirm that the reference and display instructions now occur in that order in packet 26. AV1Sharp, libaom and dav1d agreed on the repaired output. The Windows Release build retained all 191 existing IVF fixture hashes with the change in place.

#### Allocating bytes between displayed pictures

The Madeira Q106 trial kept the hidden references and keyframe fixed. It encoded one finer-quantizer alternative for each displayed leaf that does not refresh a reference slot. A byte-budget search chose the eligible packets that recovered the most decoded squared error. The encoder then decoded the assembled GOP and checked that every measured error matched the predicted result.

The starting candidate used 158,278 bytes against a 159,033-byte low-delay control and needed to recover 670,070 in total squared sample error. A two-step reduction in leaf quantizer did best among the one-direction trials. Six packet changes used 707 bytes and recovered 262,895 of the deficit. The 158,985-byte result scored 44.837559 dB and 0.975699 luma SSIM, compared with 44.857580 dB and 0.975857 for the control. It missed the total-error limit, so the guard kept low delay.

Allowing both coarser and finer leaf choices brought the Q105 stream from 159,557 to 159,027 bytes and raised PSNR from 44.848045 to 44.855738 dB. The worst picture loss remained 0.38 dB. The result was six bytes smaller than low delay and still 0.001842 dB below the total-error limit. The guard retained the low-delay stream.

At the control's PSNR, interpolating the libaom CRF 34 and 35 results gives 74,874 bytes, or about 93,592 bytes at the 1.25× target. The following counts are measured frame OBU payloads. The libaom samples are from the bracketing CRFs.

| First Madeira GOP | Keyframe bytes | Hidden inter bytes | Directly displayed inter bytes |
|---|---:|---:|---:|
| AV1Sharp Q106 before leaf changes | 23,567 | 91,548 | 42,565 |
| AV1Sharp Q106 after leaf changes | 23,567 | 91,548 | 43,272 |
| libaom CRF 34 | 18,093 | 47,426 | 14,266 |
| libaom CRF 35 | 17,277 | 43,737 | 12,744 |

The unchanged keyframe and hidden references alone account for 115,115 bytes. Even if every directly displayed inter picture were free, that payload would be 21,523 bytes above the target at the control's PSNR. The reference trace also shows a difference in quantizer allocation. AV1Sharp's hidden pictures used Q71–100. The libaom CRF 35 stream used Q73 for the first long-range reference and Q110–140 for the other hidden pictures.

#### Longer and coarser hidden references on Madeira

A 22-picture first group gave the managed encoder the same hidden-picture positions as the normal libaom stream on this GOP. At Q106 and the original quantizer offsets, hidden inter payload dropped by 10,359 bytes from the 16-picture hierarchy. Directly displayed inter payload rose by 14,051 bytes. The 22-picture encode used more space and still fell short of the low-delay control's PSNR.

| First Madeira GOP at Q106 | IVF bytes | Hidden inter bytes | Displayed inter bytes | PSNR vs. low delay (dB) | Worst picture loss (dB) |
|---|---:|---:|---:|---:|---:|
| 16-picture groups, original quantizers | 158,278 | 91,548 | 42,565 | −0.033 | 0.408 |
| 16-picture groups, children +12 Q | 153,916 | 77,604 | 52,147 | −0.257 | 1.010 |
| 22-picture groups, original quantizers | 161,964 | 81,189 | 56,616 | −0.023 | 0.474 |
| 22-picture groups, children +12 Q and short root +36 Q | 155,981 | 63,831 | 67,991 | −0.281 | 1.172 |
| 22-picture groups, children +24 Q and short root +36 Q | 156,737 | 55,217 | 77,361 | −0.479 | 1.788 |
| 29-picture group, original quantizers | 156,988 | 79,819 | 53,004 | −0.182 | 0.684 |

The smallest hidden payload came from coarsening the children and short root, with most of that saving absorbed by the displayed pictures. All settings kept the same keyframe payload. AV1Sharp, libaom and dav1d agreed on the experimental streams. The GOP guard retained low delay throughout.

#### Filtering the long reference and its first child on Madeira

The 2026-12-19 trial kept the 22-picture layout, Q106 and the same GOP guard. The motion-aligned filter used up to three neighbouring source pictures on each side of the main hidden reference at picture 22 and its first child at picture 11. The unfiltered run reproduced the earlier stream byte for byte. The low-delay control used 159,033 bytes.

| First Madeira GOP | IVF bytes | Hidden inter bytes | Displayed inter bytes | PSNR vs. low delay (dB) | Worst picture loss (dB) |
|---|---:|---:|---:|---:|---:|
| Unfiltered | 161,964 | 81,189 | 56,616 | −0.023 | 0.474 |
| Strength 2 | 161,314 | 80,207 | 56,948 | −0.043 | 0.532 |
| Strength 6 | 161,841 | 79,800 | 57,881 | −0.053 | 0.709 |
| Strength 2, coarser child and short root | 156,445 | 63,312 | 68,974 | −0.305 | 1.154 |
| Strength 6, coarser child and short root | 155,374 | 63,003 | 68,211 | −0.331 | 1.169 |
| Root intra block refresh | 161,179 | 80,103 | 56,917 | −0.020 | 0.513 |
| Root intra block refresh and strength 2 | 160,429 | 79,077 | 57,193 | −0.025 | 0.517 |

With strength 2, picture 11 used 923 fewer bytes and picture 22 used 822 more. The root's automatic quality adjustment moved from Q71 to Q64 at strength 2 and to Q58 at strength 6. At strength 6, picture 11 itself exceeded the 0.5 dB limit. Intra block refresh allowed coding weakly predicted blocks spatially in the long root. With filtering it saved 1,535 bytes against the unfiltered hierarchy. It remained larger than low delay and missed both quality limits.

Filtering only picture 11 at strength 2 produced 163,347 bytes at 0.052 dB above low delay. Interpolating the Q106 and Q108 outputs at the low-delay scores gives 161,965 bytes at matched PSNR and 162,376 bytes at matched luma SSIM. Those are 0.22% and 0.03% smaller than the unfiltered hierarchy and 1.84% and 2.10% larger than low delay. The unfiltered bracket uses Q104 and Q106. Removing the 0.9 dB quality reserve for the long root brought the child-only Q106 encode to 161,465 bytes, with a GOP loss of 0.090 dB. It passed the per-picture limit by 0.001 dB and still used 2,432 more bytes than low delay.

Keeping the coarser hidden references and coding separate display corrections left the prediction references in place. The unfiltered correction trial raised the candidate from 155,981 to 165,852 bytes and recovered 0.099 dB across the GOP. With strength 6, corrections raised the candidate from 155,374 to 167,531 bytes and recovered 0.125 dB. Worst picture losses remained 0.557 and 0.599 dB respectively. AV1Sharp, libaom and dav1d agreed on the candidate samples. All 14 guarded trials emitted the identical low-delay stream.

#### Guarding wider local motion search across the three development clips

The 2026-12-19 replay compared the archived eleventh-set Q84 streams with standalone low-delay encodes using 128-pixel local search. The source hashes and 30-picture keyframe cadence matched. The frozen launcher predates the 128-pixel option, so the trial used the current Windows Release encoder and replayed the frozen command's low-delay settings. With only the original motion range, the current encoder reproduced the frozen Lakebed file byte for byte.

The selector required each alternative GOP to use fewer bytes, stay within 0.5 dB on every picture and have total squared error at or below the incumbent. For Lakebed, all four wide Q84 GOPs met the individual limit and failed the total-error check. Q82 passed at pictures 30, 60 and 90. Q81 passed for the first GOP. On Madeira, Q84 passed at pictures 30 and 60, saving 292 bytes in total. The selector kept all four Hermann GOPs because the wider result was larger in each case.

| Scene at the frozen Q84 operating point | Frozen bytes | Selected bytes | Selected YUV PSNR (dB) | Selected luma SSIM |
|---|---:|---:|---:|---:|
| Hermann Flood | 477,989 | 477,989 | 44.287206 | 0.982237 |
| Lakebed Transect | 696,825 | 521,128 | 43.440120 | 0.957463 |
| Madeira Runup | 563,018 | 562,726 | 43.921189 | 0.966647 |

Lakebed saved 25.21% directly. The largest per-picture loss from any of its selected GOPs was 0.23 dB. The pooled result uses 1.972× normal libaom's bytes at matched PSNR and 2.065× at matched luma SSIM, compared with 2.210× and 2.309× for the same frozen Q84 files using the same closer reference brackets. The pooled savings against the interpolated frozen curves were 10.70% at PSNR and 10.49% at luma SSIM. Keeping the same nominal quantizer with no retries saved 0.05% and 0.01% respectively.

At matched PSNR the selected files still have 769,814 excess bytes. Inter packets account for 697,838 of those bytes, with Madeira contributing 293,290. Every Lakebed GOP had 19 picture changes within one mean luma level and five changes of at least six levels. None of the Hermann or Madeira GOPs had changes in either range. The cadence measurement separates these development clips. An unused set is needed to establish whether it can select the wider search reliably.

The two unguarded Lakebed encodes at the same Q84 isolate the rate difference. The twenty large changes fell from 516,330 to 331,448 packet bytes with wider search. All other inter packets grew from 38,750 to 39,927 bytes. On the twenty changes the encoder's estimated luma coefficient rate fell from 3.30 to 2.22 million bits, and estimated motion rate fell from 431,000 to 215,000 bits.

The four-point replay used one fixed rule. On qualifying GOPs, it tried 128-pixel search at three quantizer steps finer than low delay, with the original keyframe quantizer. The initial cross-point pass had reused the Q84 keyframe quantizer. The table uses the corrected runs, which kept key quantizers 53, 58, 63 and 68 respectively. All sixteen Lakebed GOPs passed both quality limits. The worst picture loss was 0.268 dB. Hermann and Madeira retained their frozen streams in the four-point comparison because their source changes did not meet the cadence condition.

| Operating point | Lakebed frozen bytes | Lakebed selected bytes | Pooled PSNR size vs. libaom | Pooled luma SSIM size vs. libaom |
|---|---:|---:|---:|---:|
| Q74 | 795,259 | 609,781 | 1.912× | 1.980× |
| Q79 | 741,689 | 562,004 | 1.938× | 2.033× |
| Q84 | 696,825 | 525,757 | 1.972× | 2.063× |
| Q89 | 655,396 | 492,850 | 2.008× | 2.097× |

This is a development result on footage used to design the condition. AV1Sharp, libaom and dav1d agreed on the decoded samples and all assessed streams kept keyframes at 0, 30, 60 and 90. The candidate for the next unused set requires at least 15 changes of at most one mean luma level and at least three changes of six levels or more inside a 30-picture GOP. It keeps the incumbent quantizer for the keyframe and uses the existing two quality limits to select the output.

#### Twelfth reserved camera set

The 2026-12-19 test used three 120-picture USGS clips prepared before encoding. The fixed rule tried 128-pixel low-delay motion search at three quantizer steps finer than the incumbent low-delay setting for qualifying GOPs, with the same keyframe quantizer. It then compared bytes, total squared error and the 0.5 dB per-picture limit against the incumbent. Both encoders used 720p, 30 fps and keyframes at 0, 30, 60 and 90. The normal libaom reference used one thread, `-cpu-used 8`, the same cadence and a CRF sweep. [Big Sioux River time-lapse](https://www.usgs.gov/media/videos/big-sioux-river-akron-iowa-june-2024), [Igning River aerial footage](https://www.usgs.gov/media/videos/rusting-rivers-b-roll-igning-river-alaska), [American Samoa seafloor](https://www.usgs.gov/media/videos/polymetallic-nodules-seafloor-offshore-american-samoa)

| Scene | Quiet changes per GOP | Large changes per GOP | Qualifying GOPs |
|---|---:|---:|---:|
| Big Sioux River | 20 | 9 | 4 |
| Igning River | 0 | 29 | 0 |
| American Samoa seafloor | 5 | 23–24 | 0 |

Big Sioux selected wider search for the first GOP at Q74 and Q84, saving 749 and 1,222 bytes respectively. All other Big Sioux trials were larger than the incumbent. Wider search improved Q84 total PSNR by 0.199–0.242 dB per GOP in the unselected trials as well as the selected one. Igning and Samoa kept their incumbent encodes.

| Operating point | Frozen bytes | Selected bytes | Selected size vs. libaom at matched PSNR | Selected size vs. libaom at matched luma SSIM |
|---|---:|---:|---:|---:|
| Q74 | 7,881,653 | 7,880,904 | 1.339× | 1.469× |
| Q79 | 7,219,167 | 7,219,167 | 1.334× | 1.439× |
| Q84 | 6,689,265 | 6,688,043 | 1.348× | 1.454× |
| Q89 | 6,208,844 | 6,208,844 | 1.344× | 1.437× |

The cadence rule missed the 1.25× threshold at all four points. At the measured PSNR scores, reaching it would still require cutting 6.3–7.3% from the selected files. The frozen preset used 1.334–1.351× at matched PSNR on these same sources. AV1Sharp, libaom and dav1d agreed on all twelve selected streams, and each stream had 120 displayed pictures with the prescribed keyframe cadence.

In a separate source diagnostic, searching up to 128 pixels instead of 32 reduced sampled luma prediction error on large picture changes from 8.261 to 5.185 levels on Big Sioux, 10.222 to 9.235 on Igning and 6.806 to 5.560 on Samoa. The probe used integer vectors and original source pictures. It measured prediction error before coefficients and signalling. On Samoa's first GOP, the wider low-delay Q84 encode saved 877 bytes directly and lost 0.024 dB. Interpolating the wider Q81 and Q84 results gave 202,362 bytes at matched PSNR and 202,325 at matched luma SSIM, compared with 202,291 bytes for the narrow low-delay control.

At Q84, Igning accounted for 858,686 of the pooled 1,726,290 excess bytes at matched PSNR. Its excess included 707,348 inter-packet bytes and 151,338 keyframe bytes. Across all three scenes, inter packets accounted for about 1.45 MB of excess and IVF overhead was equal. The estimates use the closer libaom CRF brackets.

The Q84 Igning stream used 1,866,419 bytes in 28 hidden-frame OBU payloads and 604,142 bytes in 88 directly displayed inter-frame OBUs. The nearby libaom CRF 27 stream used 1,546,287 and 335,366 bytes for those roles. On Big Sioux, the selected Q84 stream coded no hidden inter pictures. At CRF 37 libaom spent 1,428,585 bytes on hidden inter pictures and 22,560 on directly displayed inter pictures. These OBU counts come from measured streams at their actual quality scores. The matched comparison interpolates whole IVF sizes.

The Igning reference controls kept the same four keyframes. With alternate references disabled and lookahead enabled, libaom used 36.22% more bytes at matched PSNR and 52.69% more at matched luma SSIM than normal libaom. Disabling lookahead as well raised those increases to 74.43% and 91.79%.

| Igning Q84 quality match | Normal libaom bytes | Alternate references off | Alternate references and lookahead off | AV1Sharp bytes |
|---|---:|---:|---:|---:|
| 37.426210 dB YUV PSNR | 2,594,427 | 3,534,036 | 4,525,542 | 3,453,113 |
| 0.963278 luma SSIM | 2,289,866 | 3,496,373 | 4,391,820 | 3,453,113 |

#### Longer reference groups on Igning River

The 2026-12-19 trial used the first 30 pictures and the exact first GOP from the frozen Q84 stream. Every candidate kept the original Q63 keyframe quantizer and used that stored GOP's per-picture error as the guard reference. The incumbent used 911,995 bytes at 37.406784 dB and 0.963919 luma SSIM. Interpolating the same first GOP from the normal libaom streams puts it at 1.387× libaom's bytes at matched PSNR and 1.580× at matched luma SSIM.

| First Igning GOP | IVF bytes | Hidden inter bytes | Displayed inter bytes | YUV PSNR (dB) | Worst picture loss (dB) |
|---|---:|---:|---:|---:|---:|
| Frozen four-picture groups | 911,995 | 484,678 | 183,059 | 37.406784 | 0 |
| Ten-picture hierarchy, Q108 | 1,039,856 | 572,980 | 222,599 | 37.270636 | 1.653 |
| Ten-picture hierarchy, Q112 | 1,001,520 | 556,648 | 200,596 | 37.198218 | 1.685 |
| Ten-picture hierarchy, Q112, rolling leaf span four | 1,000,064 | 556,648 | 199,140 | 37.208577 | 1.685 |
| Ten-picture hierarchy, Q116 | 985,912 | 523,239 | 218,397 | 37.050998 | 1.905 |
| Fourteen-picture hierarchy, Q112 | 1,112,435 | 563,727 | 304,431 | 37.090635 | 1.862 |

The ten-picture hierarchy coded twelve hidden pictures, compared with seven for the incumbent. Its first two long references landed at pictures 10 and 20, as in the libaom CRF 27 stream. That layout still cost more in both inter-picture roles at Q112. Pictures 12 and 24, both hidden in the hierarchy and later displayed from a slot, each lost more than 1 dB at Q108 and Q112. The guard retained the incumbent throughout the initial sweep.

Starting the final long reference 24 quantizer steps coarser reduced hidden payload at Q112 from 556,648 to 533,010 bytes. Displayed inter payload rose from 200,596 to 262,099 bytes. The adjusted GOP used 1,039,386 bytes at 37.164 dB, compared with 1,001,520 bytes at 37.198 dB before the adjustment. The same change at Q108 also grew the GOP, by 18,200 bytes. The guard retained the four-picture incumbent in both cases.

With rolling displayed references, three-picture groups used 1,016,593 bytes and six-picture groups used 964,050 bytes. The six-picture change saved 53,405 hidden OBU payload bytes against the frozen incumbent. Displayed inter payload grew by 105,464 bytes. Neither grouping passed the size check.

Using the archived incumbent's decoded errors for the encoder's reference and displayed-picture quantizer retries produced a four-picture Q112 GOP of 907,121 bytes. It was 4,874 bytes smaller and 0.129 dB higher than the incumbent, with a worst picture loss of 0.325 dB. It used 50,491 more hidden payload bytes and 55,364 fewer displayed inter bytes. Extending only hidden-reference local search to 128 pixels grew that retargeted GOP by 3,584 bytes. Allowing global affine motion on hidden references reproduced it byte for byte.

The hidden-picture rate trace reproduced the retargeted bitstream byte for byte. Across its seven hidden pictures, luma coefficients accounted for an estimated 3.65 million bits, or 85.29% of the tile payload. Motion accounted for 474,001 bits, or 11.08%.

The full-clip Q112 run selected only its opening GOP. It used 3,448,239 bytes at 37.458287 dB and 0.963632 luma SSIM. Interpolating the frozen encoder curve gives savings of 0.94% at matched PSNR and 1.26% at matched luma SSIM. The same stream used 1.319× and 1.491× normal libaom's bytes at its two measured quality scores. AV1Sharp, libaom and dav1d agreed on the decoded samples.

| Retargeted four-picture GOP, pictures 0–29 | IVF bytes | YUV PSNR (dB) | Luma SSIM | Worst picture loss (dB) | Guard result |
|---|---:|---:|---:|---:|---|
| Q113 | 896,835 | 37.476437 | 0.964854 | 0.310 | Selected |
| Q114 | 882,922 | 37.410568 | 0.964292 | 0.344 | Selected |
| Q116 | 862,238 | 37.280872 | 0.963235 | 0.343 | Total error |

Q114 saved 29,073 bytes on this GOP. The Q116 trial passed the per-picture limit and fell short by 0.126 dB across the GOP. Interpolating squared error between Q112 and Q116 estimated the opening GOP's total-error boundary at Q113.996. Encoding at Q114 cleared that limit by 0.004 dB. The same estimate gave Q115.370, Q114.365 and Q115.720 for the remaining GOPs. These are estimates to guide trial quantizers. The guard checks the decoded output.

The full-clip Q114 run selected the GOPs starting at pictures 0 and 60, saving 50,262 bytes in total. The Q116 run passed the per-picture limit and exceeded the total-error limit on all four GOPs. An offline choice of the smallest accepted GOP among Q112, Q114, Q116 and the incumbent reproduced the Q114 result. Reapplying the guard to the assembled stream reproduced its bytes exactly.

The assembled clip used 3,402,851 bytes at 37.431 dB YUV PSNR and 0.963491 luma SSIM. It saved 1.58% at matched PSNR and 2.12% at matched SSIM against the frozen AV1Sharp curve. It used 1.310× and 1.477× normal libaom's bytes at those quality levels. AV1Sharp, libaom and dav1d decoded identical samples for all 120 displayed pictures. The four keyframes remained at pictures 0, 30, 60 and 90.

Replacing only the Igning Q84 stream in a replay of the three scenes saved 0.75% of the pooled bytes directly. The pooled ratios were 1.337× libaom at matched PSNR and 1.439× at matched luma SSIM. Igning was used to choose the quantizer, so this is a development result.

#### Coefficient rate estimates on hidden references

The Q114 control reproduced the earlier Igning opening GOP byte for byte. Simulating coefficient probability updates within each transform during coefficient selection on hidden references saved 774 bytes and raised YUV PSNR by 0.027 dB. The hidden pictures grew by 694 bytes and the coded displayed pictures used 1,468 fewer bytes. Their references had changed, while the keyframe packet and displayed-picture encoder settings were identical. The largest picture loss against the frozen stream was 0.335 dB, within the 0.35 dB guard used for this run. AV1Sharp, libaom and dav1d decoded identical samples on both streams.

The full-clip guard again selected the GOPs at pictures 0 and 60. Adapted rates made those GOPs 774 and 1,330 bytes smaller than plain Q114, respectively. The selected stream used 3,400,747 bytes at 37.448 dB YUV PSNR and 0.963692 luma SSIM. Interpolating on the frozen AV1Sharp curve gives savings of 2.06% at matched PSNR and 2.81% at matched SSIM. The same file used 1.304× and 1.469× normal libaom's bytes at those quality levels. Adding it to the three-scene Q84 development replay put the pooled ratios at 1.334× and 1.435×. All three decoders agreed across 120 pictures with keyframes at 0, 30, 60 and 90.

A separate Q113 trial increased the bit cost of luma coefficients in the hidden references' main DCT search by 22%. This removed 37,933 hidden-picture bytes and added 10,404 coded displayed-picture bytes against plain Q113. The 869,306-byte trial decoded identically in all three decoders. It passed the per-picture guard and fell short of the frozen GOP's total-error limit by 0.159 dB, so the guard kept the frozen stream.

#### A second past reference on Igning River

The adapted Q114 trial gave later hidden pictures access to the preceding two anchors. One variant let each block choose a single reference. A second also let blocks blend the two past references with independent motion vectors. Both kept the four-picture groups and the keyframe packet. The displayed-picture encoder retained its original settings.

| First GOP | IVF bytes | Hidden inter payload | Directly displayed inter payload | YUV PSNR (dB) | Luma SSIM |
|---|---:|---:|---:|---:|---:|
| Adapted Q114 | 882,148 | 512,933 | 124,958 | 37.437605 | 0.964587 |
| Single reference per block | 877,381 | 508,711 | 124,413 | 37.442804 | 0.964673 |
| Compound prediction allowed | 876,072 | 508,580 | 123,235 | 37.436348 | 0.964624 |

Both two-reference trials passed the guard against the frozen GOP. The single-reference choice saved 4,767 bytes, including 4,222 hidden-picture bytes. Allowing compound prediction saved another 1,309 bytes and reduced PSNR by 0.006 dB against the single-reference choice. AV1Sharp, libaom and dav1d decoded identical samples on all three streams.

Using a recently displayed picture in place of the older anchor saved 821 hidden-picture bytes against the single-reference choice. Coded displayed pictures grew by 901 bytes, and PSNR fell by 0.002 dB. The three decoders agreed on this trial too.

The full-clip guard accepted two-reference GOPs at pictures 0 and 60. Picking the smallest accepted GOP from the adapted control and both variants reproduced the compound run byte for byte. It used 3,389,866 bytes at 37.449 dB YUV PSNR and 0.963711 luma SSIM. That saved 10,881 bytes against the adapted control and 2.38% and 3.17% against frozen AV1Sharp at matched PSNR and SSIM, respectively. All four keyframe packets matched the frozen stream byte for byte, and the three decoders agreed on all 120 displayed pictures. The three-scene Q84 development replay used 1.331× normal libaom at matched PSNR and 1.432× at matched luma SSIM.

#### Picture quality around Big Sioux keyframes

The Big Sioux Q84 stream accounted for 528,585 excess bytes against normal libaom at matched PSNR. A display-order comparison of decoded planes found that CRF36 lost more than 0.35 dB against the managed stream on 15 pictures, despite having higher clip PSNR. Twelve of those pictures were the four scheduled keyframes and the first two pictures after each one. The final three pictures accounted for the other losses. CRF37 also lost more than 0.35 dB on pictures 18–20. Those comparisons use the two actual reference encodes bracketing the managed quality. They identify where a managed bitrate trial needs to preserve quality while redistributing bits.

On the opening GOP, the selected Q84 control reproduced byte for byte with key Q63 and inter Q81. The three trials used Q78 for pictures 1 and 2, finer keyframes, and coarser quantization for pictures 3–29. AV1Sharp, libaom and dav1d decoded identical samples on all four streams.

| Key / later inter Q | IVF bytes | Opening three-picture PSNR gain (dB) | YUV PSNR (dB) | Luma SSIM | Guard |
|---|---:|---:|---:|---:|---|
| 63 / 81, control | 436,325 | 0.000 | 43.598011 | 0.982620 | Kept |
| 60 / 82 | 437,440 | 0.320 | 43.575781 | 0.982570 | Size |
| 58 / 83 | 433,430 | 0.507 | 43.500981 | 0.982343 | Total error |
| 57 / 84 | 430,852 | 0.581 | 43.435740 | 0.982192 | Total error |

The smallest file saved 5,473 bytes and lost 0.162 dB across the GOP. Its opening pictures used 4,983 more bytes. Each trial stayed within the per-picture limit, with no picture losing more than 0.234 dB. The guard kept the control.

The selective trial kept Q81 for most pictures and raised it only for the runs at pictures 9 and 27. It used key Q62 and opening inter Q78. The result grew by 591 bytes and lost 0.009 dB. The keyframe adaptive quantization trial at Q63 and strength 16 saved 10,183 bytes directly and lost 2.136 dB on the keyframe. The guard rejected it. Inter adaptive quantization at strength 12 raised PSNR by 0.492 dB and used 26,904 more bytes at the original Q81. All three decoders agreed on these streams.

At strength 12, inter Q87 and Q89 bracketed the control PSNR at an estimated 437,387 bytes, 0.24% larger. Inter Q81 and Q87 bracketed its luma SSIM at 456,134 bytes, 4.54% larger. Reducing keyframe adaptive quantization to strength 8 and using Q58 gave 434,357 bytes. The keyframe still lost 0.503 dB, just outside the picture limit. These three encodes also agreed across all three decoders.

Aligning six-picture buffered groups to source changes and enabling adapted hidden coefficient rates produced 514,888, 496,574 and 481,603 bytes at Q112, Q122 and Q125. The Q125 trial gained 0.322 dB and stayed within the per-picture limit, but was 45,278 bytes larger than the control. All three candidates decoded identically in AV1Sharp, libaom and dav1d.

The normal libaom CRF37 encode used 318,301 bytes on the same opening GOP. It coded thirteen hidden pictures using 251,884 payload bytes and seventeen directly displayed inter pictures using 587 payload bytes. Its first hidden pictures, in coding order, were 29, 14, 7 and 3. The four used base quantizers 98, 98, 106 and 108. Including framing and the keyframe, interpolating CRF37 and CRF38 at the control PSNR gives 314,790 bytes. The managed control used 1.386× that size.

#### Big Sioux with a 29-picture reference hierarchy

The measured libaom hidden-picture order matched the existing 29-picture midpoint hierarchy in AV1Sharp. Forcing those positions reproduced the managed hierarchy byte for byte. All thirteen hidden pictures were present, but the first managed trial spent 230,645 payload bytes on directly displayed inter pictures. Libaom CRF37 spent 587. Using libaom's hidden-picture quantizers as starting values reduced the managed displayed payload to 196,110 bytes and increased hidden payload by 11,557 bytes.

| First GOP | IVF bytes | YUV PSNR (dB) | Luma SSIM | Worst picture loss (dB) |
|---|---:|---:|---:|---:|
| Wide low-delay control | 436,325 | 43.598011 | 0.982620 | 0.000 |
| Midpoint hierarchy, Q112 | 590,437 | 42.495576 | 0.978650 | 3.211 |
| Reference quantizers, Q112 | 567,458 | 42.621292 | 0.979118 | 2.906 |
| Reference and display quantizers, Q104 | 418,465 | 42.398880 | 0.978536 | 1.947 |
| Reference and display quantizers, Q108 | 415,188 | 42.111637 | 0.977487 | 2.390 |
| Reference and display quantizers, Q112 | 402,883 | 41.816644 | 0.976327 | 2.906 |

Using libaom's higher displayed-picture quantizers brought the files below the control size. All three of those trials still exceeded the picture-loss limit, with the largest loss at picture 3. They each displayed thirteen stored references, the same count as the midpoint run. AV1Sharp, libaom and dav1d decoded identical samples on the measured streams. The buffered order hints changed the keyframe header, and the decoded keyframe samples matched the control exactly.

Refining each hidden reference against its own decoded error target restored the GOP quality. The 471,027-byte trial reached 43.640 dB YUV PSNR with a worst picture loss of 0.092 dB. It displayed 24 stored pictures and reduced the directly displayed inter payload to 825 bytes. The hidden payload rose to 377,941 bytes.

| Refinement trial | IVF bytes | Hidden payload | Directly displayed inter payload | YUV PSNR (dB) | Luma SSIM |
|---|---:|---:|---:|---:|---:|
| Refine hidden references | 471,027 | 377,941 | 825 | 43.640392 | 0.982387 |
| Allow compound prediction on hidden branch pictures | 463,077 | 369,586 | 1,229 | 43.624837 | 0.982386 |
| Use 128-pixel motion search | 460,384 | 366,995 | 1,127 | 43.640790 | 0.982390 |
| Filter only within each three-picture run, strength 6 | 464,781 | 371,891 | 628 | 43.671694 | 0.982588 |
| Combine 128-pixel search with hidden compound prediction | 450,287 | 357,165 | 860 | 43.605085 | 0.982297 |

These five streams passed the total and per-picture error limits and exceeded the size of the low-delay control. The combined trial came within 13,962 bytes, with a worst picture loss of 0.242 dB. All three decoders agreed across thirty pictures. In the combined trial, the hidden picture at position 29 had the largest excess over its libaom counterpart. It used 68,416 payload bytes at Q86 against 47,213 at Q98. Comparing the source pictures directly gave 72.53 dB between pictures 27 and 28 and 72.44 dB between 27 and 29. Picture 25 was 28.99 dB from picture 27.

#### Sharing the final three pictures on Big Sioux

The terminal-reference trials encoded picture 29 at a fixed coarser quantizer, then refined hidden picture 27 against the decoded error limits for pictures 27–29. They displayed the same stored reconstruction for all three positions only when it met those targets. The other hidden pictures retained the combined trial's refinement, compound prediction and 128-pixel search.

| Terminal reference Q | IVF bytes | Picture 29 payload | Picture 27 payload | YUV PSNR (dB) | Worst picture loss (dB) | Shared reconstruction |
|---|---:|---:|---:|---:|---:|---|
| 86, combined control | 450,287 | 68,416 | 667 | 43.605085 | 0.242 | No |
| 94 | 450,070 | 63,693 | 1,876 | 43.572468 | 0.617 | No |
| 98 | 453,707 | 60,053 | 6,759 | 43.560153 | 1.049 | No |
| 106 | 463,357 | 53,023 | 20,300 | 43.704276 | 0.123 | Yes |

Q106 saved 15,393 bytes on picture 29 and added 19,633 bytes on picture 27. It passed both quality limits and used 13,070 more bytes than the combined hierarchy. Q94 and Q98 exceeded both error limits. All three decoders agreed, and the Q106 output displayed identical samples for pictures 27, 28 and 29.

Coding picture 14 first let picture 29 predict from it and from the keyframe. Picture 29 used 16,706 fewer payload bytes and picture 14 used 13,639 more. The reordered GOP used 448,173 bytes at 43.642461 dB YUV PSNR and 0.982496 luma SSIM. It saved 2,114 bytes against the combined hierarchy and stayed 11,848 bytes above the archived low-delay GOP. The worst picture loss against low delay was 0.088 dB. All thirty pictures matched across AV1Sharp, libaom and dav1d.

#### Samoa seafloor inter payload

At the archived Q84 PSNR of 42.857018 dB, AV1Sharp used 965,088 bytes and normal libaom used an estimated 626,068 bytes. Inter packets accounted for 315,493 of the 339,020 excess bytes. Interpolating CRF37 and CRF38 gives those matched-quality estimates.

The actual CRF37 stream used 400,659 hidden-picture payload bytes across 46 pictures and 26,159 directly displayed inter bytes across 71 pictures. The managed stream used 135,241 hidden-picture bytes across seven pictures and 603,793 directly displayed inter bytes across 94 pictures. Its guard used buffered coding in the GOP starting at picture 60. Libaom's opening GOP used the same thirteen hidden positions as the Big Sioux reference hierarchy, with different quantizers and payloads.

#### Refined references on the opening Samoa GOP

The managed 29-picture hierarchy used the thirteen measured libaom reference positions, with Samoa's CRF37 quantizers as starting values. The candidates kept the Q63 keyframe reconstruction and refined hidden pictures against the archived Q84 errors.

| First GOP | IVF bytes | YUV PSNR (dB) | Luma SSIM | Worst picture loss (dB) |
|---|---:|---:|---:|---:|
| Archived low delay | 202,291 | 43.106297 | 0.980054 | 0.000 |
| Filtered hierarchy | 239,136 | 42.885003 | 0.979606 | 0.826 |
| Filtered, wider search and compound references | 195,625 | 42.848242 | 0.979566 | 0.829 |
| Unfiltered, wider search and compound references | 199,311 | 42.935248 | 0.979830 | 0.747 |
| Unfiltered with rolling displayed references | 198,346 | 42.941602 | 0.979826 | 0.737 |

The smallest trial reduced the directly displayed inter payload from 151,528 to 10,411 bytes and spent 134,409 bytes on hidden pictures. It saved 6,666 bytes directly and exceeded both quality limits. Allowing an ordered affine model for the first hidden reference reproduced this stream byte for byte. Low-delay spatial adaptive quantization at strength 12 used an estimated 202,233 bytes at matched PSNR and 202,743 bytes at matched luma SSIM, compared with the 202,291-byte control. All three decoders agreed across thirty pictures in the measured streams.

The opening-GOP leaf budget tried encodes 16 quantizer steps finer on displayed pictures. Those trial packets brought seven of the eight pictures within the 0.5 dB limit. The finer encode reduced squared error on picture 22 by 194,476 and still exceeded the limit. The guard retained the archived GOP.

#### Shorter buffered groups across Samoa

The archived Q84 preset had already tried four-picture buffering at displayed Q112. Its three GOPs that kept low-delay coding had buffered candidates with 0.249–0.342 dB higher PSNR. Those candidates used 62–1,394 more bytes. A new search raised displayed quantization and kept the hidden-reference starting quantizer at Q64 and the keyframe at Q63. Each candidate was checked against the exact archived GOP, including the buffered incumbent at picture 60.

| Displayed Q | Hidden starting Q | Selected bytes | YUV PSNR (dB) | Luma SSIM | Selected GOP starts |
|---|---:|---:|---:|---:|---|
| Archived Q84 | 64 | 965,088 | 42.857018 | 0.981020 | 60 |
| 116 | 64 | 958,800 | 43.052148 | 0.982301 | 0, 30, 90 |
| 118 | 64 | 954,672 | 43.039211 | 0.982279 | 0, 30, 90 |
| 125 | 64 | 944,900 | 42.991558 | 0.982189 | 0, 30, 90 |
| 125 | 68 | 929,477 | 42.930410 | 0.981882 | 0, 30, 90 |

Q118 saved 10,416 bytes directly and 3.34% at matched PSNR against the frozen AV1Sharp curve. It used 1.452× normal libaom's bytes at matched PSNR and 1.569× at matched luma SSIM. The Q116 and Q118 streams preserved the cadence of four keyframes across 120 pictures and decoded identically in AV1Sharp, libaom and dav1d.

Q125 with hidden Q68 gave the smallest accepted stream. It saved 35,611 bytes directly and 4.59% at matched PSNR against frozen AV1Sharp. Its matched ratios against normal libaom were 1.456× by PSNR and 1.573× by luma SSIM. The guard preserved the archived buffered GOP at picture 60. Reassembling the smallest accepted GOPs and rerunning the guard reproduced the same file byte for byte. All three decoders agreed across 120 displayed pictures, and the four decoded keyframes matched the archive.

The three-scene Q84 development replay using this Samoa stream and the improved Igning stream used 6,589,185 bytes. It measured 1.321× normal libaom at matched PSNR and 1.415× at matched luma SSIM. Samoa Q118 and Q125 gave nearly identical pooled PSNR ratios at their respective quality levels.

#### Coarser four-picture groups at other operating points

The fixed Samoa retry raised the displayed quantizer by 13 steps and the initial hidden quantizer by four at each archived operating point. It kept the original keyframe quantizer and used the selected archive as the quality and size control. The guard selected five of sixteen GOPs. Each selected GOP had used low-delay coding in the archive. Every candidate against an already-buffered GOP exceeded its total-error limit.

| Samoa point | Archived bytes | Selected bytes | Selected GOP starts | YUV PSNR (dB) | Luma SSIM | Size vs. libaom, PSNR | Size vs. libaom, luma SSIM |
|---|---:|---:|---|---:|---:|---:|---:|
| Q74 | 1,117,418 | 1,091,911 | 0 and 30 | 43.621937 | 0.984232 | 1.409× | 1.533× |
| Q79 | 1,031,302 | 1,031,302 | None | 43.390878 | 0.983424 | 1.423× | 1.552× |
| Q84 | 965,088 | 929,477 | 0, 30 and 90 | 42.930410 | 0.981882 | 1.456× | 1.573× |
| Q89 | 893,306 | 893,306 | None | 42.797397 | 0.981309 | 1.449× | 1.566× |

AV1Sharp, libaom and dav1d decoded identical samples on all four selected streams, and the decoded keyframes matched the archives. Changing only Samoa in the three-scene replay moved the pooled matched-PSNR ratios from 1.339× to 1.330× at Q74 and from 1.348× to 1.337× at Q84. The pooled luma SSIM ratios moved from 1.469× to 1.454× and from 1.454× to 1.437×, respectively. These are development results.

The Big Sioux Q84 transfer kept the archive in all four GOPs. The fixed Samoa offsets produced files 14.8–17.6% larger per GOP while improving total YUV PSNR by 0.563–0.809 dB. Raising the displayed quantizer further to Q136 and starting hidden pictures at Q76 still produced GOPs 9.3–11.1% larger. The opening GOP also lost 0.630 dB on one displayed picture. Both reference decoders agreed with AV1Sharp on all eight candidates.

#### Two past references across the Igning operating points

The Q84 experiment's fixed two-step increase in displayed and starting hidden quantizers, adapted hidden coefficient rates, and compound prediction between past references were replayed at Q74, Q79 and Q89. Each candidate used the archived keyframe quantizer and was checked against the exact selected archive.

| Igning point | Archived bytes | Selected bytes | Selected GOP starts | YUV PSNR (dB) | Luma SSIM | Size vs. libaom, PSNR | Size vs. libaom, luma SSIM |
|---|---:|---:|---|---:|---:|---:|---:|
| Q74 | 4,227,072 | 4,092,876 | 0, 30 and 60 | 38.262638 | 0.970068 | 1.265× | 1.431× |
| Q79 | 3,793,321 | 3,704,654 | 0 and 60 | 37.833080 | 0.966806 | 1.291× | 1.448× |
| Q84 | 3,453,113 | 3,389,866 | 0 and 60 | 37.448616 | 0.963711 | 1.300× | 1.463× |
| Q89 | 3,156,120 | 3,108,308 | 0 and 60 | 37.078982 | 0.960479 | 1.307× | 1.464× |

The guard accepted nine of sixteen GOPs. The selected streams saved 1.51–3.17% directly. All four reconstructed keyframes matched each archive and all 120 displayed pictures agreed in AV1Sharp, libaom and dav1d at every point.

| Point | Archived pooled bytes | Development replay bytes | Pooled ratio vs. libaom, PSNR | Pooled ratio vs. libaom, luma SSIM |
|---|---:|---:|---:|---:|
| Q74 | 7,880,904 | 7,721,201 | 1.297× | 1.401× |
| Q79 | 7,219,167 | 7,130,500 | 1.315× | 1.411× |
| Q84 | 6,688,043 | 6,589,185 | 1.321× | 1.415× |
| Q89 | 6,208,844 | 6,161,032 | 1.328× | 1.417× |

The replay uses the new Samoa and Igning selections with archived Big Sioux. The absolute byte savings range from 47,812 to 159,703. At their measured PSNR scores, the files still need to shrink by 3.6–5.9% to reach 1.25×. The clips guided the encoder changes, so these results do not replace the held-out comparison.

### Thirteenth reserved camera set

The set uses 120 displayed pictures from each source at 720p and 30 fps. The Valley Creek time lapse starts at 7 seconds, the Bonanza Bog drone footage at 173 seconds, and the Titov Seamount footage at 12 seconds. All three prepared excerpts have 120 distinct pictures. Source and prepared-picture hashes were recorded locally before encoding. The media stay under ignored artifacts. [USGS Valley Creek time lapse](https://www.usgs.gov/media/videos/time-lapse-streamflow-measurement), [USGS Bonanza Bog footage](https://www.usgs.gov/media/videos/measuring-natural-methane-emissions-bogs-using-drones-alaska-b-roll), [NOAA Ocean Exploration, Discovering the Deep: Exploring Remote Pacific MPAs](https://oceanexplorer.noaa.gov/multimedia/video-playlist-titov/)

The incumbent uses the frozen four-picture preset and its existing guarded wider-motion retry. All four Valley Creek GOPs qualified for that retry. The registered comparison then tries the fixed coarser quantizers on low-delay incumbent GOPs and the two-past-reference compound mode on buffered incumbent GOPs. Each trial keeps the keyframe quantizer. It must reduce bytes, stay within the incumbent's total squared error and lose at most 0.5 dB on any picture. Both encoders keep keyframes at 0, 30, 60 and 90. Normal libaom uses one thread, CPU-used 8 and default lookahead. The initial CRF sweep runs from 18 to 50 in steps of four, with any measured quality brackets narrowed to at most two CRF steps.

The three-scene result pools output bytes and compares them with libaom's interpolated bytes at the same measured quality on each scene. PSNR covers YUV and SSIM covers luma.

| AV1Sharp Q | Incumbent bytes | Selected bytes | Matched PSNR, incumbent → selected | Matched SSIM, incumbent → selected | GOPs replaced |
|---:|---:|---:|---:|---:|---:|
| 74 | 9,164,016 | 9,037,572 | 1.474× → 1.441× | 1.685× → 1.627× | 2 |
| 79 | 7,998,017 | 7,903,667 | 1.459× → 1.410× | 1.663× → 1.582× | 3 |
| 84 | 6,966,554 | 6,912,120 | 1.421× → 1.387× | 1.591× → 1.550× | 2 |
| 89 | 6,350,474 | 6,347,032 | 1.419× → 1.407× | 1.600× → 1.581× | 1 |

All four points missed the 1.25× PSNR gate. At the selected quality scores, the files would need to shrink by a further 9.9–13.3%. Bonanza Bog accounted for all eight accepted GOPs and about 60% of the pooled excess bytes at Q84. Valley Creek and Titov retained every incumbent GOP.

Reapplying the guard reproduced the selected outputs byte for byte. AV1Sharp, libaom and dav1d decoded identical samples on all 12 selected streams. Each stream had 120 pictures and the expected four keyframes. The decoded keyframe samples matched the incumbents.

#### Q84 excess bytes by picture type

The table subtracts libaom's estimated frame OBU payload at matched YUV PSNR from AV1Sharp's measured payload. The libaom estimates use the same CRF brackets as the file-size comparison. The differences exclude display instructions, other OBUs and IVF framing.

| Scene | Keyframes | Hidden inter pictures | Directly displayed inter pictures |
|---|---:|---:|---:|
| Valley Creek | +37,175 | −842,648 | +1,068,833 |
| Bonanza Bog | +100,957 | +742,352 | +309,295 |
| Titov Seamount | +120,350 | +192,694 | +201,528 |

Valley Creek used low-delay coding, so the two encoders spent their inter bytes on different picture types. Bonanza Bog used 2,282,725 bytes for hidden references against an estimated 1,540,373 bytes for libaom. Hidden references alone account for about 64% of Bonanza Bog's excess.

#### Bonanza Bog retarget after the held-out run

The three low-delay Bonanza Bog GOPs had registered candidates that saved 15–19% of bytes but missed the total-error limit by 0.021–0.043 dB. All three passed the per-picture limit. A separate development trial used a displayed quantizer offset of +11 and hidden offset of +3 in place of +13 and +4. It saved 248,672–279,747 bytes per GOP and still missed the total-error limit by 0.015–0.042 dB. The three decoders agreed on all candidate samples, and the decoded keyframes matched the incumbents. These trials were run after the held-out scores were available and are excluded from the table.

#### Tighter picture targets and coarser references on Bonanza Bog

The three retargeted GOPs passed when the internal refinement target fell from 0.35 to 0.20 dB. The displayed, hidden starting and keyframe quantizers stayed at 113/57/53 for Q74 and 118/62/58 for Q79. The final guard still required a smaller file, no increase in total squared error and at most 0.5 dB of loss on any picture.

| Operating point and GOP start | Archived bytes | New bytes | PSNR gain (dB) | Worst picture loss (dB) |
|---|---:|---:|---:|---:|
| Q74, 30 | 1,494,194 | 1,274,232 | 0.095 | 0.229 |
| Q74, 90 | 1,593,997 | 1,415,918 | 0.080 | 0.215 |
| Q79, 90 | 1,434,751 | 1,224,504 | 0.102 | 0.210 |

The separate leaf quantizer study reproduced the preceding candidates. It emitted zero alternate packets because its hook only covers the hierarchical encoder, so it did not measure the effect of finer quantization on leaves in these four-picture groups.

All four Q84 GOPs also tried six more displayed quantizer steps and three more hidden starting steps above the registered buffered retry, giving quantizers of 120/69/63. The opening GOP saved 47,626 bytes with a 0.006 dB PSNR gain and 0.327 dB worst picture loss. The remaining candidates were smaller but exceeded the incumbent's total squared error by the equivalent of 0.017–0.051 dB.

Increasing the group length from four to six on the opening Q84 GOP at the registered 114/66/63 settings used 1,001,112 bytes, up from 957,872 at four pictures. It also exceeded the 949,472-byte archive, so the guard kept the archive. Compared with the selected four-picture 120/69/63 trial, the six-picture stream spent 113,639 fewer bytes on hidden references and 212,907 more on directly displayed inter pictures. All three decoders agreed on both candidates.

The table replays those four additional accepted GOPs on the three previously evaluated scenes. AV1Sharp, libaom and dav1d agreed on the candidate samples and the assembled 120-picture streams. The candidates kept the archived keyframe samples, and the assembled streams kept keyframes at 0, 30, 60 and 90. These settings were chosen after examining the footage, so the registered held-out table remains the acceptance evidence.

| Operating point | Additional bytes saved | Matched PSNR, registered → replay | Matched SSIM, registered → replay |
|---:|---:|---:|---:|
| 74 | 398,041 | 1.441× → 1.367× | 1.627× → 1.541× |
| 79 | 210,247 | 1.410× → 1.365× | 1.582× → 1.533× |
| 84 | 47,626 | 1.387× → 1.378× | 1.550× → 1.535× |
| 89 | 0 | 1.407× | 1.581× |

#### Smaller quantizer changes on the remaining buffered GOPs

A retry with four more displayed quantizer steps and two more hidden starting steps above the registered buffered profile passed both error limits on all seven remaining Bonanza Bog GOPs at Q84 and Q89. The resulting quantizers were 118/68/63 at Q84 and 123/73/68 at Q89. The GOPs saved 18,735–40,483 bytes each against the preceding replay. The maximum picture loss against the original archive was 0.348 dB. AV1Sharp, libaom and dav1d decoded identical samples on the candidate and replay streams. The candidates kept the archived keyframe samples.

| Operating point | Bytes saved against the registered selection | Matched YUV PSNR ratio | Matched luma SSIM ratio |
|---:|---:|---:|---:|
| 74 | 398,041 | 1.367× | 1.541× |
| 79 | 210,247 | 1.365× | 1.533× |
| 84 | 152,926 | 1.373× | 1.524× |
| 89 | 119,051 | 1.380× | 1.542× |

On the opening Q84 GOP, disabling motion-compensated filtering raised the established 901,846-byte result to 926,600 bytes. Increasing filter strength from two to four reduced the candidate to 866,563 bytes, with a 0.212 dB GOP loss and a 0.611 dB maximum picture loss against the original archive. Both decoders used for reference and AV1Sharp agreed on the candidate samples. The replay retains filter strength two.

On the Q84 GOPs starting at pictures 0 and 60, enabling rate-distortion skip for single-reference blocks saved another 2,833 and 2,504 bytes against the replay's choices. Both candidates lost less than 0.35 dB on every picture, but their GOP PSNR fell 0.045 and 0.026 dB below the original archive. The guard excluded both candidates. AV1Sharp, libaom and dav1d decoded identical samples on both.

### Fourteenth reserved camera set

The footage was reserved on 2026-12-19 before any benchmark encodes. The excerpts start at 6 seconds for Elk Bugle One, 8 seconds for Firehole River and 25 seconds for Ancient Coral Garden. Each excerpt contains 120 pictures at 720p and 30 fps. The coral excerpt contains a camera cut and 119 distinct pictures after frame-rate conversion. The two Yellowstone excerpts each contain 120 distinct pictures. The raw sample and source hashes are in the local source manifest. Benchmark media stay in Git-ignored storage. [NPS/Neal Herbert, Elk Bugle One](https://www.nps.gov/media/video/view.htm?id=D5715544-155D-451F-67F93D32146A9C94), [NPS/Neal Herbert, Firehole River](https://www.nps.gov/media/video/view.htm?id=802A6D1F-155D-451F-67BC1F1745654A32), [NOAA Ocean Exploration, 2019 Southeastern U.S. Deep-sea Exploration](https://oceanexplorer.noaa.gov/multimedia/okeanos-explorations-ex1907-dailyupdates-coral-garden-coral-garden/)

The incumbent and normal libaom controls use the thirteenth set's settings and four keyframe positions. Buffered incumbent GOPs get the registered compound-reference retry and two extra trials with displayed and hidden starting offsets of +4/+2 and +6/+3 above that retry. Low-delay incumbent GOPs qualify for the 0.20 dB refinement target only if the initial retry saves at least 10%, exceeds the total-error limit by at most 0.05 dB of PSNR and passes the per-picture guard. Each candidate competes against the original archived GOP under the same byte, total-error and 0.5 dB picture limits. The smallest passing candidate is selected. The protocol SHA-256 is `255A7C2A4E635328A9652F1BE7AF766081E993D06751C81EADFF3D095389E4A6`.

The source cadence check found no GOPs eligible for the wider-motion retry. All 27 libaom sweep streams scored successfully and had 120 pictures with keyframes at 0, 30, 60 and 90. The remaining work is to score and verify the managed selections and refine the reference CRF brackets around their measured quality.

#### Incumbent comparison before the registered retries

The 12 incumbent streams matched in AV1Sharp, libaom and dav1d, with 120 pictures and the prescribed keyframe cadence in each stream. These ratios use normal libaom brackets spanning at most two CRF steps.

| Operating point | Incumbent bytes | Matched YUV PSNR ratio | Matched luma SSIM ratio |
|---:|---:|---:|---:|
| 74 | 2,666,185 | 1.799× | 1.903× |
| 79 | 2,437,113 | 1.812× | 1.913× |
| 84 | 2,249,468 | 1.820× | 1.915× |
| 89 | 2,084,939 | 1.772× | 1.867× |

At Q84, about 945 KB of the 1.01 MB pooled excess came from predicted-frame OBUs. The following differences use the interpolated libaom payload at the incumbent's PSNR. Display instructions and framing are excluded.

| Scene | Keyframes | Hidden inter pictures | Directly displayed inter pictures |
|---|---:|---:|---:|
| Elk Bugling | +47,408 | −134,451 | +423,732 |
| Firehole River | −3,977 | +97,633 | +150,070 |
| Ancient Coral Garden | +24,908 | +218,507 | +189,677 |

At the higher-PSNR libaom bracket endpoint for each scene, all four libaom keyframes scored more than 0.5 dB below the incumbent's corresponding picture. That endpoint lost more than 0.5 dB on 18 elk, six river and 24 coral pictures. The largest loss was 5.63 dB at the coral keyframe at picture 60. The endpoint still had higher whole-clip YUV PSNR. The guarded AV1Sharp retries still have to meet the registered picture and total-error limits.

#### Separate Q84 libaom reference controls

The same 2,249,468-byte AV1Sharp incumbent was compared with three libaom configurations. All control streams kept four keyframes, and the interpolation brackets span at most two CRF steps. The no-alternate-reference control uses `-auto-alt-ref 0` with the default lookahead. The low-delay control also uses `-lag-in-frames 0`.

| libaom control | Estimated bytes at matched YUV PSNR | AV1Sharp ratio at matched YUV PSNR | AV1Sharp ratio at matched luma SSIM |
|---|---:|---:|---:|
| Normal | 1,236,088 | 1.820× | 1.915× |
| Alternate references disabled | 1,563,321 | 1.439× | 1.514× |
| Alternate references and lookahead disabled | 3,423,926 | 0.657× | 0.710× |

The switches can change keyframe and inter-frame spending as well as which references are used. The four-point acceptance test uses normal libaom.

#### Held-out results after the registered retries

| Operating point | Selected bytes | Bytes saved | Matched YUV PSNR ratio | Matched luma SSIM ratio | GOPs replaced |
|---:|---:|---:|---:|---:|---:|
| 74 | 2,620,543 | 45,642 | 1.724× | 1.823× | 5 |
| 79 | 2,385,495 | 51,618 | 1.734× | 1.826× | 6 |
| 84 | 2,194,283 | 55,185 | 1.746× | 1.836× | 5 |
| 89 | 2,076,459 | 8,480 | 1.755× | 1.847× | 1 |

All four points missed the 1.25× target. At the selected PSNR scores, a further 27.5–28.8% reduction is required. Fifteen of 16 low-delay incumbent GOPs accepted the registered buffered retry. Two of 32 buffered incumbents accepted the registered two-reference retry. All 64 coarser buffered candidates exceeded the total-error limit, and zero low-delay candidates met the criteria for a second trial.

The independent guard reproduced all 12 selected streams. AV1Sharp, libaom and dav1d decoded identical native samples with 120 pictures and keyframes at 0, 30, 60 and 90 in each stream. The decoded keyframe samples matched the incumbents. The maximum measured picture loss on any accepted GOP was 0.378 dB. All matched-quality estimates used measured libaom endpoints at most two CRF steps apart.

At Q84, Elk Bugling, Firehole River and Ancient Coral Garden used 1.798×, 1.479× and 1.987× libaom's bytes at matched PSNR. Ancient Coral Garden supplied 433,076 bytes of the 937,322-byte pooled excess. Across the three clips, hidden references accounted for about 518 KB of excess and directly displayed inter pictures accounted for another 361 KB.

### Displaying stored pictures on Valley Creek

On the earlier Valley Creek Q84 development clip, an offline comparison checked each of the 116 inter pictures against the decoded archive pictures up to four positions earlier or later in the same GOP. No substitution matched or reduced the original picture's squared error. The 0.5 dB picture limit admitted 29 pictures, including 28 in the first GOP. This comparison checks sample error only. Some of these reconstructions would require a change to the coding order or reference slots.

The registered buffered candidate for the opening GOP used 378,767 bytes. Enabling display reuse at the original picture error reduced it to 377,817 bytes, against the 351,412-byte archived GOP. On the second GOP, the same change saved 368 bytes against the registered candidate and still exceeded the archive. The guard kept both archives.

| Opening GOP, internal reuse allowance | Candidate bytes | GOP PSNR change vs. archive | Worst picture loss |
|---|---:|---:|---:|
| 0 dB | 377,817 | +0.172 dB | 0.349 dB |
| 0.25 dB | 378,350 | +0.020 dB | 0.375 dB |
| 0.40 dB | 370,150 | −0.148 dB | 0.400 dB |

The 0.40 dB trial removed 30,602 bytes from hidden pictures and added 22,937 bytes to directly displayed inter pictures against the 0 dB trial. It still exceeded both the archived size and total squared error. Applying the same allowance only to pictures that did not refresh a reference slot reproduced the 0 dB output byte for byte. The three decoders agreed on all distinct measured candidates and the decoded keyframes matched the archives.

### Fourteen-picture hierarchies on Samoa and Bonanza Bog

The opening Q84 GOP of each development clip used a 14-picture hierarchy with decoded-error feedback on root references and up to four pictures between the innermost references. The Samoa candidate started at displayed and hidden quantizers 116 and 64. Bonanza Bog started at 120 and 69. Both kept keyframe Q63 and matched the archived keyframe samples.

| Scene and trial | IVF bytes | Hidden inter payload | Directly displayed inter payload | GOP PSNR change vs. archive | Worst picture loss |
|---|---:|---:|---:|---:|---:|
| Samoa, four-picture control | 200,701 | 119,116 | 30,797 | +0.269 dB | 0.345 dB |
| Samoa, 14-picture hierarchy | 234,964 | 154,628 | 29,534 | −0.236 dB | 1.440 dB |
| Bonanza Bog, four-picture control | 901,846 | 545,412 | 71,902 | +0.006 dB | 0.327 dB |
| Bonanza Bog, 14-picture hierarchy | 1,034,557 | 345,958 | 404,046 | −0.495 dB | 2.663 dB |

Both hierarchies exceeded their archive's size and both error limits. The two root pictures on each scene gained at least 0.929 dB over their archived samples. Among the ten hidden child pictures in each GOP, six on Samoa and seven on Bonanza Bog lost more than 0.5 dB. The three decoders agreed on all candidate samples. The guard retained the archived GOPs.

#### Narrowing the quality loss on hidden child pictures

Changing the leaf span from four to six reduced the number of hidden references from 12 to eight. Displayed residuals cost more than the saved hidden bytes. Independently refining child quantizers against their decoded errors recovered much of the quality loss. A second allocation trial lowered the root quality reserve from 0.90 to 0.25 dB while retaining child refinement.

| Scene and trial | IVF bytes | Hidden inter payload | Directly displayed inter payload | GOP PSNR change vs. archive | Worst picture loss |
|---|---:|---:|---:|---:|---:|
| Samoa, span six | 238,575 | 144,254 | 43,531 | −0.166 dB | 1.111 dB |
| Samoa, child refinement control | 235,005 | 154,652 | 29,551 | −0.249 dB | 1.441 dB |
| Samoa, child refinement | 240,174 | 167,941 | 21,431 | −0.089 dB | 0.494 dB |
| Samoa, child refinement and lower root reserve | 238,288 | 165,709 | 21,777 | −0.153 dB | 0.501 dB |
| Bonanza Bog, span six | 1,060,869 | 325,557 | 450,773 | −0.342 dB | 2.406 dB |
| Bonanza Bog, child refinement | 1,087,456 | 521,747 | 281,155 | −0.146 dB | 0.575 dB |
| Bonanza Bog, child refinement and lower root reserve | 1,107,059 | 529,432 | 293,072 | −0.144 dB | 0.579 dB |

The child-refinement comparison uses the same experimental build with the feature disabled as its control. On Bonanza Bog that control reproduced the original hierarchy byte for byte. On Samoa it added 41 bytes and lost 0.013 dB, so its measurements are included separately. None of the candidates beat the archived size or total-error limit. The decoders agreed on all 14 measured streams, and each decoded keyframe matched its archive.

### Choosing between three-, four- and five-picture groups

The short-group experiment samples motion and residual cost to estimate the anchor and displayed-picture cost of each group length. It chooses the lowest estimated cost per picture before encoding the group. The trials used the same first GOPs, keyframes and quality guard as the hierarchy comparison.

| Scene and trial | IVF bytes | Hidden inter payload | Directly displayed inter payload | GOP PSNR change vs. archive | Worst picture loss |
|---|---:|---:|---:|---:|---:|
| Bonanza Bog, fixed four-picture groups | 901,846 | 545,412 | 71,902 | +0.006 dB | 0.327 dB |
| Bonanza Bog, sampled-cost groups | 1,108,090 | 626,530 | 197,011 | +0.230 dB | 0.346 dB |
| Samoa, fixed four-picture groups | 200,701 | 119,116 | 30,797 | +0.269 dB | 0.345 dB |
| Samoa, sampled-cost groups | 204,813 | 124,486 | 29,536 | +0.358 dB | 0.331 dB |
| Samoa, sampled-cost groups at displayed Q120 and hidden Q66 | 201,006 | 121,241 | 28,974 | +0.269 dB | 0.334 dB |

The fixed controls reproduced the earlier four-picture files byte for byte. The planner used three-picture groups throughout Bonanza Bog until the two-picture tail. Hidden references increased from seven to ten and displayed inter payload grew by 125,109 bytes.

On Samoa, raising the displayed quantizer by four and the hidden starting quantizer by two saved 1,285 bytes against the archive and passed both quality limits. It still used 305 more bytes than fixed groups of four at virtually identical GOP PSNR. AV1Sharp, libaom and dav1d decoded identical samples on the candidate streams and every decoded keyframe matched its archive.

#### Fixed lengths at comparable quality

The fixed three-, four- and five-picture trials kept the starting quantizers and keyframe fixed within each scene. The table shows raw byte and quality differences before retargeting the quantizers.

| Scene | Group length | IVF bytes | Hidden inter payload | Directly displayed inter payload | GOP PSNR change vs. archive |
|---|---:|---:|---:|---:|---:|
| Bonanza Bog | 3 | 1,108,090 | 626,530 | 197,011 | +0.230 dB |
| Bonanza Bog | 4 | 901,846 | 545,412 | 71,902 | +0.006 dB |
| Bonanza Bog | 5 | 1,053,816 | 445,243 | 324,038 | +0.006 dB |
| Samoa | 3 | 213,867 | 143,886 | 19,183 | +0.589 dB |
| Samoa | 4 | 200,701 | 119,116 | 30,797 | +0.269 dB |
| Samoa | 5 | 197,973 | 110,689 | 36,498 | +0.163 dB |

Bonanza Bog's five-picture groups added 151,970 bytes at just 0.00049 dB below four-picture PSNR. Increasing the three-picture quantizers to displayed Q126 and hidden Q75 cut file size to 1,079,812 bytes. That candidate still used 177,966 more bytes than groups of four and kept a 0.062 dB PSNR advantage.

On Samoa, a four-picture trial at displayed Q124 used 196,673 bytes. Interpolating the five-picture Q112 and Q114 trials at that PSNR gives about 199,827 bytes, or 1.6% more. The keyframe and hidden starting quantizer stayed fixed for those three encodes. All measured candidates decoded identically in AV1Sharp, libaom and dav1d and preserved the archived keyframe samples.

The near-matched four-picture controls also had higher luma SSIM. Bonanza Bog measured 0.975720 for four pictures and 0.975501 for five. Samoa measured 0.981525 for four pictures at Q124 and 0.981466 for five at Q112.

#### Checking the group's cost estimate

The offline check replayed the same sampled estimator on each fixed-length encode. Each score used the decoded previous group reference. It then measured how the ranking changed when the displayed-picture estimate had access to the actual decoded future and rolling references. Orders run from the lowest score or byte count to the highest.

| Comparison | Bonanza Bog group order | Samoa group order |
|---|---|---|
| Emitted file bytes at the fixed starting quantizers | 4, 5, 3 | 5, 4, 3 |
| Current sampled estimate | 3, 4, 5 | 3, 5, 4 |
| Estimate with decoded future references | 3, 4, 5 | 3, 5, 4 |
| Estimate with decoded future and rolling references | 4, 5, 3 | 5, 4, 3 |
| Estimate with source pictures for future and rolling references | 5, 4, 3 | 5, 4, 3 |

Multiplying the estimator's rate weight by 0.25, 4 or 16 left the original ordering in place. The decoded rolling-reference comparison uses information available after encoding. It identifies a difference in prediction context that a faster pre-encode model would need to capture.

Calibrating the hidden and displayed costs separately with each scene's four-picture control also favoured five-picture groups on both scenes. To test that calibration in the encoder, each scene used the weight measured on the other one. Both results reproduced the fixed five-picture bitstreams byte for byte. The measured ranking and the near-matched comparisons still favour four-picture groups.

#### Approximate reconstruction of short groups

The next estimator builds approximate luma references from quantized 8×8 residuals. It reconstructs the candidate hidden reference before scoring the displayed pictures, then reconstructs each displayed picture that can predict a later one. The retrospective check starts each group from the corresponding fixed-length stream's decoded previous reference. Lower scores and fewer bytes appear first.

| Comparison | Bonanza Bog group order | Samoa group order |
|---|---|---|
| Emitted file bytes at the fixed starting quantizers | 4, 5, 3 | 5, 4, 3 |
| Combined cost with approximate reconstruction | 3, 4, 5 | 5, 4, 3 |
| Estimated bits with approximate reconstruction | 4, 3, 5 | 5, 4, 3 |
| Estimated and actual luma squared error | 3, 4, 5 | 3, 4, 5 |

On Bonanza Bog, the bit estimate ranked four-picture groups first, with a 0.5% advantage over three-picture groups. The emitted non-key payload was 25.0% smaller. The model also predicted the wrong relative order for three and five pictures. The estimated distortion explained the three-picture preference in the combined score. Each of the two models was checked at the original quantizers.

On Samoa, the mixed-group candidate at the original displayed and hidden quantizers exceeded the archive's size limit. Raising the displayed quantizer from 116 to 122 and the hidden starting quantizer from 64 to 68 brought it within the guard. The two trials kept the archived Q63 keyframe samples.

| Samoa opening GOP | IVF bytes | YUV PSNR gain over archive | Worst-picture loss | Luma SSIM |
|---|---:|---:|---:|---:|
| Archived Q84 | 202,291 | 0.000 dB | — | 0.980054 |
| Fixed four pictures, displayed Q116 | 200,701 | 0.269 dB | 0.345 dB | 0.981681 |
| Fixed four pictures, displayed Q124 | 196,673 | 0.188 dB | 0.355 dB | 0.981525 |
| Approximate reconstruction, original quantizers | 205,340 | 0.455 dB | 0.331 dB | 0.982262 |
| Approximate reconstruction, retuned quantizers | 197,284 | 0.250 dB | 0.368 dB | 0.981613 |
| Approximate reconstruction, rate-only selection | 211,296 | 0.529 dB | 0.200 dB | 0.982498 |

Interpolating the log of the fixed four-picture byte counts at the retuned candidate's quality gives about 199,726 bytes at matched PSNR and 198,935 bytes at matched luma SSIM. The retuned candidate saved 1.22% and 0.83% against those estimates. It used eight hidden references. Against the Q116 four-picture control, its hidden payload grew by 3,250 bytes and its directly displayed payload shrank by 6,669 bytes. The rate-only selector kept the original quantizers and exceeded the archive's byte limit. AV1Sharp, libaom and dav1d decoded identical samples for each candidate and its controls.

| Bonanza Bog opening GOP | IVF bytes | Hidden payload | Directly displayed payload | YUV PSNR gain over archive | Luma SSIM |
|---|---:|---:|---:|---:|---:|
| Archived Q84 | 949,472 | 518,497 | 146,443 | 0.000 dB | 0.975354 |
| Fixed four pictures | 901,846 | 545,412 | 71,902 | 0.006 dB | 0.975720 |
| Approximate reconstruction, combined cost | 1,043,052 | 589,786 | 168,722 | 0.144 dB | 0.976159 |
| Approximate reconstruction, rate-only selection | 1,059,320 | 534,391 | 240,388 | 0.093 dB | 0.975879 |
| Approximate reconstruction, guard-aware selection | 1,047,932 | 588,445 | 174,943 | 0.157 dB | 0.976193 |
| Guard-aware selection with one group of lookahead | 947,243 | 574,775 | 87,931 | 0.079 dB | 0.976000 |

Only the lookahead candidate passed the archive's byte limit. All four passed its total-error and worst-picture limits. The combined-cost replay first exposed a bug in the experimental three-slot anchor rotation. A two-picture tail had no rolling reference slot and fell back to the index calculation for two anchors. Passing the actual future reference index let the same schedule finish. All three decoders agreed across 30 pictures and the archived keyframe samples stayed identical. The fix is confined to the experimental encoder.

The fixed-length bitstreams also show how often the guard had to refine displayed pictures. On Bonanza Bog the declared starting Q120 became Q72–120 with three- or five-picture groups and Q106–120 with four. Replaying the estimator with those actual quantizers still ranked Bonanza Bog incorrectly. The estimated rate ordered the groups 3, 5, 4, while the actual byte order was 4, 5, 3. Samoa kept its 5, 4, 3 ordering. Supplying the coded quantizers alone therefore did not recover the rate advantage of the four-picture Bonanza Bog schedule.

The Bonanza Bog archive hid pictures 4, 8, 12, 16, 20, 24 and 28. Their mean decoded squared error was 28% lower than that of the other non-key pictures. The four-picture schedule hid all seven again. The three-picture schedule coded five of them as directly displayed pictures at Q72–77 and spent 157,155 bytes on those payloads. The five-picture schedule coded six as directly displayed pictures at Q72–76 and spent 228,639 bytes on them.

| Bonanza Bog group length | Displayed pictures below Q120 | Payload of those pictures | Other displayed payload |
|---|---:|---:|---:|
| 3 | 8 | 168,296 | 28,715 |
| 4 | 2 | 11,546 | 60,356 |
| 5 | 18 | 309,006 | 15,032 |

Most of the displayed-byte difference came from pictures the guard refined. Substituting decoded references into the sampled rate model still left the four-picture schedule with the highest estimated displayed rate, even after supplying the coded quantizers. A planner that predicts the extra precision demanded by the guard can test this cost before committing to a group endpoint.

At the starting displayed quantizer, the approximate luma squared error exceeded 1.3 times the archived YUV squared error for 15 of Bonanza Bog's 28 refined displayed pictures. Those 15 accounted for 404,531 of the 488,848 bytes spent on the refined pictures. The same cutoff flagged none of the 36 unrefined pictures. It flagged none on Samoa, including the 13 refined pictures. The cutoff came from these development clips.

The guard-aware selector preferred the group with the fewest flagged pictures and used the existing combined cost to break ties. It reproduced the original candidate byte for byte on Samoa. On Bonanza Bog it still chose a three-picture group at picture 5, where both three and four pictures appeared safe. The next group started at picture 8 and all three lengths flagged a displayed picture.

Scoring the following group before selecting the current one kept the four-picture cadence through picture 24. It then ended with groups of three and two. The candidate saved 100,689 bytes against the first guard-aware trial and 2,229 bytes against the archive. It used 45,397 more bytes than the fixed four-picture control, with 0.073 dB higher YUV PSNR and 0.000280 higher luma SSIM. Its largest picture loss against the archive was 0.328 dB. The result supports looking beyond the current group when pricing the guard.

#### Largest GOP on Ancient Coral Garden

The Q84 selected stream spends 417,948 bytes on pictures 60–89 when measured as a standalone GOP. Decoding the existing libaom endpoints and interpolating the log of their standalone byte counts puts the same GOP at about 237,508 bytes at matched YUV PSNR and 241,458 at matched luma SSIM. Both estimates use CRF 34 and 36. This GOP has the largest absolute byte excess among the four GOPs in the clip.

| Ancient Coral Garden, pictures 60–89 | Key payload | Hidden references | Hidden payload | Directly displayed payload | Stored pictures displayed |
|---|---:|---:|---:|---:|---:|
| AV1Sharp selected Q84 | 34,733 | 7 | 261,541 | 121,087 | 7 |
| libaom CRF 34 | 21,931 | 13 | 191,305 | 28,925 | 12 |
| libaom CRF 36 | 19,806 | 13 | 172,476 | 23,196 | 13 |

Libaom spends fewer bytes on key, hidden and directly displayed payload while coding almost twice as many hidden references. In the first managed replay, two- and three-picture groups used the same Q114 displayed, Q66 hidden starting and Q63 keyframe quantizers. Both variants preserved the keyframe samples and passed the total-error and worst-picture limits.

| Ancient Coral Garden replay | IVF bytes | Hidden payload | Directly displayed payload | PSNR gain over archive | Worst-picture loss | Luma SSIM |
|---|---:|---:|---:|---:|---:|---:|
| Archived four-picture structure | 417,948 | 261,541 | 121,087 | 0.000 dB | — | 0.965506 |
| Fixed two pictures | 445,000 | 363,499 | 46,156 | 0.134 dB | 0.331 dB | 0.966366 |
| Fixed three pictures | 432,773 | 313,257 | 84,186 | 0.189 dB | 0.334 dB | 0.966777 |
| Fixed three pictures, Q120 displayed and Q69 hidden | 422,142 | 300,737 | 86,076 | 0.057 dB | 0.400 dB | 0.965906 |
| Fixed three pictures, Q122 displayed and Q70 hidden | 414,828 | 297,126 | 82,373 | 0.035 dB | 0.386 dB | 0.965825 |

Two-picture groups cut directly displayed payload by 74,931 bytes. The 101,958 extra hidden bytes exceeded that saving. At the original quantizers, three-picture groups saved 36,901 displayed bytes and added 51,716 hidden bytes. The Q120 replay remained over the byte limit. The Q122 replay passed it, saving 3,120 bytes, or 0.75%, with slightly higher PSNR and luma SSIM than the archive. AV1Sharp, libaom and dav1d decoded identical samples for all four candidates, and the archived keyframe samples stayed identical. The earlier held-out results stay frozen.

The Q122 candidate used 1.730× the estimated libaom bytes at matched YUV PSNR and 1.694× at matched luma SSIM. The PSNR estimate uses CRF 34 and 36. A separate CRF 32 encode supplied the second endpoint for SSIM alongside CRF 34. Both estimates use the same picture range and include the standalone IVF header.

#### Hidden-reference rate on Ancient Coral Garden

The rate trace reproduced the Q122 three-picture encode byte for byte. It estimated 1,962,754 bits for luma coefficients, or 82.73% of the ten hidden tiles' bytes. Motion used another 182,025 estimated bits and chroma coefficients used 150,568. The profile includes picture 89, the final hidden reference in the GOP.

| Three-picture replay | IVF bytes | Hidden payload bytes | Estimated hidden luma coefficient bits | YUV PSNR | Luma SSIM |
|---|---:|---:|---:|---:|---:|
| Q122 control | 414,828 | 297,126 | 1,962,754 | 40.984581 | 0.965825 |
| Hidden luma bits priced 22% higher | 408,720 | 285,513 | 1,871,397 | 40.869578 | 0.964883 |
| Same higher price, hidden starting Q68 | 415,445 | 295,252 | 1,935,223 | 40.922564 | 0.965328 |
| Filter with up to three following source pictures | 411,984 | 293,215 | 1,933,921 | 40.973485 | 0.965595 |
| Filter with following pictures and local 8×8 motion refinement | 411,684 | 293,208 | 1,930,665 | 40.969661 | 0.965425 |

Pricing luma bits higher saved 11,613 hidden payload bytes. Directly displayed payload grew by 5,505 bytes and decoded quality fell below both error limits. A finer starting Q68 passed the per-picture limit and fell 0.027 dB short on the GOP. The guard kept the archive for both trials.

The filter stopped at detected scene changes and the GOP boundary. Both filter trials passed the guard at the control's starting quantizers. Refining local motion on 8×8 blocks saved another 300 bytes with slightly lower PSNR and luma SSIM. The simpler filter cleared the archive's luma SSIM and saved 5,964 bytes. It used 1.723× libaom's bytes at matched PSNR and 1.701× at matched luma SSIM, compared with 1.730× and 1.694× for the Q122 control. The three decoders agreed across 30 pictures in every replay.

The matched libaom brackets had a different reference schedule. Both encoded picture 89 from the keyframe before the first inter picture. CRF 34 used Q72 for that reference, then Q107–129 for its twelve other hidden pictures. CRF 36 used Q79 followed by Q114–138. The managed three-picture trial encoded all ten hidden pictures at Q70 and retained at most the preceding two anchors per hidden picture. Relative to the archived reconstruction, nine CRF 34 pictures and fourteen CRF 36 pictures exceeded the managed guard's 0.5 dB per-picture loss limit. That guard matters when testing this rate allocation at the same GOP PSNR.

The existing managed 29-picture hierarchy with a four-picture leaf span used the same thirteen hidden positions as libaom, in the same coded order. It used Q72 for the root and Q96–119 for the other hidden pictures. The eight-picture leaf-span variant retained five hidden positions. Both trials preserved the Q63 keyframe and used the same guard as the rolling groups.

| 29-picture hierarchy | IVF bytes | Hidden payload bytes | Directly displayed payload bytes | YUV PSNR | Luma SSIM | Worst-picture loss |
|---|---:|---:|---:|---:|---:|---:|
| Four-picture leaf span | 436,786 | 242,767 | 158,682 | 40.180386 | 0.958785 | 2.480 dB |
| Eight-picture leaf span | 469,322 | 194,675 | 239,333 | 40.462817 | 0.961334 | 1.535 dB |

Both hierarchies exceeded the archive's byte and error limits. The four-picture span lost over 0.5 dB on ten hidden and eight directly displayed pictures. Its displayed pictures needed Q74–122 under the guard, compared with Q128–136 for the CRF 34 libaom stream. Matching libaom's hidden-picture positions still left large differences in temporal prediction and quality allocation. AV1Sharp, libaom and dav1d agreed on the candidate samples.

For the simpler filter candidate, interpolating the libaom payload shares around matched PSNR attributes about 104 KB of the remaining gap to hidden pictures, 55 KB to directly displayed pictures and 13 KB to the keyframe. The control for the next prediction test is the filtered three-picture stream.

A separate probe compared 8×8 motion matches using the rolling stream's signalled references and one optional reference at a time. Adding the decoded long-hierarchy midpoint or endpoint reduced summed sampled hidden-picture absolute error by 6.1% and 6.4%. For directly displayed pictures the reductions were 0.7% and 0.4%. Adding already coded anchors six to eighteen positions back reduced sampled hidden-picture error by 1.4%. The probe measures prediction before reference encoding and signalling. A full encode must account for the extra reference's cost and any change to the pictures that use it.

The filter-only patch passed the Windows Release video suite in an isolated copy of the current production source. All 191 IVF fixtures reproduced their byte hashes with the filter option disabled. The older experimental encoder that supplied the camera controls fails the compound-residual fixture with or without the filter patch.

#### Coding one rolling reference early

The next experiment retained the three-picture cadence and coded one of its existing hidden pictures earlier. The encoder kept the reconstruction in a reserved slot and displayed it from that slot at its original position. For other hidden pictures it encoded both the normal reference pair and the pair with the early reference in place of the older reference. It chose the second pair when the encoded payload was smaller and the reconstructed squared error was no higher. Each GOP includes the full cost of the early picture. With the mode disabled, the experimental build reproduced the filtered control byte for byte.

| Ancient Coral Garden, pictures 60–89 | IVF bytes | Hidden payload bytes | YUV PSNR | Luma SSIM |
|---|---:|---:|---:|---:|
| Filtered rolling control | 411,984 | 293,215 | 40.973485 | 0.965595 |
| Picture 72 coded immediately after the keyframe | 421,854 | 308,029 | 40.994254 | 0.965850 |
| Picture 72 coded after picture 66 | 420,692 | 304,211 | 40.985787 | 0.965747 |
| Picture 75 coded immediately after the keyframe | 416,853 | 301,670 | 41.006475 | 0.965931 |
| Picture 75 coded after picture 66 | 428,127 | 312,801 | 41.008636 | 0.965920 |
| Picture 75 coded after picture 69 at Q70 | 408,601 | 289,776 | 40.993262 | 0.965758 |
| Picture 75 coded after picture 69 at Q72 | 408,098 | 289,354 | 40.990665 | 0.965746 |
| Picture 75 coded after picture 69 at Q74 | 424,509 | 306,248 | 40.985210 | 0.965688 |
| Same Q74 trial with a local 0.12 dB allowance | 408,661 | 289,276 | 40.985809 | 0.965668 |
| Picture 75 coded after picture 69 at Q78 | 422,854 | 303,767 | 40.973044 | 0.965568 |

At Q70, coding picture 75 from the references available after picture 69 cost 52,923 payload bytes, compared with 38,117 at its normal position. The closer early reference brought the payload of picture 72 from 36,011 to 18,715 bytes. Q72 saved a further 503 bytes across the GOP and lowered the worst picture loss against the archive to 0.390 dB. The Q74 and Q78 versions offered cheaper early pictures. Their higher downstream costs brought both files above the archive's byte limit. The keyframe's decoded samples stayed identical. AV1Sharp, libaom and dav1d agreed on all 30 pictures for each replay.

The Q74 selector normally rejected the cheaper prediction for picture 72 because it raised that picture's reconstructed error. Allowing a local loss of up to 0.12 dB against the normal prediction, capped by the existing archive-relative limit, brought the GOP down by 15,848 bytes from the strict Q74 run. The whole-GOP guard still applied and accepted the result. Q72 remained smaller and had higher GOP PSNR and luma SSIM.

The Q72 GOP used 1.699× libaom's bytes at matched PSNR and 1.673× at matched luma SSIM. Replacing just this GOP in the complete 120-picture Q84 stream brought the file to 861,787 bytes, 1.13% below the archive. The full clip measured 42.067503 dB and 0.971995 luma SSIM. It used 1.957× libaom's bytes at matched PSNR and 1.943× at matched luma SSIM. The three decoders agreed across all 120 displayed pictures, with keyframes at 0, 30, 60 and 90. The previous held-out results use the original selection.

A separate replay enabled the rate-distortion skip decision on the filtered control's hidden references. Hidden payload fell by 148 bytes and displayed payload rose by 942 bytes. The result used 412,778 bytes at 40.984540 dB and 0.965638 luma SSIM, which is an estimated 1.721× libaom at matched PSNR and 1.701× at matched luma SSIM. All three decoders agreed on its output.

On pictures 90–119 of the same clip, the fixed lead-six Q70 rule saved 1,209 bytes against the filtered rolling control at 0.003 dB higher PSNR. Luma SSIM fell by 0.000039. The Q72 replay used 237,234 bytes, 77 more than the archive, and lost 0.104 dB against it. The guard retained the archive for both early-reference variants. This tests transfer between GOPs from the same development clip.

#### Early-reference transfer across scenes

The fixed lead-six Q72 rule was also tested on the largest archived Q84 GOP in each of two other clips from the completed fourteenth set. Elk Bugling used pictures 90–119 and Firehole River used pictures 0–29. Both paired encodes used the Coral Garden rolling settings with the original keyframe and frozen archive for that GOP. The registered result is the stream already selected in the fourteenth-set replay.

| Scene and trial | IVF bytes | YUV PSNR | Luma SSIM |
|---|---:|---:|---:|
| Elk Bugling registered | 169,488 | 41.813927 | 0.963170 |
| Elk Bugling rolling | 173,457 | 41.927732 | 0.963952 |
| Elk Bugling early reference | 174,274 | 41.928756 | 0.963961 |
| Firehole River registered | 175,057 | 41.737244 | 0.975146 |
| Firehole River rolling | 181,849 | 41.773547 | 0.975246 |
| Firehole River early reference | 189,623 | 41.773153 | 0.975255 |

Elk Bugling's early anchor cost an additional 1,742 bytes and its preceding anchor saved 444. On Firehole River the early anchor cost an additional 8,206 bytes and its preceding anchor used the same payload. Forcing the timing increased both complete GOP sizes at effectively the rolling control's quality. Elk's candidate passed the original archive guard, and Firehole's exceeded the original archive's byte limit. AV1Sharp, libaom and dav1d decoded identical native samples for each candidate. These are development results.

The encoder then tested both reference orders by encoding the two hidden pictures before writing either one. It selected the early order when the pair used fewer bytes and had no increase in total reconstructed squared error. The comparison used the same starting quantizers in both orders. The normal decoded-quality guard checked the completed GOP.

| Q84 trial GOP | Rolling pair bytes | Early pair bytes | Chosen order | Complete candidate bytes |
|---|---:|---:|---|---:|
| Ancient Coral Garden, pictures 60–89 | 74,136 | 70,848 | Early | 408,098 |
| Ancient Coral Garden, pictures 90–119 | 22,278 | 20,342 | Rolling | 238,506 |
| Elk Bugling, pictures 90–119 | 14,758 | 16,056 | Rolling | 173,457 |
| Firehole River, pictures 0–29 | 20,804 | 29,010 | Rolling | 181,849 |

On Coral Garden pictures 60–89, selecting the early order reproduced the verified 408,098-byte candidate exactly. In the other three GOPs, selecting the rolling order reproduced their controls exactly. The second Coral Garden GOP's cheaper early pair increased squared error, and the complete rolling candidate exceeded its archive's byte limit. Testing three candidate positions kept the same choices on the first Coral Garden GOP, Elk Bugling and Firehole River.

At the earlier position on Firehole River, a separate pair comparison permitted up to 0.06 dB of local loss if both pictures stayed within their existing archive-relative limits. It chose picture 12 as the early reference and the complete candidate passed the archive guard. It saved 767 bytes versus the rolling control and finished at 181,082 bytes, still 6,025 bytes above the registered stream with 0.005 dB more PSNR. The three decoders agreed across all displayed pictures.

For the Q84 development replay, substituting only the verified Coral Garden clip and using the fourteenth-set linear interpolation changed the pooled PSNR ratio from 1.746× to 1.735×. The luma SSIM ratio went from 1.836× to 1.825×. The original held-out results use the registered selection.

#### The pair decision at all four quality points

The pair comparison also ran on Coral Garden pictures 60–89 at Q74, Q79 and Q89. The offsets came from Q84 and stayed fixed across the sweep. The displayed starting quantizer was Q+38, the hidden starting quantizer was Q−14, and the early reference used Q−12. The trial retained the original keyframe and decoded-error guard for each operating point.

| Operating point | Chosen order | Archived GOP bytes | Candidate GOP bytes | PSNR gain over archive | Worst-picture loss |
|---:|---|---:|---:|---:|---:|
| 74 | Rolling | 485,001 | 481,351 | 0.054 dB | 0.442 dB |
| 79 | Rolling | 448,472 | 445,540 | 0.038 dB | 0.422 dB |
| 84 | Early | 417,948 | 408,098 | 0.041 dB | 0.390 dB |
| 89 | Early | 387,426 | 378,441 | 0.024 dB | 0.430 dB |

The pair comparison declined an early reference at Q74 and Q79 because it raised the two pictures' combined byte count. It accepted at Q89 after the pair fell from 69,934 to 67,228 bytes with lower combined squared error. The complete GOP guard accepted all four results. At Q74 and Q79 the byte savings came from the rolling settings. AV1Sharp, libaom and dav1d agreed on the candidate samples.

The four complete development clips each replaced only Coral Garden pictures 60–89. All three decoders agreed across 120 pictures and the keyframe cadence stayed at 0, 30, 60 and 90. The pooled replay uses the same scene weights and measured libaom brackets as the registered comparison.

| Operating point | Pooled development bytes | Registered PSNR ratio | Development PSNR ratio | Registered luma SSIM ratio | Development luma SSIM ratio |
|---:|---:|---:|---:|---:|---:|
| 74 | 2,616,893 | 1.724× | 1.718× | 1.823× | 1.819× |
| 79 | 2,382,563 | 1.734× | 1.729× | 1.826× | 1.822× |
| 84 | 2,184,433 | 1.746× | 1.735× | 1.836× | 1.825× |
| 89 | 2,067,474 | 1.755× | 1.746× | 1.847× | 1.836× |

Across the four points, the replay saved 2,932–9,850 bytes directly. At the replay's matched PSNR points, meeting 1.25× would still require roughly 27–28% fewer bytes. This replay uses footage already used to develop the selector.

#### Three references within a hidden picture

The Q84 trial on Coral Garden pictures 60–89 let individual inter blocks use a third reference while keeping the existing keyframe and decoded-error guard. The two cheaper variants kept the strongest reference pair for compound prediction and offered the unused reference to single-reference blocks. The first variant reserved the newer reference for stationary prediction, removing it from the compound pair.

| Candidate | GOP bytes | Hidden picture bytes | YUV PSNR (dB) | Luma SSIM |
|---|---:|---:|---:|---:|
| Current two-reference selection | 408,098 | 289,354 | 40.990665 | 0.965746 |
| Reserve the newer reference for stationary blocks | 424,488 | 306,480 | 40.987947 | 0.965729 |
| Offer a stationary third reference alongside the best pair | 408,024 | 289,236 | 40.989109 | 0.965741 |
| Also search local motion against the third reference | 408,150 | 289,355 | 40.990774 | 0.965745 |

AV1Sharp, libaom and dav1d agreed on all 30 reconstructed pictures for each candidate. At picture 72, the local-motion variant chose the third reference for 12 blocks and reduced the frame OBU payload from 19,466 to 19,449 bytes. The forced stationary and local-motion variants alongside the best pair passed the archive guard. Requiring fewer bytes and no increase in decoded squared error than the current two-reference choice produced the original stream byte for byte in all three trials.

A separate trace compared the older and early two-reference encodes of picture 72 at the same quantizer. Choosing the cheaper existing result wherever it also had no more squared error saved an estimated 408 bytes before reference signalling, or 338 bytes after charging one bit per switched 8×8 region. The estimate allocates each leaf's arithmetic-coded bits by area so the two partition maps can be compared. It excludes the effect of switching blocks on neighbouring prediction and entropy contexts.

#### Residual coding at the matched libaom bracket

The decoder trace counted coded bits on the same GOP at the two libaom CRFs that bracketed its overall PSNR. The skip and compound percentages use inter-coded sample area as their denominator. Estimated luma bits cover inter coefficients only.

| Encoder | Picture role | Tile bytes | Estimated inter luma bits | Inter area with no residual | Compound inter area |
|---|---|---:|---:|---:|---:|
| AV1Sharp | Hidden | 288,808 | 1,908,149 | 0.29% | 15.52% |
| libaom CRF 34 | Hidden | 191,044 | 511,218 | 39.84% | 65.10% |
| libaom CRF 36 | Hidden | 172,218 | 433,767 | 40.57% | 68.48% |
| AV1Sharp | Displayed inter | 82,469 | 425,748 | 4.09% | 66.52% |
| libaom CRF 34 | Displayed inter | 28,623 | 148,687 | 75.35% | 83.95% |
| libaom CRF 36 | Displayed inter | 22,912 | 115,547 | 75.74% | 89.34% |

The libaom hidden reference at source picture 89 was more than 97% intra-coded at both CRFs. Excluding that picture still left about 40% of libaom's hidden inter area without residual coefficients. At picture 72, where all three encodes predominantly used compound prediction, libaom skipped coefficients on about 16% of inter area and used 5,373–6,136 tile bytes. AV1Sharp skipped 0.13% and used 19,411 tile bytes. The quality bracket applies to the whole GOP, so the picture-level counts describe coding decisions and spending. The three decoders agreed on all 30 output pictures for each stream.

Allowing intra prediction in the early managed reference at source picture 75 selected 187 intra blocks. That frame's payload fell by 67 bytes, while the full candidate grew from 408,098 to 423,222 bytes at 40.990601 dB PSNR and 0.965730 luma SSIM. Most of the extra bytes were in other hidden pictures. The archive guard rejected the candidate on size. All three decoders agreed on its output.

With the trace disabled, the instrumented decoder passed the Windows Release video checks and all 191 generated IVF files reproduced their baseline hashes.

#### Residual skip with explicit compound motion

The first trial let the encoder omit coefficients after choosing the compound references and motion vectors. It priced an empty residual against coding the residual with the selected prediction. The candidate used 407,729 bytes, down 369 bytes (0.09%) from the two-reference control, at 40.991423 dB YUV PSNR and 0.965746 luma SSIM. It passed the archive guard. The largest picture loss against the archive was 0.406 dB. All 30 decoded pictures agreed in AV1Sharp, libaom and dav1d.

| Picture role | Control inter area with no residual | Candidate inter area with no residual | Change in tile bytes |
|---|---:|---:|---:|
| Hidden | 0.29% | 0.41% | +328 |
| Displayed inter | 4.09% | 22.12% | −695 |

Displayed inter luma coefficient cost fell by an estimated 8,913 bits. The hidden inter luma coefficient count was essentially flat. The trial used the established reference selection and ran only on this development GOP. The encoder change remains in the local experimental build.

#### Choosing compound motion with residual skip

The next trial compared each compound motion candidate with and without coefficients before selecting the block's references and vectors. The disabled option reproduced the fixed-motion skip stream byte for byte. The first three enabled trials used the same coefficient price at emission and varied which picture roles used the joint search.

| Ancient Coral Garden pictures 60–89 | IVF bytes | YUV PSNR (dB) | Luma SSIM | Archive guard |
|---|---:|---:|---:|---|
| Two-reference control | 408,098 | 40.990665 | 0.965746 | Accepted |
| Consider skip after choosing motion | 407,729 | 40.991423 | 0.965746 | Accepted |
| Joint search on displayed inter pictures | 406,383 | 40.979737 | 0.965714 | Accepted |
| Joint search on hidden pictures | 423,479 | 40.992595 | 0.965737 | Size |
| Joint search on both | 421,834 | 40.979556 | 0.965701 | Size |
| Joint search on both with the local reference error allowance | 405,560 | 40.961923 | 0.965593 | Accepted |
| Both roles, double skip price | 422,093 | 40.920561 | 0.965552 | Size and error |
| Both roles, quadruple skip price | 428,420 | 40.822585 | 0.965569 | Size and error |
| Displayed role, double skip price | 407,132 | 40.952817 | 0.965765 | Picture error |
| Displayed role, quadruple skip price | 419,297 | 40.935133 | 0.966121 | Size and error |

With joint search on displayed pictures, 37.99% of displayed inter area had no residual. The fixed-motion skip result reached 22.12%. The displayed tile total fell a further 1,346 bytes and the hidden tiles reproduced the fixed-motion control. Applying joint search to hidden pictures also changed the reconstructed early reference. The strict comparison at picture 72 then rejected the early reference and used 36,007 bytes. The local allowance of up to 0.12 dB let the encoder choose the early pair at 19,309 bytes with 0.024 dB higher local loss. The normal total-error limit still applied. The budgeted trial's worst picture loss against the archive was 0.441 dB.

At four times the original price, joint search on both roles reached 74.27% skip coverage on displayed inter area, close to the libaom bracket. The displayed tiles still used 96,529 bytes and the GOP exceeded the archive's size and error limits. The higher price increased skip coverage and worsened the compression result.

At matched GOP PSNR, the displayed-only trial used 1.697× libaom's bytes, the two-reference control used 1.699×, and the budgeted trial used 1.702×. The budgeted trial spent 324,356 bytes outside directly displayed inter payload. The 1.25× target at that quality is about 297,900 bytes, so removing all 81,204 bytes of directly displayed inter payload would still leave a gap if the other payload and quality were fixed.

| Q84 transfer GOP | Rolling control bytes | Joint search bytes | Rolling PSNR | Joint PSNR | Previously selected bytes |
|---|---:|---:|---:|---:|---:|
| Elk Bugling, pictures 90–119 | 173,457 | 166,506 | 41.927732 | 41.798604 | 169,488 |
| Firehole River, pictures 0–29 | 181,849 | 176,268 | 41.773547 | 41.714245 | 175,057 |

Both transfer candidates passed the original archive guard. Replacing just the tested GOP in each full clip gave matched-PSNR ratios of 1.792× and 1.484× against libaom, respectively. Their previously selected streams used 1.798× and 1.479×. Using those two candidates and the displayed-only Coral Garden result gave 1.735× libaom's bytes at matched PSNR and 1.823× at matched luma SSIM across the three full development clips. Using the budgeted Coral Garden result gave 1.735× and 1.824×. The earlier replay that only replaced Coral Garden gave 1.735× and 1.825×. All three decoders agreed across 30 pictures per trial and 120 pictures per full clip. The fourteenth held-out results keep the previously registered selections.

#### Finer compound vectors

The next trial refined the leading compound predictor at quarter- and eighth-pixel offsets on 8×8 and 16×16 blocks. It used the regular interpolation filter and priced coefficients while comparing the vectors. On Coral Garden pictures 60–89 it used 406,770 bytes at 40.977378 dB YUV PSNR and 0.965699 luma SSIM. That is 387 bytes more than the displayed-only joint-search control at slightly lower quality. Hidden payload fell by 26 bytes and displayed payload rose by 413 bytes. The archive guard accepted the trial, with a worst-picture loss of 0.413 dB, and all three decoders agreed across 30 pictures. At matched PSNR the candidate used 1.700× libaom's bytes.

#### Transform choices on hidden luma residuals

The probe sampled 397 unsplit luma blocks with nonzero prediction error from the ten hidden pictures in Coral Garden pictures 60–89. For each block it retained the original predictor and quantizer, then priced the coefficients with a copy of the active tile entropy state. The instrumented run reproduced the 405,560-byte control byte for byte. AV1's transform tree splits these square prediction blocks into smaller squares. Two rectangular transforms in place of each square therefore model a change to the prediction partition. The two rectangles shared the original predictor, and the probe charged four or twelve extra bits per changed block to test sensitivity to partition and mode signalling. [AV1 variable transform-size syntax](https://aomediacodec.github.io/av1-spec/#var-tx-size-syntax)

| Sampled square size | Blocks | Directional search, change in coefficient bits | Directional search, change in squared error | Rectangular choice with four extra bits and no more error |
|---|---:|---:|---:|---:|
| 8×8 | 64 | +8.43% | −0.33% | 0.00% |
| 16×16 | 177 | +2.48% | −0.85% | −0.54% |
| 32×32 | 156 | — | — | 0.00% |

The directional search paid the expanded transform alphabet's coefficient signalling cost. Trying six quantization dead zones at the same declared quantizer and allowing either shape saved 111 estimated bits out of 46,330 without increased error on any sampled block. The repeated probe also reproduced the original stream. This estimate covers coefficient coding with a frozen predictor. It leaves out any improvement from independent motion on the rectangles and any effect on later reference pictures.

| Coral Garden pictures 60–89 | IVF bytes | Hidden payload | Displayed inter payload | YUV PSNR (dB) | Luma SSIM |
|---|---:|---:|---:|---:|---:|
| Joint skip with the local reference error allowance | 405,560 | 289,027 | 81,204 | 40.961923 | 0.965593 |
| Try directional transforms on hidden pictures | 407,594 | 288,347 | 83,918 | 40.965341 | 0.965621 |
| Also optimize directional coefficient levels | 407,555 | 288,526 | 83,700 | 40.962599 | 0.965576 |
| Try directional and flipped transforms on hidden pictures | 410,927 | 288,668 | 86,930 | 40.966910 | 0.965633 |
| Allow 8×8 luma transforms to split into four 4×4 transforms on hidden pictures | 404,380 | 289,080 | 79,971 | 40.964479 | 0.965634 |

The directional encodes reduced hidden payload and increased the full GOP byte count. The smaller-square trial split 40 hidden luma blocks and saved 1,180 bytes at slightly higher PSNR and luma SSIM. Most of the saving came from the displayed pictures that used the newly reconstructed references. Its matched GOP ratios were 1.696× libaom's bytes at YUV PSNR and 1.667× at luma SSIM. It retained the original keyframe and passed the archive guard. The largest picture loss was 0.392 dB.

The same small-square rule saved 1,103 bytes on Firehole River at 0.006 dB lower PSNR and used 10 extra bytes on Elk Bugling at 0.012 dB higher PSNR. Both passed the original archive guard. The three full Q84 development clips used 2,177,851 bytes, or 1.733× libaom at matched PSNR and 1.822× at matched luma SSIM. With the same prior compound-skip settings they used 1.735× and 1.824×. AV1Sharp, libaom and dav1d agreed on all 30 reconstructed pictures for every trial and all 120 pictures for each replay. Independently decoded squared errors matched the encoder's guard on each picture of the three small-square GOPs.

The decoder trace covered the two libaom encodes bracketing the GOP's PSNR. In inter blocks with a residual flag set, rectangles covered 1.79–2.11% of hidden luma area. Directional transforms with nonzero coefficients covered 13.85–16.75%, including 6.92–8.62% with a flipped directional transform. The first AV1Sharp directional trial reached 0.07% with its existing two-dimensional directional choices. The flipped variant reached 0.15% total directional area, including 0.11% flipped. All six traced streams still matched the independent decoder hashes.

#### Prediction error before coding coefficients

The decoder saved the luma prediction error before reading residual coefficients on Coral Garden picture 72. All three streams coded this picture as a hidden reference. The comparison used the same 905,600 luma samples in each stream, or 98.26% of the picture. Each sample was in an inter block with no intra blend in all three encodes.

| Stream | Prediction luma MSE on shared samples | Luma coefficient bits for picture 72 | Tile bytes |
|---|---:|---:|---:|
| AV1Sharp, smaller-square trial | 35.99 | 122,531 | 18,927 |
| libaom CRF 34 | 17.49 | 39,457 | 6,136 |
| libaom CRF 36 | 18.12 | 34,614 | 5,373 |

Libaom starts from about half the luma prediction error on the shared area. The coefficient and tile counts cover the full picture. The quality bracket covers the whole GOP, and each stream uses its own reconstructed references, motion and partitions. The measurement leaves their separate contributions open. All three decoder hashes agreed for every stream. With profiling disabled, the Windows Release video suite reproduced all 191 earlier IVF fixture hashes.

### Quantization of hidden references

A separate development trial sampled nearby pictures to estimate how often regions of each hidden reference would be reused. It assigned finer quantization to regions with more estimated reuse. On the first 30 plume pictures, this reduced the filtered hierarchy from 144,722 to an estimated 139,967 bytes at matched PSNR and 142,751 bytes at matched luma SSIM. The savings were 3.29% and 1.36%. Both estimates interpolate between Q100 and Q102. Those streams preserved the keyframe packet and matched native samples in AV1Sharp, libaom and dav1d.

On the full plume clip with filtered references and skip pricing, adding the reuse estimate used an interpolated 595,169 bytes at the frozen Q84 PSNR and 559,790 bytes at its luma SSIM. Compared with the same filtered and skip-priced trial without reuse-based quantization, that saved 0.60% at matched PSNR and grew the file by 2.76% at matched luma SSIM.

The Windows Release video suite exercises motion-compensated filtering and anchor quantization together. AV1Sharp, libaom and dav1d agree on the decoded samples. The 167 earlier IVF fixtures reproduced their bitstream hashes in the regression run.

With the shipping CLI's buffered settings on the same plume excerpt, motion-compensated filtering saved 0.52% at matched PSNR and increased luma SSIM bytes by 0.06% over the unfiltered control. Adding reuse-based quantization to this configuration increased bytes by 2.02% at matched PSNR and 0.72% at matched luma SSIM compared with filtering alone. The gains above came from the separate development preset. Both CLI options remain opt-in.

### CLI timing for local motion refinement

On the 30-picture 720p turtle excerpt, five alternating Windows Release CLI pairs followed one warm-up per mode. The runs include process startup and file I/O. Each mode reproduced its verified IVF hash on all five runs. Peak working set is the median of the process peaks sampled during each run.

| Q75 preset | Median seconds | Median fps | Median peak working set | File bytes |
| --- | ---: | ---: | ---: | ---: |
| Fixed | 32.26 | 0.930 | 222 MB | 337,658 |
| Local refinement and low-delay CDF reuse | 38.42 | 0.781 | 240 MB | 318,554 |

Median CLI time increased 19.1%. The separate warmed in-memory run measured a 28.8% increase while other reference encodes were active.

Five alternating CLI pairs on the first 30 lava fountain pictures compared the earlier motion preset at Q75 with the combined split-transform and luma rate preset at Q88. The candidate was 0.066 dB lower in YUV PSNR and 0.000231 higher in luma SSIM. Median encode time fell from 60.23 to 57.45 seconds, or 4.61%, and median sampled peak working set was about 254 MB in both modes. Each mode reproduced its verified stream on every run. Other encodes were active during these measurements.

Five warmed in-memory pairs using the same two streams measured 58.23 and 55.89 seconds, or 0.515 and 0.537 frames per second. Median managed allocation fell from 5.903 GB to 5.873 GB. The shared process peaked at 458 MB. Each mode reproduced its verified IVF hash.

Five alternating CLI pairs on the first 30 plume pictures compared frozen low delay with the single-encode reference selector. After one warm-up per mode, the medians were 37.60 and 40.85 seconds, or 0.798 and 0.734 frames per second. The selected file was 11.22% smaller. Each mode reproduced its verified IVF hash on all five runs. Other encodes shared the machine, and these timings cover the selector before adding the fallback encode.

Five warmed in-memory pairs on the same excerpt compared frozen low delay with the selector and its fallback check. The medians were 35.74 and 73.23 seconds, or 0.839 and 0.410 frames per second. The output sizes were 163,006 and 137,864 bytes. Median managed allocations were 5.352 GB and 11.532 GB. The shared process peaked at 625 MB. Both modes reproduced their verified IVF hashes on all five runs.

Five CLI pairs measured 37.25 and 75.07 seconds, with median process peaks of 329 and 325 MB. A separate full-plume run of the guarded selector took 305.22 seconds with one GOP worker and 158.54 seconds with two. Both worker counts produced the same file. Other encodes shared the machine during these measurements.
