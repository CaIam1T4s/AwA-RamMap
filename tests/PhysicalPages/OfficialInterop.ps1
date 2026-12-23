# Windows PowerShell 5.1, elevated. No input injection or changes to system memory.
param(
    [Parameter(Mandatory)][string]$RamMap64,
    [Parameter(Mandatory)][string]$Report,
    [switch]$AcceptEula
)
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $RamMap64).Path
$reportPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Report)
$work = Join-Path ([IO.Path]::GetTempPath()) ('awa-rmp-' + [guid]::NewGuid().ToString('N'))
$summary = [ordered]@{ passed = $false; stage = 'signature' }

function Stop-TestProcess($process) {
    if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
    $process.Dispose()
}

function Save-Official([string]$path) {
    $process = Start-Process -FilePath $exe -ArgumentList ('"' + $path + '"') -PassThru
    try {
        $deadline = [DateTime]::UtcNow.AddMinutes(3)
        do {
            Start-Sleep -Milliseconds 400
            if (Test-Path -LiteralPath $path) {
                try { $stream = [IO.File]::Open($path, 'Open', 'Read', 'None') }
                catch [IO.IOException] { continue }
                try {
                    if ($stream.Length -gt 32) {
                        [void]$stream.Seek(-32, 'End')
                        $tail = New-Object byte[] 32
                        if ($stream.Read($tail, 0, 32) -eq 32 -and [Text.Encoding]::ASCII.GetString($tail).TrimEnd().EndsWith('</root>')) { return }
                    }
                } finally { $stream.Dispose() }
            }
        } while (!$process.HasExited -and [DateTime]::UtcNow -lt $deadline)
        throw 'Official snapshot was not completed.'
    } finally { Stop-TestProcess $process }
}

function Read-UseCounts([string]$path) {
    $process = Start-Process -FilePath $exe -ArgumentList ('-o "' + $path + '"') -PassThru
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds(90)
        $previous = $null
        do {
            Start-Sleep -Milliseconds 750
            $process.Refresh()
            if ($process.HasExited) { break }
            if ($process.MainWindowTitle -ne "RamMap - $path" -or !$process.Responding) { continue }
            $handle = $process.MainWindowHandle
            if (![RamMapWindow]::IsWindowEnabled($handle)) { continue }
            $rect = New-Object Drawing.Rectangle
            if (![RamMapWindow]::GetClientRect($handle, [ref]$rect) -or $rect.Width -lt 300 -or $rect.Height -lt 250) { continue }
            $image = New-Object Drawing.Bitmap $rect.Width,$rect.Height
            $graphics = [Drawing.Graphics]::FromImage($image)
            $buffer = New-Object IO.MemoryStream
            try {
                $dc = $graphics.GetHdc()
                try { $ok = [RamMapWindow]::PrintWindow($handle, $dc, 3) }
                finally { $graphics.ReleaseHdc($dc) }
                if (!$ok) { continue }
                # Reject blank desktop captures even if both runs produced identical images.
                $colors = [Collections.Generic.HashSet[int]]::new()
                for ($y = 40; $y -lt $rect.Height; $y += 7) {
                    for ($x = 0; $x -lt $rect.Width; $x += 7) {
                        $pixel = $image.GetPixel($x, $y)
                        if ($pixel.GetSaturation() -gt 0.15) { [void]$colors.Add($pixel.ToArgb()) }
                    }
                }
                if ($colors.Count -lt 6) { continue }
                $image.Save($buffer, [Drawing.Imaging.ImageFormat]::Png)
                $buffer.Position = 0
                $hash = (Get-FileHash -Algorithm SHA256 -InputStream $buffer).Hash
                if ($previous -eq $hash) { return $hash }
                $previous = $hash
            } finally { $buffer.Dispose(); $graphics.Dispose(); $image.Dispose() }
        } while ([DateTime]::UtcNow -lt $deadline)
        throw 'No stable populated official window for the requested file.'
    } finally { Stop-TestProcess $process }
}

try {
    $signature = Get-AuthenticodeSignature -LiteralPath $exe
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '^CN=Microsoft Corporation,') { throw 'Invalid Microsoft signature.' }
    $version = (Get-Item -LiteralPath $exe).VersionInfo
    $summary.version = $version.FileVersion
    $pe = [IO.BinaryReader]::new([IO.File]::OpenRead($exe))
    try {
        $pe.BaseStream.Position = 0x3c
        $pe.BaseStream.Position = $pe.ReadInt32() + 4
        $machine = $pe.ReadUInt16()
    } finally { $pe.Dispose() }
    if ($machine -ne 0x8664 -or $version.ProductName -ne 'RamMap' -or $version.FileVersion -notmatch '^1\.6[0-9](\.|$)') { throw 'Expected RAMMap 1.6x x64.' }
    $summary.stage = 'administrator'
    if (!([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run elevated.' }
    $summary.stage = 'eula'
    $key = 'HKCU:\Software\Sysinternals\RAMMap'
    if ((Get-ItemPropertyValue $key EulaAccepted -ErrorAction SilentlyContinue) -ne 1) {
        if (!$AcceptEula) { throw 'Accept the Sysinternals license before running.' }
        if (!(Test-Path $key)) { [void](New-Item $key -Force) }
        [void](New-ItemProperty $key EulaAccepted -PropertyType DWord -Value 1 -Force)
    }
    [void](New-Item $work -ItemType Directory)
    $inputPath = Join-Path $work 'official.rmp'
    $outputPath = Join-Path $work 'exported.rmp'
    $dataReport = Join-Path $work 'counts.json'
    $summary.stage = 'capture'
    Save-Official $inputPath
    $summary.stage = 'roundtrip'
    & dotnet run --no-build --project $PSScriptRoot -- --interop $inputPath $outputPath $dataReport
    $code = $LASTEXITCODE
    $summary.data = Get-Content -LiteralPath $dataReport -Raw | ConvertFrom-Json
    if ($code -ne 0 -or !$summary.data.passed) { throw 'Roundtrip comparison failed.' }
    $summary.stage = 'window'
    Add-Type -AssemblyName System.Drawing
    Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class RamMapWindow {
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out System.Drawing.Rectangle rect);
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
}
'@
    $summary.stage = 'open-original'
    $first = Read-UseCounts $inputPath
    $summary.stage = 'open-export'
    $second = Read-UseCounts $outputPath
    $summary.stage = 'compare-use-counts'
    $summary.sameClientImage = $first -eq $second
    if (!$summary.sameClientImage) { throw 'Official client images differ.' }
    $summary.stage = 'complete'
    $summary.passed = $true
} finally {
    try { if (Test-Path $work) { Remove-Item -LiteralPath $work -Recurse -Force } }
    catch { $summary.passed = $false; $summary.stage = 'cleanup'; throw }
    finally { $summary | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $reportPath -Encoding UTF8 }
}
