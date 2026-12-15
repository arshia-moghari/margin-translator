#Requires -Version 7.2
[CmdletBinding()]
param(
    [string] $Compiler = 'ISCC.exe',
    [string] $Archive,
    [string] $RuntimeDir = "$env:LOCALAPPDATA/Programs/Ollama",
    [string] $ExpectedSha256
)

$ErrorActionPreference = 'Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Use 64-bit PowerShell on Windows.' }
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$version = ([xml](Get-Content "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid version.' }
if (!$Archive) { $Archive = "$root/dist/Margin-$version-Portable-Clean-win-x64.zip" }
$Archive = (Resolve-Path -LiteralPath $Archive).Path
if (!$ExpectedSha256) { $ExpectedSha256 = ((Get-Content -LiteralPath "$Archive.sha256" -Raw) -split '\s+')[0] }
if ($ExpectedSha256 -notmatch '^[a-f0-9]{64}$' -or (Get-FileHash -LiteralPath $Archive).Hash -ne $ExpectedSha256) {
    throw 'Portable archive checksum mismatch.'
}
$name = "Margin-$version-Setup-win-x64.exe"
$out = "$root/dist/$name"
if ((Test-Path $out) -or (Test-Path "$out.sha256")) { throw 'Release exists. Use a fresh checkout.' }

$work = Join-Path $root ('output/installer/' + [guid]::NewGuid().ToString('N').Substring(0,12))
$app = "$work/payload"
New-Item -ItemType Directory -Path $app | Out-Null
Write-Host "Installer evidence: $work"
# Only consume trusted local publish output. Never package a whole user directory.
$zip = [IO.Compression.ZipFile]::OpenRead($Archive)
try {
    foreach ($entry in $zip.Entries) {
        $path = $entry.FullName
        if ($path -in 'msvcp140.dll','vcruntime140.dll','vcruntime140_1.dll' -or $path -like 'x86/*') { continue }
        if ($path -match 'CognitiveServices\.Speech|Azure[-.]Speech|\.\.' -or $path -notmatch (
            '^([A-Za-z0-9_.-]+\.dll|Margin\.(exe|deps\.json|runtimeconfig\.json)|createdump\.exe|' +
            '[a-z]{2}(-[a-z]{2,4})?/[a-z.]+\.resources\.dll|x64/(leptonica-1\.85\.0|tesseract55)\.dll|' +
            'Licenses/[a-z0-9_.-]+\.txt|Lexicon/NOTICE\.txt|Models/(LICENSE|ORIGIN\.txt|(swe|eng)\.traineddata))$')) {
            throw "Unexpected portable entry $path"
        }
        $file = Join-Path $app $path
        [IO.Directory]::CreateDirectory((Split-Path $file)) | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$file,$false)
    }
} finally { $zip.Dispose() }

$graph = Get-Content "$app/Margin.deps.json" -Raw | ConvertFrom-Json -AsHashtable
if (!$graph.libraries.Contains("Margin/$version") -or $graph.libraries.Keys -match 'CognitiveServices\.Speech') {
    throw 'Wrong product version or obsolete dependency.'
}
foreach ($file in 'Margin.exe','Margin.dll','Contracts.dll','Translation.dll','Capture.dll','Voice.dll') {
    $info = (Get-Item "$app/$file").VersionInfo
    if ($info.ProductName -ne 'Margin' -or $info.FileVersion -ne "$version.0") { throw "Invalid $file" }
}
foreach ($file in 'Margin.runtimeconfig.json','x64/tesseract55.dll','x64/leptonica-1.85.0.dll',
    'Models/swe.traineddata','Models/eng.traineddata','Models/LICENSE','Models/ORIGIN.txt',
    'Licenses/NAudio.txt','Licenses/Leptonica.txt','Lexicon/NOTICE.txt') {
    if (!(Test-Path -LiteralPath "$app/$file" -PathType Leaf)) { throw "Missing $file" }
}
Copy-Item "$root/LICENSE" "$app/Licenses/Margin-MIT.txt"
Copy-Item "$root/packaging/licenses/*.txt" "$app/Licenses/"
Copy-Item "$root/packaging/NOTICE.txt" "$app/Licenses/Margin-NOTICE.txt"
Copy-Item "$root/docs/release/PRIVACY.md" "$app/PRIVACY.md"
Copy-Item "$root/packaging/installer/Before.txt" "$app/Getting-started.txt"
& "$PSScriptRoot/Stage-Engine.ps1" -RuntimeDir $RuntimeDir -Destination "$app/LocalEngine"
Get-ChildItem $app -File -Recurse | ForEach-Object {
    [pscustomobject]@{Path=[IO.Path]::GetRelativePath($app,$_.FullName).Replace('\','/'); SHA256=(Get-FileHash $_.FullName).Hash}
} | Sort-Object Path | Export-Csv "$work/payload.csv"
& $Compiler --quiet --no-ide-signtools --no-signing "--output-dir=$work" "--define=Payload=$app" "--define=ReleaseVersion=$version" "$root/packaging/installer/Margin.iss"
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed ($LASTEXITCODE)." }
$setup = Get-Item "$work/$name"
if ($setup.VersionInfo.FileVersionRaw -ne [version]"$version.0" -or $setup.VersionInfo.ProductName.Trim() -ne 'Margin') {
    throw 'Installer version or product mismatch.'
}
$hash = (Get-FileHash $setup.FullName).Hash.ToLowerInvariant()
New-Item -ItemType Directory -Force "$root/dist" | Out-Null
[IO.File]::Move($setup.FullName,$out)
"$hash  $name" | Set-Content -LiteralPath "$out.sha256" -Encoding ascii
Write-Host "$out SHA256 $hash"
