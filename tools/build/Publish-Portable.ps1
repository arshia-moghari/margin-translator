#Requires -Version 7.2
[CmdletBinding()]
param(
    [string] $Dotnet = 'dotnet',
    [string] $VcRuntimeDir,
    [switch] $UseSystemVcRuntime,
    [switch] $Offline
)

$ErrorActionPreference = 'Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Use 64-bit PowerShell on Windows.' }
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$version = ([xml](Get-Content "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$identity = ([xml](Get-Content "$root/packaging/app.manifest" -Raw)).assembly.assemblyIdentity
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $identity.version -ne "$version.0") {
    throw 'Check the release version and app.manifest.'
}
$name = "Margin-$version-Portable-Clean-win-x64.zip"
if ($UseSystemVcRuntime) { $name = "Margin-$version-SystemVC-win-x64.zip" }
$destination = Join-Path $root "dist/$name"
if ((Test-Path $destination) -or (Test-Path "$destination.sha256")) { throw "Preserving existing release $name. Use a fresh checkout." }
$work = Join-Path $root ("output/signpath-v1/package/" + [guid]::NewGuid().ToString('N').Substring(0,12))
$app = "$work/app"
New-Item -ItemType Directory -Path $app | Out-Null
Write-Host "Release evidence: $work"

function Assert-MicrosoftSignature([string] $Path) {
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    # Windows can report the trusted catalog signer instead of the embedded signer.
    $publisher = $signature.SignerCertificate.Subject
    if ($signature.Status -ne 'Valid' -or
        $publisher -notmatch '^CN=Microsoft (Corporation|Windows Software Compatibility Publisher), O=Microsoft Corporation,') {
        throw "Expected a valid Microsoft Corporation signature on $Path"
    }
    return $publisher
}

function Copy-VcRuntime {
    # Never harvest system DLLs or binaries from an old Margin release.
    $source = $VcRuntimeDir
    $cab = $null
    if (!$source) {
        $source = Get-ChildItem "$env:ProgramFiles/Microsoft Visual Studio/*/*/VC/Redist/MSVC/*/x64/Microsoft.VC*.CRT" -Directory -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
    }
    if (!$source) {
        $cab = Get-ChildItem "$env:ProgramData/Package Cache/*v14.*/packages/vcRuntimeMinimum_amd64/cab1.cab" -File -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
        if (!$cab) { throw 'Supply -VcRuntimeDir pointing to the licensed x64 Visual C++ redistributable CRT folder.' }
        Assert-MicrosoftSignature $cab.FullName | Out-Null
        $source = (New-Item -ItemType Directory -Path "$work/crt").FullName
        & "$env:SystemRoot/System32/expand.exe" $cab.FullName '-F:*.dll_amd64' $source | Out-Null
        if ($LASTEXITCODE) { throw 'Could not expand the signed VC runtime cabinet.' }
        Get-FileHash $cab.FullName | Export-Csv "$work/cabinet.csv"
    }
    foreach ($dll in 'msvcp140.dll','vcruntime140.dll','vcruntime140_1.dll') {
        $file = Join-Path $source $dll
        if ($cab) { $file += '_amd64' }
        $target = "$app/$dll"
        [IO.File]::Copy((Resolve-Path -LiteralPath $file).Path, $target)
        $publisher = Assert-MicrosoftSignature $target
        $bytes = [IO.File]::ReadAllBytes($target)
        $machine = [BitConverter]::ToUInt16($bytes, [BitConverter]::ToInt32($bytes, 60) + 4)
        $info = (Get-Item $target).VersionInfo
        if ($machine -ne 0x8664 -or $info.OriginalFilename -ne $dll -or $info.FileMajorPart -ne 14) {
            throw "Unexpected VC runtime binary $dll"
        }
        [pscustomobject]@{File=$dll; Source=$file; Version=$info.FileVersion; Signer=$publisher; SHA256=(Get-FileHash $target).Hash}
    }
}

# Use a unique intermediate directory as well as an empty publish directory.
$restore = @()
if ($Offline) {
    $cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$root/.tools/packages" }
    $restore = @("-p:RestoreSources=$cache","-p:RestorePackagesPath=$cache",'-p:NuGetAudit=false')
}
Push-Location $root
try {
    & $Dotnet publish src/Classic/Classic.csproj -c Release -r win-x64 --self-contained true -m:1 `
        --artifacts-path "$work/build" -o $app -p:DebugType=None -p:DebugSymbols=false -p:UseSharedCompilation=false @restore
    if ($LASTEXITCODE) { throw 'Classic publish failed.' }
} finally { Pop-Location }

$assets = @(Get-ChildItem "$work/build/obj" -Filter project.assets.json -Recurse)
$deps = "$app/Margin.deps.json"
if (!$assets.Count -or (Select-String -LiteralPath ($assets.FullName + @($deps)) -Pattern 'CognitiveServices\.Speech|Azure[-.]Speech' -Quiet)) {
    throw 'Missing restore evidence or unexpected Azure Speech dependency.'
}
$graph = Get-Content $deps -Raw | ConvertFrom-Json -AsHashtable
$graph.libraries.Keys | Sort-Object | Set-Content "$work/dependencies.txt"
$firstParty = 'Margin.exe','Margin.dll','Capture.dll','Contracts.dll','Translation.dll','Voice.dll'
foreach ($file in $firstParty) {
    $info = (Get-Item "$app/$file").VersionInfo
    $assembly = [IO.Path]::GetFileNameWithoutExtension($file)
    if ($info.ProductName -ne 'Margin' -or $info.FileVersion -ne "$version.0" -or
        $info.ProductVersion.Split('+')[0] -ne $version -or !$graph.libraries.Contains("$assembly/$version")) {
        throw "Inconsistent version metadata for $file"
    }
}

# Cross-check MSBuild's file list with the resolved dependency graph. Reject
# arbitrary content, especially extra JSON, screenshots and developer files.
$required = @('Margin.exe','createdump.exe','Margin.deps.json','Margin.runtimeconfig.json',
    'Licenses/NAudio.txt','Models/LICENSE','Models/ORIGIN.txt','Models/eng.traineddata',
    'Models/swe.traineddata','Lexicon/NOTICE.txt','x64/tesseract55.dll','x64/leptonica-1.85.0.dll')
$allowed = @{}
foreach ($relative in $required) { $allowed[$relative] = $true }
foreach ($lib in $graph.targets[$graph.runtimeTarget.name].Values) {
    foreach ($kind in 'runtime','native') {
        foreach ($entry in $lib[$kind].Keys) {
            if ($entry -like '*.dll') { $allowed[[IO.Path]::GetFileName($entry)] = $true }
        }
    }
}
$manifest = @(Get-ChildItem "$work/build/obj/Classic" -Recurse -Filter 'PublishOutputs.*.txt')
if ($manifest.Count -ne 1) { throw 'Expected a single publish manifest.' }
$expected = Get-Content $manifest[0].FullName | ForEach-Object { [IO.Path]::GetRelativePath($app, $_).Replace('\','/') }
$published = Get-ChildItem $app -File -Recurse -Force | ForEach-Object { [IO.Path]::GetRelativePath($app, $_.FullName).Replace('\','/') }
if (Compare-Object $expected $published) { throw 'Published content differs from MSBuild manifest.' }
foreach ($item in $required) { if ($item -notin $published) { throw "Missing $item" } }
foreach ($item in $published) {
    if ($item -match 'CognitiveServices\.Speech|Azure[-.]Speech' -or
        (!$allowed[$item] -and $item -notmatch '^x86/(tesseract55|leptonica-1\.85\.0)\.dll$' -and
         $item -notmatch '^[a-z]{2}(-[a-z]{2,4})?/[a-z.]+\.resources\.dll$')) { throw "Unapproved file $item" }
}

if (!$UseSystemVcRuntime) { Copy-VcRuntime | Export-Csv "$work/vc-runtime.csv" }
Copy-Item "$root/LICENSE" "$app/Licenses/Margin-MIT.txt"
Copy-Item "$root/packaging/licenses/*.txt" "$app/Licenses/"
Copy-Item "$root/packaging/NOTICE.txt" "$app/Licenses/Margin-NOTICE.txt"
Copy-Item "$root/packaging/Leptonica-LICENSE.txt" "$app/Licenses/Leptonica.txt"
$classic = $assets | Where-Object { $_.Directory.Name -eq 'Classic' }
$folders = (Get-Content $classic.FullName -Raw | ConvertFrom-Json -AsHashtable).packageFolders.Keys
foreach ($id in $graph.libraries.Keys) {
    $package = $id -replace '^runtimepack\.', ''
    if ($package -notmatch '^(Microsoft\.NETCore\.App\.Runtime|Microsoft\.WindowsDesktop\.App\.Runtime|Microsoft\.Extensions\.|System\.Numerics\.Tensors)') { continue }
    $folder = $folders | ForEach-Object { Join-Path $_ $package } | Where-Object { Test-Path $_ } | Select-Object -First 1
    $notices = @(Get-ChildItem -LiteralPath $folder -File | Where-Object Name -In 'LICENSE','LICENSE.TXT','THIRD-PARTY-NOTICES.TXT')
    if (!$notices.Count) { throw "Missing license or notice for $id" }
    foreach ($notice in $notices) {
        Copy-Item -LiteralPath $notice.FullName -Destination "$app/Licenses/$($package.Split('/')[0])-$($notice.BaseName).txt"
    }
}

$inventory = foreach ($file in Get-ChildItem $app -File -Recurse -Force) {
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected file link.' }
    $relative = [IO.Path]::GetRelativePath($app, $file.FullName).Replace('\','/')
    if ($relative -in $firstParty -or $file.Extension -in '.json','.txt') {
        $raw = [IO.File]::ReadAllBytes($file.FullName)
        foreach ($encoding in [Text.Encoding]::ASCII,[Text.Encoding]::Unicode) {
            $text = $encoding.GetString($raw)
            if ($text.Contains($root,[StringComparison]::OrdinalIgnoreCase) -or
                $text -match 'sk-(proj|svcacct)-[A-Za-z0-9_-]{20}|AIza[\w-]{35}|-----BEGIN [A-Z ]*PRIVATE KEY-----|[A-Z]:[\\/]Users[\\/]') {
                throw "Possible local path or credential in $relative"
            }
        }
    }
    [pscustomobject]@{Path=$relative; Bytes=$file.Length; SHA256=(Get-FileHash $file.FullName).Hash}
}
$inventory | Sort-Object Path | Export-Csv "$work/inventory.csv"
$archive = "$work/$name"
[IO.Compression.ZipFile]::CreateFromDirectory($app, $archive)
[IO.Compression.ZipFile]::ExtractToDirectory($archive, "$work/unpacked")
$extracted = Get-ChildItem "$work/unpacked" -File -Recurse -Force
if ($extracted.Count -ne $inventory.Count) { throw 'Unexpected archive entry count.' }
foreach ($record in $inventory) {
    if ((Get-FileHash -LiteralPath "$work/unpacked/$($record.Path)").Hash -ne $record.SHA256) {
        throw "Archive check failed on $($record.Path)"
    }
}
$hash = (Get-FileHash $archive).Hash.ToLowerInvariant()
New-Item -ItemType Directory -Force -Path "$root/dist" | Out-Null
[IO.File]::Move($archive, $destination)
"$hash  $name" | Set-Content -LiteralPath "$destination.sha256" -Encoding ascii
Write-Host "Verified $($inventory.Count) files in $name. SHA256 $hash"
