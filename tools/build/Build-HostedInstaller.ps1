#Requires -Version 7.2
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
if (!$IsWindows -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or !$env:RUNNER_TEMP) {
    throw 'For a local build, use Publish-Installer.ps1 with a verified compiler and engine.'
}
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$work = New-Item -ItemType Directory -Path (Join-Path $env:RUNNER_TEMP ("margin-" + [guid]::NewGuid().ToString('N')))
$version = ([xml](Get-Content "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$ProgressPreference = 'SilentlyContinue'

function Get-VerifiedInput([string]$Uri, [string]$Destination, [string]$Digest) {
    curl.exe --proto '=https' --proto-redir '=https' --fail --location --silent --show-error --retry 3 --output $Destination $Uri
    if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $Destination).Hash -ne $Digest) {
        throw "Download or checksum failure for $Uri"
    }
}

Get-VerifiedInput 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe' "$work/inno.exe" '8a5a6711c3766a6e5fb74f280ba0e3551e719ce94538d901fdbd1f8f9920b3f0'
$signature = Get-AuthenticodeSignature -LiteralPath "$work/inno.exe"
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notlike 'CN=Pyrsys B.V.,*') { throw 'Unexpected compiler publisher.' }
$argsSetup = @('/VERYSILENT','/PORTABLE=1','/CURRENTUSER','/NORESTART','/SUPPRESSMSGBOXES',('/DIR="' + $work.FullName + '\compiler"'))
$p = Start-Process -FilePath "$work/inno.exe" -WindowStyle Hidden -ArgumentList $argsSetup -Wait -PassThru
if ($p.ExitCode -or !(Test-Path "$work/compiler/ISCC.exe")) { throw 'Compiler setup failed.' }

Get-VerifiedInput 'https://github.com/ollama/ollama/releases/download/v0.34.3/ollama-windows-amd64.zip' "$work/engine.zip" '306ce9e81e3491d147f558e60d7a389499f244d10f71859c6e4e899241d1b4ae'
$zip = [IO.Compression.ZipFile]::OpenRead("$work/engine.zip")
try {
    foreach ($row in Import-Csv "$root/packaging/installer/engine-0.34.3.csv") {
        if ($row.Path -notmatch '^(ollama\.exe|lib/ollama/(vulkan/)?[a-z0-9_][a-z0-9_+.-]*)$') { throw 'Invalid engine path.' }
        $entry = $zip.GetEntry($row.Path)
        if (!$entry) { throw "Engine archive missing $($row.Path)" }
        $file = "$work/engine/$($row.Path)"
        [IO.Directory]::CreateDirectory((Split-Path $file)) | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$file,$false)
    }
} finally { $zip.Dispose() }

& "$PSScriptRoot/Publish-Installer.ps1" -Compiler "$work/compiler/ISCC.exe" -Archive "$root/dist/Margin-$version-SystemVC-win-x64.zip" -RuntimeDir "$work/engine"
$file = "$root/dist/Margin-$version-Setup-win-x64.exe"
$digest = (Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant()
if ((Get-Content "$file.sha256" -Raw).Trim() -cne "$digest  $([IO.Path]::GetFileName($file))") { throw 'Setup checksum mismatch.' }
