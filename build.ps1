param([switch]$Test, [switch]$LiveTest)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$meta = Join-Path $env:WINDIR 'System32\WinMetadata'
$out = Join-Path $root '.build'
if ($LiveTest) { $out = Join-Path $out 'live' }
if ($Test -and $LiveTest) { throw 'Choose either -Test or -LiveTest.' }
New-Item -ItemType Directory -Force -Path $out | Out-Null
$compiler = Join-Path $fx 'csc.exe'
$sources = @(Get-ChildItem (Join-Path $root 'src') -Recurse -Filter '*.cs' | ForEach-Object FullName)
$references = @(
  'Microsoft.CSharp.dll',
  'System.Net.Http.dll','System.Security.dll','System.Web.Extensions.dll','System.Drawing.dll','System.Windows.Forms.dll',
  'System.Runtime.WindowsRuntime.dll','System.Runtime.InteropServices.WindowsRuntime.dll',
  'System.Runtime.dll','WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll','System.Xaml.dll','System.Speech.dll'
) | ForEach-Object { '/reference:' + $_ }
$references += '/lib:' + (Join-Path $fx 'WPF')
# Build the interop declarations from this machine's Windows DLL. /link
# embeds the few used interfaces into the EXE. No redistributable is needed.
$importer = Join-Path $out 'BuildUia.exe'
$uia = Join-Path $out 'NativeUia.dll'
$importSource = Join-Path $root 'tools\BuildUia.cs'
if (!(Test-Path -LiteralPath $uia) -or
    ((Get-Item $uia).LastWriteTimeUtc -lt (Get-Item $importSource).LastWriteTimeUtc) -or
    ((Get-Item $uia).LastWriteTimeUtc -lt (Get-Item "$env:WINDIR\System32\UIAutomationCore.dll").LastWriteTimeUtc)) {
  & $compiler /nologo /platform:x64 /optimize+ "/out:$importer" $importSource
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  & $importer $uia
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
$references += '/link:' + $uia
$winrt = @('Foundation','Globalization','Graphics','Media','Storage') | ForEach-Object { Join-Path $meta ("Windows." + $_ + ".winmd") }
if (@($winrt | Where-Object { !(Test-Path -LiteralPath $_) }).Count -eq 0) {
  $references += '/define:SYSTEM_OCR'
  $references += @($winrt | ForEach-Object { '/reference:' + $_ })
}
$common = @('/nologo','/utf8output','/codepage:65001','/langversion:5','/platform:x64','/optimize+','/warn:4','/warnaserror+',
  ('/win32manifest:' + (Join-Path $root 'src\app.manifest')),
  ('/resource:' + (Join-Path $root 'src\UI\Dialog.xaml') + ',Dialog.xaml'),
  ('/resource:' + (Join-Path $root 'src\UI\Menu.xaml') + ',Menu.xaml'),
  ('/resource:' + (Join-Path $root 'src\UI\Shell.xaml') + ',Shell.xaml'),
  ('/resource:' + (Join-Path $root 'src\UI\Glass.xaml') + ',Glass.xaml'))
if ($LiveTest) {
  $live = @(Get-ChildItem (Join-Path $root 'tests\live') -Filter '*.cs' | ForEach-Object FullName)
  $inputs = @($common) + @($references) + @('/target:exe','/main:ComputerUse.LiveProbe',"/out:$out\ComputerUse.exe") + $sources + $live
} elseif ($Test) {
  $tests = @(Get-ChildItem (Join-Path $root 'tests') -Filter '*.cs' | ForEach-Object FullName)
  $outArg = "/out:$out\Tests.exe"
  $inputs = @($common) + @($references) + @('/target:exe','/main:ComputerUse.Tests.Runner',$outArg) + @($sources) + $tests
} else {
  # Compile before touching the executable used by the desktop shortcut.
  $staging = Join-Path $out 'staging'
  New-Item -ItemType Directory -Force -Path $staging | Out-Null
  $outArg = "/out:$staging\ComputerUse.exe"
  $inputs = @($common) + @($references) + @('/target:winexe','/main:ComputerUse.Program',$outArg) + $sources
}
& $compiler @inputs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if (!$Test -and !$LiveTest) {
  $binary = Join-Path $out 'ComputerUse.exe'
  $next = Join-Path $staging 'ComputerUse.exe'
  if (Test-Path -LiteralPath $binary) {
    $previous = Join-Path $out ('ComputerUse.previous-' + [Guid]::NewGuid().ToString('N') + '.exe')
    [IO.File]::Move($binary, $previous)
    try { [IO.File]::Move($next, $binary) }
    catch {
      if (!(Test-Path -LiteralPath $binary)) { [IO.File]::Move($previous, $binary) }
      throw
    }
    try { [IO.File]::Delete($previous) }
    catch [IO.IOException] { Write-Host "Existing process retained at $previous. Restart the assistant to use this build." }
    catch [UnauthorizedAccessException] { Write-Host "Previous build retained at $previous." }
  } else { [IO.File]::Move($next, $binary) }
}
