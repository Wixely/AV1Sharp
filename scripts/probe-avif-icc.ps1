param(
    [Parameter(Mandatory)][string]$Decoder,
    [Parameter(Mandatory)][string]$Avifenc,
    [Parameter(Mandatory)][string]$Avifdec,
    [Parameter(Mandatory)][string]$LittleCms,
    [Parameter(Mandatory)][string]$Output,
    [string]$ProfileDirectory,
    [switch]$IncludeLookupProfiles
)

$ErrorActionPreference = 'Stop'
$managed = (Resolve-Path -LiteralPath $Decoder).Path
$avifencPath = (Resolve-Path -LiteralPath $Avifenc).Path
$avifdecPath = (Resolve-Path -LiteralPath $Avifdec).Path
$littleCmsPath = (Resolve-Path -LiteralPath $LittleCms).Path
$root = (New-Item -ItemType Directory -Path $Output).FullName
$download = !$ProfileDirectory
if ($download) { $ProfileDirectory = $root }
else { $ProfileDirectory = (Resolve-Path -LiteralPath $ProfileDirectory).Path }
$source = 'https://github.com/saucecontrol/Compact-ICC-Profiles/tree/bdd84663061bc4ae95ca70decff54f581e27f702'
$downloadRoot = 'https://raw.githubusercontent.com/saucecontrol/Compact-ICC-Profiles/bdd84663061bc4ae95ca70decff54f581e27f702/profiles'
$profiles = [ordered]@{
    'sRGB-v2-micro' = '0A8A33AEA66A6F154A5642EBE168EF287E73265D9F7B51C42A45E6EEDBACDA7A'
    'DisplayP3-v4' = 'CB51DE38E482EE974C0C76B9689E16AAD04BAD16E226FED2F30C842D15FF3A3D'
    'AdobeCompat-v2' = '60FB2ADECACF82132DB0B1C09B303316F3BBD9E2823E7BA096D01627D12D57C9'
}

# Little CMS is used only by this reference probe.
if (!('Av1SharpIccReference' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class Av1SharpIccReference
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr LoadLibrary(string path);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr cmsOpenProfileFromMem(byte[] profile, uint size);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr cmsCreateXYZProfile();
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr cmsCreateTransform(IntPtr input, uint inputType, IntPtr output,
        uint outputType, uint intent, uint flags);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void cmsDoTransform(IntPtr transform, float[] input, [Out] float[] output, uint count);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void cmsDeleteTransform(IntPtr transform);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int cmsCloseProfile(IntPtr profile);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr cmsCreateProfilePlaceholder(IntPtr context);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void cmsSetProfileVersion(IntPtr profile, double version);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void cmsSetDeviceClass(IntPtr profile, uint signature);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void cmsSetColorSpace(IntPtr profile, uint signature);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void cmsSetPCS(IntPtr profile, uint signature);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr cmsPipelineAlloc(IntPtr context, uint input, uint output);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void cmsPipelineFree(IntPtr pipeline);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int cmsPipelineInsertStage(IntPtr pipeline, int position, IntPtr stage);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int cmsPipelineSetSaveAs8bitsFlag(IntPtr pipeline, int enabled);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr cmsBuildGamma(IntPtr context, double gamma);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void cmsFreeToneCurve(IntPtr curve);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr cmsStageAllocToneCurves(IntPtr context, uint channels, IntPtr[] curves);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr cmsStageAllocCLut16bitGranular(IntPtr context, uint[] grid, uint input, uint output, ushort[] table);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr cmsStageAllocMatrix(IntPtr context, uint rows, uint cols, double[] matrix, double[] offset);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void cmsStageFree(IntPtr stage);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int cmsWriteTag(IntPtr profile, uint signature, IntPtr tag);
    [DllImport("liblcms2-2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int cmsSaveProfileToMem(IntPtr profile, byte[] destination, ref uint size);

    public static byte[] LookupProfile(bool version4, bool eightBit, bool lab)
    {
        IntPtr profile = cmsCreateProfilePlaceholder(IntPtr.Zero);
        IntPtr pipeline = cmsPipelineAlloc(IntPtr.Zero, 3, 3);
        try
        {
            if (profile == IntPtr.Zero || pipeline == IntPtr.Zero) throw new InvalidOperationException("Little CMS allocation failed.");
            cmsSetProfileVersion(profile, version4 ? 4.3 : 2.4);
            cmsSetDeviceClass(profile, 0x73636e72);
            cmsSetColorSpace(profile, 0x52474220);
            cmsSetPCS(profile, lab ? 0x4c616220u : 0x58595a20u);
            if (eightBit) cmsPipelineSetSaveAs8bitsFlag(pipeline, 1);
            AddCurves(pipeline, version4 ? 1.16 : 1);
            uint[] grid = version4 ? new uint[] { 3, 4, 5 } : new uint[] { 4, 4, 4 };
            ushort[] table = new ushort[grid[0] * grid[1] * grid[2] * 3];
            int position = 0;
            for (int r = 0; r < grid[0]; r++)
                for (int g = 0; g < grid[1]; g++)
                    for (int b = 0; b < grid[2]; b++)
                    {
                        double red = r / (grid[0] - 1.0), green = g / (grid[1] - 1.0), blue = b / (grid[2] - 1.0);
                        double[] sample = !lab
                            ? new double[] { .04 + .28 * red + .04 * green * blue, .04 + .32 * green + .05 * red * blue,
                                .03 + .30 * blue + .04 * red * green }
                            : new double[] { .15 + .35 * red + .25 * green + .10 * blue, .42 + .12 * red * green,
                                .45 + .12 * blue - .09 * red * blue };
                        foreach (double value in sample) table[position++] = (ushort)Math.Round(value * 65535);
                    }
            AddStage(pipeline, cmsStageAllocCLut16bitGranular(IntPtr.Zero, grid, 3, 3, table));
            if (version4)
            {
                AddCurves(pipeline, 1.05);
                AddStage(pipeline, cmsStageAllocMatrix(IntPtr.Zero, 3, 3, new double[] { .9, .06, .04, .02, .92, .06, .02, .02, .96 },
                    new double[] { .012, .008, .016 }));
            }
            AddCurves(pipeline, version4 ? 1.09 : 1);
            uint size = 0;
            // Version 2 also exercises the A2B0 fallback for a missing A2B1.
            if (cmsWriteTag(profile, version4 ? 0x41324231u : 0x41324230u, pipeline) == 0 ||
                cmsSaveProfileToMem(profile, null, ref size) == 0)
                throw new InvalidOperationException("Little CMS could not size the lookup profile.");
            byte[] data = new byte[size];
            if (cmsSaveProfileToMem(profile, data, ref size) == 0)
                throw new InvalidOperationException("Little CMS could not save the lookup profile.");
            return data;
        }
        finally
        {
            if (pipeline != IntPtr.Zero) cmsPipelineFree(pipeline);
            if (profile != IntPtr.Zero) cmsCloseProfile(profile);
        }

    }

    private static void AddCurves(IntPtr pipeline, double gamma)
    {
        IntPtr curve = cmsBuildGamma(IntPtr.Zero, gamma);
        if (curve == IntPtr.Zero) throw new InvalidOperationException("Little CMS could not make a lookup curve.");
        try { AddStage(pipeline, cmsStageAllocToneCurves(IntPtr.Zero, 3, new IntPtr[] { curve, curve, curve })); }
        finally { cmsFreeToneCurve(curve); }
    }

    private static void AddStage(IntPtr pipeline, IntPtr stage)
    {
        if (stage != IntPtr.Zero && cmsPipelineInsertStage(pipeline, 1, stage) != 0) return;
        if (stage != IntPtr.Zero) cmsStageFree(stage);
        throw new InvalidOperationException("Little CMS could not add a lookup stage.");
    }

    public static float[] RelativeXyz(byte[] profile, float[] rgb)
    {
        const uint rgbFloat = (1 << 22) | (4 << 16) | (3 << 3) | 4;
        const uint xyzFloat = (1 << 22) | (9 << 16) | (3 << 3) | 4;
        IntPtr input = cmsOpenProfileFromMem(profile, (uint)profile.Length);
        IntPtr output = cmsCreateXYZProfile();
        IntPtr transform = IntPtr.Zero;
        try
        {
            if (input == IntPtr.Zero || output == IntPtr.Zero)
                throw new InvalidOperationException("Little CMS could not open a profile.");
            transform = cmsCreateTransform(input, rgbFloat, output, xyzFloat, 1, 0x0100);
            if (transform == IntPtr.Zero)
                throw new InvalidOperationException("Little CMS could not create the relative colorimetric transform.");
            float[] xyz = new float[rgb.Length];
            cmsDoTransform(transform, rgb, xyz, (uint)(rgb.Length / 3));
            return xyz;
        }
        finally
        {
            if (transform != IntPtr.Zero) cmsDeleteTransform(transform);
            if (output != IntPtr.Zero) cmsCloseProfile(output);
            if (input != IntPtr.Zero) cmsCloseProfile(input);
        }
    }
}
'@
}
if ([Av1SharpIccReference]::LoadLibrary($littleCmsPath) -eq [IntPtr]::Zero) {
    throw "Unable to load Little CMS from the supplied path."
}
$lookupProfiles = @{
    'Generated-mAB-XYZ' = @{ Version4 = $true; EightBit = $false; Lab = $false; Type = 'mAB '; Tag = 'A2B1' }
    'Generated-mAB-Lab' = @{ Version4 = $true; EightBit = $false; Lab = $true; Type = 'mAB '; Tag = 'A2B1' }
    'Generated-mft2-XYZ' = @{ Version4 = $false; EightBit = $false; Lab = $false; Type = 'mft2'; Tag = 'A2B0' }
    'Generated-mft2-Lab' = @{ Version4 = $false; EightBit = $false; Lab = $true; Type = 'mft2'; Tag = 'A2B0' }
    'Generated-mft1-Lab' = @{ Version4 = $false; EightBit = $true; Lab = $true; Type = 'mft1'; Tag = 'A2B0' }
}
if ($IncludeLookupProfiles) {
    foreach ($name in $lookupProfiles.Keys) {
        $options = $lookupProfiles[$name]
        $data = [Av1SharpIccReference]::LookupProfile($options.Version4, $options.EightBit, $options.Lab)
        $file = Join-Path $root "$name.icc"
        $offset = ([int]$data[136] -shl 24) -bor ([int]$data[137] -shl 16) -bor
            ([int]$data[138] -shl 8) -bor ([int]$data[139])
        if ([Text.Encoding]::ASCII.GetString($data, 132, 4) -cne $options.Tag -or
            [Text.Encoding]::ASCII.GetString($data, $offset, 4) -cne $options.Type) {
            throw "Little CMS generated an unexpected tag for $name."
        }
        [IO.File]::WriteAllBytes($file, $data)
        $profiles[$name] = (Get-FileHash -LiteralPath $file).Hash
    }
}

function Read-PngProfile([string]$Path) {
    $png = [IO.File]::ReadAllBytes($Path)
    for ($position = 8; $position + 12 -le $png.Length; $position += 12 + $length) {
        $length = ([int]$png[$position] -shl 24) -bor ([int]$png[$position + 1] -shl 16) -bor
            ([int]$png[$position + 2] -shl 8) -bor [int]$png[$position + 3]
        if ($length -lt 0 -or $position + 12 + $length -gt $png.Length) { throw 'Malformed PNG chunk.' }
        if ([Text.Encoding]::ASCII.GetString($png, $position + 4, 4) -eq 'iCCP') {
            $start = $position + 8
            $end = $start + $length
            $method = [Array]::IndexOf($png, [byte]0, $start, $length) + 1
            if ($method -le $start -or $method + 7 -gt $end -or $png[$method] -ne 0) { throw 'Malformed iCCP chunk.' }
            $inputStream = [IO.MemoryStream]::new($png, $method + 3, $end - $method - 7)
            $deflate = [IO.Compression.DeflateStream]::new($inputStream, [IO.Compression.CompressionMode]::Decompress)
            $outputStream = [IO.MemoryStream]::new()
            try {
                $deflate.CopyTo($outputStream)
                return ,$outputStream.ToArray()
            } finally {
                $deflate.Dispose()
                $inputStream.Dispose()
                $outputStream.Dispose()
            }
        }
    }
    throw 'The PNG has no embedded ICC profile.'
}

$reports = foreach ($name in $profiles.Keys) {
    $generated = $lookupProfiles.ContainsKey($name)
    $profile = Join-Path $(if ($generated) { $root } else { $ProfileDirectory }) "$name.icc"
    if ($download -and !$generated) { Invoke-WebRequest -UseBasicParsing -Uri "$downloadRoot/$name.icc" -OutFile $profile }
    if ((Get-FileHash -LiteralPath $profile).Hash -ne $profiles[$name]) { throw "Unexpected ICC payload for $name." }
    $managedAvif = Join-Path $root "$name-managed.avif"
    $referenceAvif = Join-Path $root "$name-reference.avif"
    $y4m = Join-Path $root "$name.y4m"
    & $managed --write-avif-icc-fixture $profile $managedAvif $y4m
    if ($LASTEXITCODE) { throw "AV1Sharp could not write $name." }
    & $avifencPath -j 1 -l -s 8 --cicp 2/2/0 --icc $profile $y4m $referenceAvif | Out-Host
    if ($LASTEXITCODE) { throw "libavif could not write $name." }
    $png = Join-Path $root "$name-managed.png"
    & $avifdecPath -j 1 $managedAvif $png | Out-Host
    if ($LASTEXITCODE) { throw "libavif could not decode the managed AVIF for $name." }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $pngProfileHash = [BitConverter]::ToString($sha.ComputeHash((Read-PngProfile $png))).Replace('-','') }
    finally { $sha.Dispose() }
    if ($pngProfileHash -ne $profiles[$name]) { throw "ICC payload changed in libavif's PNG for $name." }
    $rgb = New-Object 'single[]' (17 * 13 * 3)
    for ($y = 0; $y -lt 13; $y++) {
        for ($x = 0; $x -lt 17; $x++) {
            $i = 3 * (17 * $y + $x)
            $rgb[$i] = [Math]::Floor(4095 * $x / 16) / 4095
            $rgb[$i + 1] = [Math]::Floor(4095 * $y / 12) / 4095
            $rgb[$i + 2] = [Math]::Floor(4095 * ($x + $y) / 28) / 4095
        }
    }
    $expected = [Av1SharpIccReference]::RelativeXyz([IO.File]::ReadAllBytes($profile), $rgb)
    foreach ($avif in $managedAvif, $referenceAvif) {
        $xyz = [IO.Path]::ChangeExtension($avif, '.xyz')
        $actual = & $managed --decode-avif-icc $avif $xyz
        if ($LASTEXITCODE -or $actual -ne "17x13, ICC SHA256=$($profiles[$name])") {
            throw "AV1Sharp could not recover the ICC payload from $avif."
        }
        $bytes = [IO.File]::ReadAllBytes($xyz)
        if ($bytes.Length -ne 4 * $expected.Length) { throw "Unexpected XYZ sample count for $name." }
        $peak = 0.0
        for ($i = 0; $i -lt $expected.Length; $i++) {
            $value = [BitConverter]::ToSingle($bytes, 4 * $i)
            $peak = [Math]::Max($peak, [Math]::Abs([double]$value - $expected[$i]))
        }
        if (!($peak -le .00004)) { throw "ICC transform differs from Little CMS for $name. Peak error $peak." }
        [pscustomobject]@{
            Profile = $name
            ProfileSha256 = $profiles[$name]
            License = $(if ($generated) { 'Generated fixture' } else { 'CC0-1.0' })
            Source = $(if ($generated) { 'Generated by Little CMS' } else { $source })
            Writer = $(if ($avif -eq $managedAvif) { 'AV1Sharp' } else { 'libavif' })
            AvifSha256 = (Get-FileHash -LiteralPath $avif).Hash
            LittleCmsSha256 = (Get-FileHash -LiteralPath $littleCmsPath).Hash
            MaxAbsoluteXyzError = $peak
        }
    }
}
$reports | ConvertTo-Json -Depth 4 | Set-Content -Encoding UTF8 (Join-Path $root 'fixtures.json')
$reports | Format-Table Profile,Writer,MaxAbsoluteXyzError
