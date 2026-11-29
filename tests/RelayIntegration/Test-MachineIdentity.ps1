param([Parameter(Mandatory)][string]$BuildDirectory)
$ErrorActionPreference = 'Stop'
$id = [guid]::NewGuid().ToString('N').Substring(0, 9)
$public = Join-Path $env:PUBLIC "angrydesk-id-test-$id"
$shared = Join-Path $env:ProgramData "angrydesk-id-test-$id"
$accounts = @()
try {
    $null = New-Item $public -ItemType Directory
    Copy-Item (Join-Path $BuildDirectory '*') $public -Recurse
    $dll = Join-Path $public 'AngryDesk.RelayIntegration.dll'
    $dotnet = (Get-Command dotnet.exe).Source
    $users = (Get-LocalGroup -SID 'S-1-5-32-545').Name
    Start-Service seclogon
    $results = foreach ($suffix in @('a','b')) {
        $user = "adtest$id$suffix"
        $secret = ConvertTo-SecureString ('T1!' + [guid]::NewGuid().ToString('N')) -AsPlainText -Force
        $account = New-LocalUser $user -Password $secret
        $accounts += $user
        if ($account.SID.Value -notin (Get-LocalGroupMember $users).SID.Value) {
            Add-LocalGroupMember $users -Member $account
        }
        $output = Join-Path $public "$suffix.txt"
        $null = New-Item $output -ItemType File
        & icacls $output /grant ("*{0}:M" -f $account.SID.Value) | Out-Null
        if ($LASTEXITCODE) { throw 'Could not grant write access to test output.' }
        $credential = [pscredential]::new("$env:COMPUTERNAME\$user", $secret)
        $child = Start-Process $dotnet -Credential $credential -LoadUserProfile -WorkingDirectory $public -PassThru -ArgumentList @(
            ('"{0}"' -f $dll), '--machine-id', ('"{0}"' -f $shared), ('"{0}"' -f $output))
        if (!$child.WaitForExit(30000)) { $child.Kill(); throw 'Machine-ID process timed out.' }
        $value = [IO.File]::ReadAllText($output).Trim()
        if ($child.ExitCode -ne 0 -or [guid]::Parse($value) -eq [guid]::Empty) { throw 'Invalid machine ID.' }
        $value
    }
    if ($results.Count -ne 2 -or $results[0] -ne $results[1]) { throw 'IDs differ across accounts.' }
    Write-Output 'PASS two distinct standard Windows accounts read the same machine ID in ProgramData'
} finally {
    foreach ($name in $accounts) { Remove-LocalUser -Name $name }
    foreach ($dir in @($public, $shared)) { if (Test-Path $dir) { Remove-Item -LiteralPath $dir -Recurse -Force } }
}
