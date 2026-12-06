<#
.SYNOPSIS
    Verifies or helps stage external CLI tools (exiftool, ffmpeg, qpdf) into ZeroTag's tools/ directory on Windows.
.DESCRIPTION
    Manual developer/user helper script. ZeroTag never executes this script at runtime and makes zero network requests.
#>
[CmdletBinding()]
param(
    [switch]$VerifyOnly,
    [string]$ExifToolZip,
    [string]$FfmpegZip,
    [string]$QpdfZip
)

$ErrorActionPreference = "Stop"
$ToolsDir = Split-Path -Parent $MyInvocation.MyCommand.Path

function Test-ToolBinary {
    param([string]$Name, [string[]]$CandidateSubPaths)
    foreach ($sub in $CandidateSubPaths) {
        $full = Join-Path $ToolsDir $sub
        if (Test-Path $full) {
            Write-Host "[OK]   $Name -> $full" -ForegroundColor Green
            return $true
        }
    }
    $onPath = Get-Command $Name -ErrorAction SilentlyContinue
    if ($onPath) {
        Write-Host "[PATH] $Name -> $($onPath.Source)" -ForegroundColor Yellow
        return $true
    }
    Write-Host "[MISS] $Name not found in tools/ or PATH" -ForegroundColor Red
    return $false
}

if (-not $VerifyOnly) {
    if ($ExifToolZip -and (Test-Path $ExifToolZip)) {
        $dest = Join-Path $ToolsDir "exiftool"
        Expand-Archive -Path $ExifToolZip -DestinationPath $dest -Force
        $kExe = Get-ChildItem -Path $dest -Filter "exiftool(-k).exe" -Recurse | Select-Object -First 1
        if ($kExe) {
            Rename-Item -Path $kExe.FullName -NewName "exiftool.exe" -Force
        }
    }
    if ($FfmpegZip -and (Test-Path $FfmpegZip)) {
        Expand-Archive -Path $FfmpegZip -DestinationPath (Join-Path $ToolsDir "ffmpeg") -Force
    }
    if ($QpdfZip -and (Test-Path $QpdfZip)) {
        Expand-Archive -Path $QpdfZip -DestinationPath (Join-Path $ToolsDir "qpdf") -Force
    }
}

Write-Host "Checking ZeroTag external CLI dependencies under $ToolsDir..."
$ok1 = Test-ToolBinary -Name "exiftool" -CandidateSubPaths @("exiftool.exe", "exiftool\exiftool.exe", "exiftool\exiftool(-k).exe")
$ok2 = Test-ToolBinary -Name "ffmpeg"   -CandidateSubPaths @("ffmpeg.exe", "ffmpeg\ffmpeg.exe", "ffmpeg\bin\ffmpeg.exe")
$ok3 = Test-ToolBinary -Name "qpdf"     -CandidateSubPaths @("qpdf.exe", "qpdf\qpdf.exe", "qpdf\bin\qpdf.exe")

if (-not ($ok1 -and $ok2 -and $ok3)) {
    Write-Host "`nSee tools/README.md for download instructions for any missing tools." -ForegroundColor Cyan
}
