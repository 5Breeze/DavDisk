param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if (!$SkipBuild) { & (Join-Path $root 'build.ps1'); if (!$?) { throw 'Build failed.' } }
$release = Join-Path $root 'release'
New-Item -ItemType Directory -Path $release -Force | Out-Null
$common = @('DavDisk.exe','DavDisk.exe.config','DavDisk.ico','README.md','LICENSE','VALIDATION.md','使用说明.html') | ForEach-Object { Join-Path $root "dist\$_" }
foreach ($path in $common) { if (!(Test-Path -LiteralPath $path)) { throw "Missing release file: $path" } }
Compress-Archive -LiteralPath $common -DestinationPath (Join-Path $release 'DavDisk-1.2.0-win-x64-lite.zip') -CompressionLevel Optimal -Force
$rclone = Join-Path $root 'dist\rclone.exe'
if (Test-Path -LiteralPath $rclone) {
    $copying = Join-Path $root 'dist\rclone-COPYING.txt'
    if (!(Test-Path -LiteralPath $copying)) { throw 'rclone license must accompany the backend.' }
    Compress-Archive -LiteralPath ($common + @($rclone, $copying)) -DestinationPath (Join-Path $release 'DavDisk-1.2.0-win-x64-with-rclone.zip') -CompressionLevel Optimal -Force
}
$artwork = @('DavDisk.svg','DavDisk.ico','DavDisk.png','DavDisk-mounted.ico','DavDisk-mounted.png','DavDisk-unmounted.ico','DavDisk-unmounted.png','README.md') | ForEach-Object { Join-Path $root "assets\$_" }
Compress-Archive -LiteralPath ($artwork + @(Join-Path $root 'LICENSE')) -DestinationPath (Join-Path $release 'DavDisk-1.2.0-icon-assets.zip') -CompressionLevel Optimal -Force
Get-ChildItem -LiteralPath $release -Filter '*.zip' | ForEach-Object { [PSCustomObject]@{ Name = $_.Name; Bytes = $_.Length; SHA256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash } } | Format-Table -AutoSize
