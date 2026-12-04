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
$guideName = 'DavDisk-1.2.0-guide-zh-CN.html'
Copy-Item -LiteralPath (Join-Path $root 'docs\使用说明.html') -Destination (Join-Path $release $guideName) -Force
$assetNames = @('DavDisk-1.2.0-win-x64-lite.zip', 'DavDisk-1.2.0-icon-assets.zip', $guideName)
if (Test-Path -LiteralPath $rclone) { $assetNames += 'DavDisk-1.2.0-win-x64-with-rclone.zip' }
$checksums = foreach ($assetName in $assetNames) {
    $hash = (Get-FileHash -LiteralPath (Join-Path $release $assetName) -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $assetName"
}
[IO.File]::WriteAllLines((Join-Path $release 'SHA256SUMS.txt'), [string[]]$checksums, [Text.UTF8Encoding]::new($false))
Get-ChildItem -LiteralPath $release -Filter '*.zip' | ForEach-Object { [PSCustomObject]@{ Name = $_.Name; Bytes = $_.Length; SHA256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash } } | Format-Table -AutoSize
