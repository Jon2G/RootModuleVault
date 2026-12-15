# Pre-M2 spike: acquire one installed module zip (updateJson original or reconstruct) and optionally reinstall.
# Usage: pwsh scripts/spike-pack-module.ps1 [-ModuleId <id>] [-Reinstall]
param(
    [string]$ModuleId,
    [switch]$Reinstall,
    [string]$OutDir = "C:\dev\tmp\rootmodulevault-spike"
)

$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$adb = Get-Command adb -ErrorAction SilentlyContinue
if (-not $adb) { throw "adb not found on PATH" }

$serial = (adb devices | Select-String "`tdevice$" | ForEach-Object { ($_ -split "`t")[0] } | Select-Object -First 1)
if (-not $serial) { throw "No adb device connected" }
Write-Host "Device: $serial"

function Invoke-Root([string]$cmd) {
    $id = adb -s $serial shell id
    if ($id -match "uid=0") {
        adb -s $serial shell $cmd
    } else {
        adb -s $serial shell "su -c '$cmd'"
    }
}

$modules = @(Invoke-Root "ls -1 /data/adb/modules" | Where-Object { $_ -and $_.Trim() -ne "" })
if (-not $ModuleId) {
    $ModuleId = $modules | Select-Object -First 1
}
if (-not $ModuleId) { throw "No modules found under /data/adb/modules" }
Write-Host "Target module: $ModuleId"

$prop = Invoke-Root "cat /data/adb/modules/$ModuleId/module.prop"
$prop | Set-Content -Encoding utf8 (Join-Path $OutDir "$ModuleId.module.prop")
Write-Host $prop

$updateJson = ($prop | Select-String "^updateJson=(.+)$").Matches.Groups[1].Value
$zipOut = Join-Path $OutDir "$ModuleId.zip"
$origin = "reconstructed"

if ($updateJson) {
    Write-Host "updateJson: $updateJson"
    try {
        $json = Invoke-RestMethod -Uri $updateJson -TimeoutSec 60
        if ($json.zipUrl) {
            Write-Host "Downloading $($json.zipUrl)"
            Invoke-WebRequest -Uri $json.zipUrl -OutFile $zipOut
            $origin = "original"
        }
    } catch {
        Write-Warning "updateJson fetch failed: $_ — falling back to reconstruct"
    }
}

if ($origin -eq "reconstructed") {
    $pullDir = Join-Path $OutDir "pull-$ModuleId"
    if (Test-Path $pullDir) { Remove-Item $pullDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $pullDir | Out-Null
    adb -s $serial pull "/data/adb/modules/$ModuleId" $pullDir
    $content = Join-Path $pullDir $ModuleId
    if (-not (Test-Path $content)) { $content = $pullDir }
    if (Test-Path $zipOut) { Remove-Item $zipOut -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($content, $zipOut)
    # Note: state markers may still be inside; Core ModulePackager excludes them.
}

Write-Host "Wrote $zipOut (origin=$origin)"
Get-FileHash $zipOut -Algorithm SHA256 | Format-List

if ($Reinstall) {
    $remote = "/data/local/tmp/rmv_spike_$ModuleId.zip"
    adb -s $serial push $zipOut $remote
    $hasMagisk = (Invoke-Root "command -v magisk") -match "magisk"
    $hasKsud = (Invoke-Root "command -v ksud") -match "ksud"
    $hasApd = (Invoke-Root "command -v apd") -match "apd"
    if ($hasMagisk) {
        Invoke-Root "magisk --install-module $remote"
    } elseif ($hasKsud) {
        Invoke-Root "ksud module install $remote"
    } elseif ($hasApd) {
        Invoke-Root "apd module install $remote"
    } else {
        throw "No magisk/ksud/apd found for reinstall"
    }
    Invoke-Root "rm -f $remote"
    Write-Host "Install submitted. Reboot the device to finalize, then verify the module in the manager UI."
}
