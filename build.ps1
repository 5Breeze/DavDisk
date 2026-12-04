param([switch]$Test, [switch]$UiOnly, [switch]$Preview)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw '.NET Framework 4.x C# compiler was not found.' }
$out = Join-Path $root 'dist'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$refs = @('/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Security.dll','/r:System.Web.Extensions.dll','/r:System.Net.Http.dll')
$wpf = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF'
$refs += @("/r:$wpf\PresentationFramework.dll", "/r:$wpf\PresentationCore.dll", "/r:$wpf\WindowsBase.dll", '/r:System.Xaml.dll')
$asset = Join-Path $root 'assets'
$icon = Join-Path $asset 'DavDisk.ico'
$iconBuilder = Join-Path $out 'IconBuilder.exe'
if (!(Test-Path -LiteralPath $icon) -or !(Test-Path -LiteralPath (Join-Path $asset 'DavDisk-mounted.ico')) -or !(Test-Path -LiteralPath (Join-Path $asset 'DavDisk-unmounted.ico')) -or (Get-Item -LiteralPath (Join-Path $asset 'DavDisk.svg')).LastWriteTimeUtc -gt (Get-Item -LiteralPath $icon).LastWriteTimeUtc -or (Get-Item -LiteralPath (Join-Path $root 'scripts\IconBuilder.cs')).LastWriteTimeUtc -gt (Get-Item -LiteralPath $icon).LastWriteTimeUtc) {
    & $compiler /nologo /optimize+ /target:exe /warn:4 /warnaserror+ "/out:$iconBuilder" @refs (Join-Path $root 'scripts\IconBuilder.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Icon builder compilation failed.' }
    & $iconBuilder (Join-Path $asset 'DavDisk.svg')
    if ($LASTEXITCODE -ne 0) { throw 'Icon rendering failed.' }
}
$resource = @("/resource:$root\src\MainWindow.xaml,DavDisk.MainWindow.xaml", "/resource:$asset\DavDisk.ico,DavDisk.Icon.ico", "/resource:$asset\DavDisk.png,DavDisk.Icon.png", "/win32icon:$icon")
$resource += @("/resource:$asset\DavDisk-mounted.ico,DavDisk.Mounted.ico", "/resource:$asset\DavDisk-unmounted.ico,DavDisk.Unmounted.ico")
$sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' | ForEach-Object FullName)
& $compiler /nologo /optimize+ /target:winexe /platform:x64 /warn:4 /warnaserror+ /utf8output "/win32manifest:$root\src\app.manifest" "/out:$out\DavDisk.exe" @resource @refs @sources
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Copy-Item -LiteralPath (Join-Path $root 'src\DavDisk.exe.config') -Destination $out -Force
Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination $out -Force
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination $out -Force
if (Test-Path -LiteralPath (Join-Path $root 'docs\使用说明.html')) { Copy-Item -LiteralPath (Join-Path $root 'docs\使用说明.html') -Destination $out -Force }
Copy-Item -LiteralPath $icon -Destination $out -Force
if (Test-Path -LiteralPath (Join-Path $root 'VALIDATION.md')) { Copy-Item -LiteralPath (Join-Path $root 'VALIDATION.md') -Destination $out -Force }
if (Test-Path -LiteralPath (Join-Path $root 'tools\rclone.exe')) {
    Copy-Item -LiteralPath (Join-Path $root 'tools\rclone.exe') -Destination $out -Force
    if (Test-Path -LiteralPath (Join-Path $root 'tools\rclone-COPYING.txt')) { Copy-Item -LiteralPath (Join-Path $root 'tools\rclone-COPYING.txt') -Destination $out -Force }
}
Get-Item -LiteralPath (Join-Path $out 'DavDisk.exe') | Select-Object FullName,Length
if ($Preview) {
    $previewDir = Join-Path $root 'test-output'
    New-Item -ItemType Directory -Path $previewDir -Force | Out-Null
    $previewVersion = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $out 'DavDisk.exe')).Version.ToString(3)
    $previewExe = Join-Path $previewDir ("DavDisk.Preview-" + $previewVersion + '.exe')
    & $compiler /nologo /optimize+ /target:winexe /platform:x64 /warn:4 /warnaserror+ /utf8output /main:DavDisk.Preview "/win32manifest:$root\src\app.manifest" "/out:$previewExe" @resource @refs @sources (Join-Path $root 'tests\Preview.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Preview build failed.' }
    Copy-Item -LiteralPath (Join-Path $root 'src\DavDisk.exe.config') -Destination ($previewExe + '.config') -Force
}
if ($Test -or $UiOnly) {
    $tests = Join-Path $root 'test-output'
    New-Item -ItemType Directory -Path $tests -Force | Out-Null
    & $compiler /nologo /optimize+ /target:exe /platform:x64 /warn:4 /warnaserror+ /utf8output /main:DavDisk.Tests "/win32manifest:$root\src\app.manifest" "/out:$tests\DavDisk.Tests.exe" @resource @refs @sources (Join-Path $root 'tests\Tests.cs') (Join-Path $root 'tests\QuotaFixture.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
    Copy-Item -LiteralPath (Join-Path $root 'src\DavDisk.exe.config') -Destination (Join-Path $tests 'DavDisk.Tests.exe.config') -Force
    if ($UiOnly) { & (Join-Path $tests 'DavDisk.Tests.exe') $root --ui-only }
    else { & (Join-Path $tests 'DavDisk.Tests.exe') $root }
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}
