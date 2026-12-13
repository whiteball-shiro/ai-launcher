# Windows PowerShell 5.1+; run locally in an interactive, non-admin desktop session.
# This checks the real WPF entry point in demo mode, not the user's application collection.
[CmdletBinding()]
param([string] $Exe)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'This smoke check requires Windows.' }
if (-not [Environment]::UserInteractive) { throw 'An interactive Windows desktop is required.' }
if (-not $Exe) {
    $portable = Join-Path $PSScriptRoot 'AILauncher.exe'
    $built = Join-Path $PSScriptRoot '..\bin\Release\AILauncher.exe'
    if (Test-Path -LiteralPath $portable -PathType Leaf) { $Exe = $portable }
    else { $Exe = $built }
}
$binary = (Resolve-Path -LiteralPath $Exe).ProviderPath
$folder = Join-Path ([IO.Path]::GetTempPath()) ('Halo-Smoke-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($folder)
$png = Join-Path $folder 'workbench-native-demo.png'
$arguments = '--demo --screenshot "{0}"' -f $png
$proc = Start-Process -FilePath $binary -WorkingDirectory (Split-Path -Path $binary -Parent) -ArgumentList $arguments -PassThru
try {
    if (-not $proc.WaitForExit(30000)) {
        throw 'Screenshot timed out. Look for a dialog in the demo window; no process was terminated.'
    }
    if ($proc.ExitCode -ne 0) { throw "Demo exited with code $($proc.ExitCode)." }
} finally {
    $proc.Dispose()
}
if (-not (Test-Path -LiteralPath $png -PathType Leaf)) { throw 'No PNG was produced.' }
Add-Type -AssemblyName System.Drawing
$image = [Drawing.Bitmap]::FromFile($png)
try {
    if ($image.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid) { throw 'Output is not PNG.' }
    if ($image.Width -lt 850 -or $image.Height -lt 550) { throw 'Screenshot has unexpected dimensions.' }
    $colors = @{}
    for ($x = 5; $x -lt $image.Width; $x += 13) {
        for ($y = 5; $y -lt $image.Height; $y += 13) {
            $pixel = $image.GetPixel($x, $y)
            if ($pixel.A -gt 0) { $colors[$pixel.ToArgb()] = $true }
        }
    }
    if ($colors.Count -lt 30) { throw 'Screenshot appears blank or incomplete.' }
    Write-Output ("PASS: Native WPF demo rendered {0}x{1}; sampled {2} colors." -f $image.Width,$image.Height,$colors.Count)
} finally {
    $image.Dispose()
}
Write-Output ('Executable SHA-256: ' + (Get-FileHash -Algorithm SHA256 -LiteralPath $binary).Hash)
Write-Output ('Native demo PNG: ' + $png)
Write-Output 'Only demo startup and rendering were tested. Verify real applications and mixed-DPI placement separately.'
