param([string]$Name = 'Computer Use')
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Name) -or $Name -match '[\\/:*?"<>|]') { throw 'Invalid shortcut name' }
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $root '.build\ComputerUse.exe'
if (-not (Test-Path $exe)) {
    & (Join-Path $root 'build.cmd')
}
$desktop = [Environment]::GetFolderPath('Desktop')
$shortcutPath = Join-Path $desktop ($Name + '.lnk')
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $exe
$shortcut.WorkingDirectory = $root
$shortcut.IconLocation = $exe + ',0'
$shortcut.Description = 'Computer Use 桌面智能助手'
$shortcut.Save()
Write-Output $shortcutPath
