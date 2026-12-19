param(
    [Parameter(Mandatory)][string]$Decoder,
    [Parameter(Mandatory)][string]$HeifDecoder,
    [Parameter(Mandatory)][string]$ManagedOverlay,
    [Parameter(Mandatory)][string]$Output
)

$ErrorActionPreference = 'Stop'
$managed = (Resolve-Path -LiteralPath $Decoder).Path
$reference = (Resolve-Path -LiteralPath $HeifDecoder).Path
$managedInput = (Resolve-Path -LiteralPath $ManagedOverlay).Path
$directory = (New-Item -ItemType Directory -Force -Path $Output).FullName
$formerPath = $env:PATH
$env:PATH = "$(Split-Path -Parent $reference);$formerPath"

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class HeifOverlayFixture
{
    [StructLayout(LayoutKind.Sequential)] struct Error { public int Code, Subcode; public IntPtr Message; }
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern IntPtr heif_context_alloc();
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern void heif_context_free(IntPtr context);
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern void heif_image_handle_release(IntPtr handle);
    
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern Error heif_image_create(int width, int height, int color, int chroma, out IntPtr image);
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern Error heif_image_add_plane(IntPtr image, int channel, int width, int height, int depth);
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern IntPtr heif_image_get_plane(IntPtr image, int channel, out int stride);
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern void heif_image_release(IntPtr image);
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern Error heif_context_get_encoder_for_format(IntPtr context, int format, out IntPtr encoder);
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern Error heif_encoder_set_lossless(IntPtr encoder, int lossless);
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern void heif_encoder_release(IntPtr encoder);
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern Error heif_context_encode_image(IntPtr context, IntPtr image, IntPtr encoder, IntPtr options, out IntPtr handle);
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern uint heif_image_handle_get_item_id(IntPtr handle);
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern Error heif_context_add_overlay_image(IntPtr context, uint width, uint height, ushort count, uint[] ids, int[] offsets, ushort[] bg, out IntPtr handle);
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern Error heif_context_set_primary_image(IntPtr context, IntPtr handle);
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern Error heif_context_write_to_file(IntPtr context, string path);
    [DllImport("libheif.dll", CallingConvention=CallingConvention.Cdecl)] static extern void heif_context_set_major_brand(IntPtr context, uint brand);
    public static void Generate(string output)
    {
        IntPtr context = heif_context_alloc(), handle = IntPtr.Zero, encoder = IntPtr.Zero;
        try
        {
            Check(heif_context_get_encoder_for_format(context, 4, out encoder));
            Check(heif_encoder_set_lossless(encoder, 1));
            uint[] sources = {
                Encode(context, encoder, 5, 3, 0, 0, 255, new byte[] {255,255,255,255,255,255,255,255,255,255,255,255,255,255,255}),
                Encode(context, encoder, 4, 3, 255, 0, 0, new byte[] {255,0,255,0,255,0,0,255,255,0,255,255})
            };
            Check(heif_context_add_overlay_image(context, 8, 6, 2, sources, new[] {-1,1,2,2}, new ushort[] {0,65535,0,65535}, out handle));
            Check(heif_context_set_primary_image(context, handle));
            heif_context_set_major_brand(context, 0x61766966);
            Check(heif_context_write_to_file(context, output));
        }
        finally
        {
            if (handle != IntPtr.Zero) heif_image_handle_release(handle);
            if (encoder != IntPtr.Zero) heif_encoder_release(encoder);
            heif_context_free(context);
        }
    }
    static uint Encode(IntPtr context, IntPtr encoder, int width, int height, byte r, byte g, byte b, byte[] alpha)
    {
        IntPtr image;
        Check(heif_image_create(width, height, 1, 11, out image));
        IntPtr handle = IntPtr.Zero;
        try
        {
            Check(heif_image_add_plane(image, 10, width, height, 8));
            int stride;
            IntPtr target = heif_image_get_plane(image, 10, out stride);
            for (int y = 0; y < height; y++)
            {
                var row = new byte[width * 4];
                for (int x = 0; x < width; x++)
                {
                    row[4*x] = r;
                    row[4*x+1] = g;
                    row[4*x+2] = b;
                    row[4*x+3] = alpha[y*width+x];
                }
                Marshal.Copy(row, 0, IntPtr.Add(target, stride * y), row.Length);
            }
            Check(heif_context_encode_image(context, image, encoder, IntPtr.Zero, out handle));
            return heif_image_handle_get_item_id(handle);
        }
        finally
        {
            if (handle != IntPtr.Zero) heif_image_handle_release(handle);
            heif_image_release(image);
        }
    }
    static void Check(Error error)
    {
        if (error.Code != 0) throw new InvalidOperationException(Marshal.PtrToStringAnsi(error.Message));
    }
}
'@

function Get-PngRgbaHash([string]$Path) {
    $image = New-Object Drawing.Bitmap($Path)
    try {
        $pixels = New-Object byte[] (4 * $image.Width * $image.Height)
        for ($y = 0; $y -lt $image.Height; $y++) {
            for ($x = 0; $x -lt $image.Width; $x++) {
                $color = $image.GetPixel($x, $y)
                $i = 4 * ($y * $image.Width + $x)
                $pixels[$i] = $color.R
                $pixels[$i + 1] = $color.G
                $pixels[$i + 2] = $color.B
                $pixels[$i + 3] = $color.A
            }
        }
        $sha256 = [Security.Cryptography.SHA256]::Create()
        try {
            [BitConverter]::ToString($sha256.ComputeHash($pixels)).Replace('-', '').ToLowerInvariant()
        } finally {
            $sha256.Dispose()
        }
    } finally {
        $image.Dispose()
    }
}

try {
    Add-Type -AssemblyName System.Drawing
    $externalInput = Join-Path $directory 'external-overlay.avif'
    [HeifOverlayFixture]::Generate($externalInput)
    $cases = @(
        @{ Name = 'external'; Input = $externalInput },
        @{ Name = 'managed'; Input = $managedInput }
    )
    $results = foreach ($case in $cases) {
        $png = Join-Path $directory "$($case.Name).png"
        & $reference $case.Input $png | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "libheif could not decode the $($case.Name) overlay." }
        $digest = & $managed --hash-avif-rgba $case.Input
        if ($LASTEXITCODE -ne 0) { throw "AV1Sharp could not decode the $($case.Name) overlay." }
        $referenceHash = Get-PngRgbaHash $png
        if ($digest -cne "SHA256=$referenceHash") {
            throw "Rendered RGBA differs on the $($case.Name) overlay."
        }
        [pscustomobject]@{
            Writer = $case.Name
            InputSHA256 = (Get-FileHash -LiteralPath $case.Input).Hash
            RgbaSHA256 = $referenceHash
            HeifDecoderSHA256 = (Get-FileHash -LiteralPath $reference).Hash
            ManagedDecoderSHA256 = (Get-FileHash -LiteralPath $managed).Hash
        }
    }
    $results | Export-Csv (Join-Path $directory 'results.csv') -NoTypeInformation
    $results | Format-Table -AutoSize
} finally {
    $env:PATH = $formerPath
}
