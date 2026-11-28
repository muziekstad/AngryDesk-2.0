param([Parameter(Mandatory)][string]$Directory)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Directory).Path
$files = @(Get-ChildItem -LiteralPath $root -File -Recurse |
    Where-Object { $_.Extension -in '.exe', '.dll', '.msi' })
if ($files.Count -eq 0) { throw 'No Windows binaries to scan.' }
$before = @($files | Get-FileHash -Algorithm SHA256)
Update-MpSignature
$defender = Get-MpComputerStatus
if (!$defender.AMServiceEnabled -or !$defender.AntivirusEnabled -or
    $defender.AMRunningMode -ne 'Normal' -or $defender.AntivirusSignatureAge -gt 1) {
    throw 'Active Microsoft Defender and current definitions are required.'
}

$platform = Get-ChildItem "$env:ProgramData/Microsoft/Windows Defender/Platform" -Directory |
    Sort-Object Name -Descending | Select-Object -First 1
if (!$platform) { throw 'Defender platform not found.' }
$scanner = Join-Path $platform.FullName 'MpCmdRun.exe'
& $scanner -Scan -ScanType 3 -File $root -DisableRemediation
if ($LASTEXITCODE -ne 0) { throw "Defender reported a failed scan or detection ($LASTEXITCODE)." }

$after = @($files | Get-FileHash -Algorithm SHA256)
if (Compare-Object $before $after -Property Path,Hash) {
    throw 'Build files changed during the scan.'
}

"Defender definitions: $($defender.AntivirusSignatureVersion)" | Add-Content $env:GITHUB_STEP_SUMMARY
$hashLines = $after | ForEach-Object { "$($_.Hash.ToLowerInvariant())  $(Split-Path -Leaf $_.Path)" }
$hashLines | Write-Output
$hashLines | Add-Content $env:GITHUB_STEP_SUMMARY
