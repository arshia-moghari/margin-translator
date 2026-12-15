#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Inventory,
    [string] $Compiler = 'ISCC.exe',
    [string] $Dotnet = 'dotnet',
    [switch] $Offline
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$version = ([xml](Get-Content "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$setup = "$root/dist/Margin-$version-Setup-win-x64.exe"
$sha = (Get-FileHash $setup).Hash.ToLowerInvariant()
if ((Get-Content "$setup.sha256" -Raw).Trim() -cne "$sha  $([IO.Path]::GetFileName($setup))") { throw 'Checksum mismatch.' }
$entries = Import-Csv -LiteralPath $Inventory
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Margin.Translator.Win64_is1'
$menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Margin.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Margin.lnk'
if ((Test-Path $uninstallKey) -or (Test-Path $menu) -or (Test-Path $desktop)) { throw 'Existing Margin installation or shortcut. Use a clean test account.' }
if ([Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Test from a non-elevated session.'
}
$work = Join-Path $root ('output/installer/test-' + [guid]::NewGuid().ToString('N').Substring(0,12))
$dest = Join-Path $work 'Installed Margin'
$fixture = Join-Path $work 'old'
New-Item $fixture -ItemType Directory | Out-Null
Write-Host "Local evidence: $work"
$sentinel = "$work/account/preferences.json"
New-Item "$work/account" -ItemType Directory | Out-Null
'{"Target":"fr","App":"fixture-only"}' | Set-Content $sentinel
$before = (Get-FileHash $sentinel).Hash

function Invoke-SetupCheck([string]$Path,[string]$Step,[string[]]$Extra = @()) {
    $log = "$work/$Step.log"
    $arguments = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/NOCLOSEAPPLICATIONS',('/LOG="' + $log + '"')) + $Extra
    $p = Start-Process -FilePath $Path -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "$Step failed with exit $($p.ExitCode), see $log" }
    if ((Get-FileHash $sentinel).Hash -ne $before) { throw 'External settings sentinel changed.' }
}
function Assert-MarginInstall([string]$Expected) {
    $reg = Get-ItemProperty $uninstallKey
    if ($reg.InstallLocation.TrimEnd('\') -ne $dest -or $reg.DisplayVersion -ne $Expected) {
        throw 'Unexpected installation path or version.'
    }
    foreach ($link in $menu,$desktop) {
        if (!(Test-Path $link) -or (New-Object -ComObject WScript.Shell).CreateShortcut($link).TargetPath -ne "$dest\Margin.exe") {
            throw 'Unexpected shortcut target.'
        }
    }
    if ($Expected -eq $version) {
        foreach ($entry in $entries) {
            if ((Get-FileHash -LiteralPath (Join-Path $dest $entry.Path)).Hash -ne $entry.SHA256) { throw "Payload mismatch $($entry.Path)" }
        }
        $installed = Get-ChildItem -LiteralPath $dest -Recurse -File -Force |
            Where-Object Name -NotMatch '^unins\d+\.(dat|exe|msg)$'
        if ($installed.Count -ne $entries.Count) { throw 'Unexpected installed files.' }
    }
    Write-Host "PASS per-user registration, shortcuts and expected files for $Expected"
}
function Remove-MarginFixture([string]$Step) {
    if (!(Test-Path $uninstallKey)) { return }
    $reg = Get-ItemProperty $uninstallKey
    $target = Join-Path $dest 'unins000.exe'
    if ($reg.InstallLocation.TrimEnd('\') -ne $dest -or $reg.UninstallString.Trim('"') -ne $target -or
        (Resolve-Path -LiteralPath $target).Path -ne $target -or (Get-Item $dest).LinkType) { throw 'Refusing to uninstall outside the current fixture.' }
    Invoke-SetupCheck $target $Step
    for ($i=0; $i -lt 50 -and (Test-Path $dest); $i++) { Start-Sleep -Milliseconds 100 }
    foreach ($path in $uninstallKey,$menu,$desktop,$dest) {
        if (Test-Path $path) { throw "Uninstall left $path" }
    }
    Write-Host 'PASS uninstall removed the test installation and both shortcuts'
}

$old = "$root/dist/Margin-1.10.0-Setup-win-x64.exe"
if ((Get-FileHash $old).Hash -ne 'a1904d578ddb73730bff62799ac7189ae51c5ebad11b8eee76db528d7efe2104') {
    throw 'Expected the original local 1.10.0 installer.'
}
$installArgs = @(('/DIR="' + $dest + '"'),'/TASKS=desktopicon')
try {
    Invoke-SetupCheck $setup 'fresh' $installArgs
    Assert-MarginInstall $version
    Remove-MarginFixture 'remove-fresh'
    Invoke-SetupCheck $old 'previous' $installArgs
    Assert-MarginInstall '1.10.0'
    Invoke-SetupCheck $setup 'upgrade'
    Assert-MarginInstall $version
    $restore = @()
    if ($Offline) { $restore = @("-p:RestoreSources=$env:NUGET_PACKAGES",'-p:NuGetAudit=false') }
    & $Dotnet build "$root/verification/signpath-v1/PortableSmoke.csproj" --artifacts-path "$work/smoke" -p:PortableDir="$dest" -c Release -m:1 -p:UseSharedCompilation=false @restore
    if ($LASTEXITCODE) { throw 'Profile fixture build failed.' }
    $runner = Get-ChildItem "$work/smoke/bin" -Filter Margin.EndToEnd.dll -Recurse | Select-Object -First 1
    & $Dotnet $runner.FullName
    if ($LASTEXITCODE) { throw 'Installed assembly profile checks failed.' }
    Remove-MarginFixture 'remove-upgrade'
    Invoke-SetupCheck $old 'rollback' $installArgs
    Assert-MarginInstall '1.10.0'
    Remove-MarginFixture 'remove-rollback'
} finally {
    if (Test-Path $uninstallKey) { Remove-MarginFixture 'cleanup' }
}
Write-Host 'PASS clean install, 1.10.0 upgrade, six synthetic profiles, uninstall and predecessor reinstall'
