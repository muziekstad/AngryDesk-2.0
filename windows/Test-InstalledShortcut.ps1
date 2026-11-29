param(
    [Parameter(Mandatory)][ValidateSet('Hoofd', 'Client')][string]$Role,
    [Parameter(Mandatory)][string]$ShortcutName,
    [Parameter(Mandatory)][string]$PreviousInstallerHash
)

$ErrorActionPreference = 'Stop'
$location = Join-Path $env:LOCALAPPDATA "Programs/AngryDesk-$Role"
$exe = Join-Path $location 'AngryDesk.exe'
$icon = Join-Path $location 'AngryDesk.ico'
$desktop = [Environment]::GetFolderPath([Environment+SpecialFolder]::DesktopDirectory)
$shortcut = Join-Path $desktop "$ShortcutName.lnk"
$marker = Join-Path $env:LOCALAPPDATA 'AngryDesk/installer-test-marker'
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $marker) | Out-Null
'Keep app data during update' | Set-Content -LiteralPath $marker

$expectedExe = (Get-FileHash -LiteralPath 'preview/AngryDesk.exe').Hash
$expectedIcon = (Get-FileHash -LiteralPath 'windows/AngryDesk.ico').Hash
$setup = (Resolve-Path "preview/AngryDesk-$Role-Setup-x64.exe").Path
$previous = Join-Path $env:RUNNER_TEMP "AngryDesk-2.2.2-$Role-Setup-x64.exe"
Invoke-WebRequest "https://github.com/muziekstad/AngryDesk-2.0/releases/download/v2.2.2/AngryDesk-2.2.2-$Role-Setup-x64.exe" -OutFile $previous
if ((Get-FileHash -LiteralPath $previous).Hash -ne $PreviousInstallerHash) { throw 'Unexpected previous installer.' }
$shell = New-Object -ComObject WScript.Shell

function Run-Setup([string]$File) {
    $process = Start-Process -FilePath $File -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru
    if (!$process.WaitForExit(60000)) { $process.Kill(); throw "Timed out running $File." }
    if ($process.ExitCode -ne 0) { throw "$File exited with code $($process.ExitCode)." }
}

function Assert-Shortcut {
    if (!(Test-Path -LiteralPath $shortcut -PathType Leaf)) { throw "Missing $shortcut" }
    $link = $shell.CreateShortcut($shortcut)
    if ($link.TargetPath -ne $exe -or $link.Arguments -or $link.WorkingDirectory -ne $location) { throw 'Incorrect shortcut target.' }
    if ($link.IconLocation -notmatch '^(.*),\s*0$' -or $Matches[1].Trim('"') -ne $icon) { throw "Incorrect shortcut icon: $($link.IconLocation)" }
    if ((Get-FileHash -LiteralPath $icon).Hash -ne $expectedIcon) { throw 'Installed gorilla artwork differs from the source icon.' }
    if ((Get-FileHash -LiteralPath $exe).Hash -ne $expectedExe) { throw 'Installed executable differs from the release binary.' }
    if (!(Test-Path -LiteralPath $marker)) { throw 'Installer removed app data.' }
}

function Remove-Installation {
    $uninstaller = Get-ChildItem -LiteralPath $location -Filter 'unins*.exe' | Select-Object -First 1
    if (!$uninstaller) { throw 'Uninstaller not found.' }
    Run-Setup $uninstaller.FullName
    if ((Test-Path -LiteralPath $exe) -or (Test-Path -LiteralPath $shortcut) -or !(Test-Path -LiteralPath $marker)) {
        throw 'Uninstall did not remove the executable and desktop shortcut cleanly or removed user data.'
    }
}

Run-Setup $setup
Assert-Shortcut
Run-Setup $setup
Assert-Shortcut
Remove-Installation
Write-Output "PASS $ShortcutName desktop link, artwork, reinstallation and uninstall"

Run-Setup $previous
if (!(Test-Path -LiteralPath $exe) -or (Test-Path -LiteralPath $shortcut)) { throw 'Unexpected 2.2.2 baseline.' }
Run-Setup $setup
Assert-Shortcut
Remove-Installation
Write-Output "PASS upgrade from 2.2.2 created the $ShortcutName desktop link with the gorilla icon"
