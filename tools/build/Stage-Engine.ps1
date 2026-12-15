param(
    [Parameter(Mandatory)] [string] $RuntimeDir,
    [Parameter(Mandatory)] [string] $Destination
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if (Test-Path -LiteralPath $Destination) { throw 'Use an empty staging location.' }
# Only reviewed Windows x64 runtime files. No user models, GUI, updater or driver packages.
foreach ($file in Import-Csv "$root/packaging/installer/engine-0.34.3.csv") {
    if ($file.Path -notmatch '^(ollama\.exe|lib/ollama/(vulkan/)?[a-z0-9_][a-z0-9_+.-]*)$') { throw 'Unexpected engine path.' }
    $target = Join-Path $Destination $file.Path
    [IO.Directory]::CreateDirectory((Split-Path $target)) | Out-Null
    Copy-Item -LiteralPath (Join-Path $RuntimeDir $file.Path) -Destination $target
    if ((Get-FileHash -LiteralPath $target).Hash -ne $file.SHA256) { throw "Engine hash mismatch for $($file.Path)" }
    if ($file.Path -match '\.(exe|dll)$') {
        $signature = Get-AuthenticodeSignature -LiteralPath $target
        if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notlike 'CN=Ollama Inc.,*') {
            throw "Unexpected engine signature for $($file.Path)"
        }
    }
}
Copy-Item "$root/packaging/ollama-license.txt" "$Destination/LICENSE.txt"
