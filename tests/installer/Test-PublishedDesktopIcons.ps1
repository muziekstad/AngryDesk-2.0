param([ValidateSet('Hoofd-first','Client-first')][string]$Order)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing.Common
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class DesktopIconProbe {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    public struct FileInfo {
        public IntPtr Icon;
        public int ImageIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)] public string FileType;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    public static extern IntPtr SHGetFileInfo(string path, uint attributes, out FileInfo info, uint size, uint flags);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr handle);
}
'@

function Get-ShellBitmap([string]$Path) {
    $info = New-Object DesktopIconProbe+FileInfo
    $size = [Runtime.InteropServices.Marshal]::SizeOf($info)
    $result = [DesktopIconProbe]::SHGetFileInfo($Path, 0, [ref]$info, $size, 0x100)
    if ($result -eq [IntPtr]::Zero -or $info.Icon -eq [IntPtr]::Zero) { throw "No shell icon for $Path" }
    try {
        $icon = [Drawing.Icon]::FromHandle($info.Icon)
        try { return $icon.ToBitmap() } finally { $icon.Dispose() }
    }
    finally { [DesktopIconProbe]::DestroyIcon($info.Icon) | Out-Null }
}

function Run-Installer([string]$Path) {
    $p = Start-Process -FilePath $Path -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru
    if (!$p.WaitForExit(60000)) { $p.Kill(); throw "Installer timed out: $Path" }
    if ($p.ExitCode -ne 0) { throw "Installer failed: $($p.ExitCode)" }
}

$reference = (Resolve-Path 'windows/AngryDesk.ico').Path
$desktop = [Environment]::GetFolderPath('DesktopDirectory')
$shell = New-Object -ComObject WScript.Shell
$roles = if ($Order -eq 'Hoofd-first') { @('Hoofd', 'Client') } else { @('Client', 'Hoofd') }
$hashes = @{Hoofd='6d4a74b82d247c8a4435781c9d3fe69c07dadc19e807302a29147bc005285341';Client='8a346a4a38e290b462dfed927509489e225b67faf11c04e0bcef9582fe8bc0c9'}

function Assert-DesktopIcon([string]$Role) {
    $name = if ($Role -eq 'Client') { 'AngryDesk Cliënt' } else { 'AngryDesk Hoofd' }
    $path = Join-Path $desktop "$name.lnk"
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing desktop link: $path" }
    $folder = Join-Path $env:LOCALAPPDATA "Programs/AngryDesk-$Role"
    $exe = Join-Path $folder 'AngryDesk.exe'
    $link = $shell.CreateShortcut($path)
    if ($link.TargetPath -ne $exe -or !(Test-Path -LiteralPath $exe)) { throw "Wrong target: $($link.TargetPath)" }
    $bmp = Get-ShellBitmap $path
    $art = Get-ShellBitmap $reference
    try {
        if ($bmp.Size -ne $art.Size) { throw "Unexpected icon dimensions $($bmp.Size) / $($art.Size)" }
        $diff = 0; $count = 0; $red = 0
        for ($y=0; $y -lt $bmp.Height; $y++) {
            for ($x=0; $x -lt $bmp.Width; $x++) {
                # Windows may add the link arrow in the lower left corner.
                if ($x -lt $bmp.Width/2 -and $y -ge $bmp.Height/2) { continue }
                $expected = $art.GetPixel($x,$y)
                $actual = $bmp.GetPixel($x,$y)
                if ($expected.R -gt 140 -and $expected.G -lt 90 -and $expected.B -lt 90) { $red++ }
                if ($actual.ToArgb() -ne $expected.ToArgb()) { $diff++ }
                $count++
            }
        }
        if ($red -lt 8) { throw 'Reference shell image has no recognizable red artwork.' }
        if ($diff -gt $count * 0.03) { throw "Incorrect displayed icon for ${name}: $diff of $count pixels differ" }
        Write-Output "PASS $name exists on the current desktop, points to its own executable, and shows the gorilla ($diff/$count pixels differ)."
    } finally { $bmp.Dispose(); $art.Dispose() }
}

foreach ($role in $roles) {
    $name = "AngryDesk-2.2.3-$role-Setup-x64.exe"
    $setup = Join-Path $env:RUNNER_TEMP $name
    Invoke-WebRequest "https://github.com/muziekstad/AngryDesk-2.0/releases/download/v2.2.3/$name" -OutFile $setup
    if ((Get-FileHash $setup).Hash -ne $hashes[$role]) { throw 'Unexpected release file.' }
    Run-Installer $setup
    Assert-DesktopIcon $role
}
foreach ($role in $roles) { Assert-DesktopIcon $role }
$first = Join-Path $env:LOCALAPPDATA "Programs/AngryDesk-$($roles[0])"
Run-Installer (Get-ChildItem -Path $first -Filter unins*.exe | Select-Object -First 1).FullName
Assert-DesktopIcon $roles[1]
