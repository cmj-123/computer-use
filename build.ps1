param([switch]$Test)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$meta = Join-Path $env:WINDIR 'System32\WinMetadata'
$out = Join-Path $root '.build'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$compiler = Join-Path $fx 'csc.exe'
$sources = @(Get-ChildItem (Join-Path $root 'src') -Recurse -Filter '*.cs' | ForEach-Object FullName)
$references = @(
  'System.Net.Http.dll','System.Web.Extensions.dll','System.Drawing.dll','System.Windows.Forms.dll',
  'System.Runtime.WindowsRuntime.dll','System.Runtime.InteropServices.WindowsRuntime.dll',
  'System.Runtime.dll','WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll','System.Xaml.dll','System.Speech.dll'
) | ForEach-Object { '/reference:' + $_ }
$references += '/lib:' + (Join-Path $fx 'WPF')
$winrt = @()
$common = @('/nologo','/utf8output','/codepage:65001','/langversion:5','/platform:x64','/optimize+','/warn:4','/warnaserror+',
  ('/resource:' + (Join-Path $root 'src\UI\Shell.xaml') + ',Shell.xaml'))
if ($Test) {
  $tests = @(Get-ChildItem (Join-Path $root 'tests') -Recurse -Filter '*.cs' | ForEach-Object FullName)
  $outArg = "/out:$out\Tests.exe"
  $inputs = @($common) + @($references) + @($winrt) + @('/target:exe','/main:ComputerUse.Tests.Runner',$outArg) + @($sources) + $tests
} else {
  $outArg = "/out:$out\ComputerUse.exe"
  $inputs = @($common) + @($references) + @($winrt) + @('/target:winexe','/main:ComputerUse.Program',$outArg) + $sources
}
& $compiler @inputs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
