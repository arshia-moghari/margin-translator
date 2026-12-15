# Release verification

## Published build

[Margin 1.10.1](https://github.com/arshia-moghari/margin-translator/releases/tag/v1.10.1) was released on 15 December 2026 for Windows 11 x64. The release assets are the **unsigned installer** and its SHA-256 file. GitHub also generates source archives. The portable ZIP is a separate build output.

| Evidence | Record |
| --- | --- |
| Release source | [065ce0a](https://github.com/arshia-moghari/margin-translator/commit/065ce0aea353fbdd35ecc1e7823c5ddb798f5a01) |
| Hosted checks | [Passing Windows run](https://github.com/arshia-moghari/margin-translator/actions/runs/49574838098) with synthetic translation, OCR, replay, payload checks and installer build |
| Installer | `Margin-1.10.1-Setup-win-x64.exe` |
| SHA-256 | `b900387b86ba95251dda215f70739188e08907ce7342edc4a293b544bef1f180` |

The hosted checks do not measure paid service quality or certify installation on every PC. See [installer verification](INSTALLER.md#local-verification) for the separate interactive and upgrade checks.

## Checklist for the next release

Repeat the following checks with the candidate version and record the results separately for each distribution format. The filenames below use 1.10.1 as an example.

## Rebuild and inspect locally

- [ ] Follow the [component review](COMPONENT-REVIEW.md#repeat-for-a-new-release) and check the [signing boundary](SIGNING.md#artifact-boundary). Verify numeric and textual product versions independently.
- [ ] Start with a clean copy of reviewed inputs. Follow [Build and verification](../../README.md#build-and-verification). The portable entry point is `src/Classic/Classic.csproj`. Keep historical MSIX scripts, certificates and previous exports out of this build.
- [ ] Use PowerShell 7 x64, the .NET 10 SDK selected by `global.json`, NuGet packages and a verified x64 Visual C++ redistributable source. Run `pwsh -NoProfile -File tools/build/Publish-Portable.ps1`. The script can locate an installed Visual Studio redistributable or cached Microsoft runtime. Supply `-VcRuntimeDir` for a specific redistributable directory and `-Dotnet` for a specific SDK executable. Use `-Offline` only with the required packages cached. Preserve previous outputs and use a fresh working copy for a repeat build.
- [ ] Inspect `dist/Margin-1.10.1-Portable-Clean-win-x64.zip` and compare its SHA-256 with the adjacent `.zip.sha256` file. Record tool versions, dependency graph, file inventory, hashes and runtime provenance. Compare a second build's contents and investigate differences.
- [ ] Check the six [first-party binaries](SIGNING.md) for product name Margin and consistent release version metadata. Check the manifest version against `Directory.Build.props`. Confirm English and Swedish OCR data, glossary notice, required runtime files and [third-party licenses](LICENSES.md). Reject any Azure Speech SDK dependency, binary, asset or Speech-only notice in restore results, runtime manifests or the ZIP.
- [ ] Extract the ZIP to an empty folder on Windows 11 x64. Launch `Margin.exe` under an isolated test account. Check first run, both OCR languages, no automatic caption connection, missing keys, supported and unsupported legacy targets, unchanged screen settings and rollback using synthetic preferences.

## Interactive verification

Use an isolated Windows desktop with playback available. The checks can move the pointer, capture screen contents, play audio and write local evidence. Close personal windows and keep credentials out of the test account. Supply a short synthetic PCM WAV with audible signal at `.\fixture.wav` for the final command. Run checks individually from the project root.

```powershell
dotnet run --project tests/Capture/Capture.Checks.csproj -- --window
dotnet run --project verification/v1/Verify.csproj -c Release -- --suite
dotnet run --project verification/v1/Verify.csproj -c Release -- --settings-hover
dotnet run --project verification/v1/Verify.csproj -c Release -- --session-preferences
dotnet run --project verification/v1/Verify.csproj -c Release -- --voice-modes .\fixture.wav
```

- [ ] Verify keyboard navigation, contrast, playback app search, audio isolation, transcript and subtitle modes, stop, resume and clear. Check screen translation including Azure Translator with fixtures, and independent operation of both sessions.
- [ ] Record passes, failures and blocked tests separately. Keep fixture timings distinct from live provider performance. Live service quality, entitlement, latency and cost require separate evaluation.
- [ ] Check the Setup engine files against the pinned inventory. With no external server, verify a fresh on-device download, cancel and resume, restart, offline translation and switching models. Check all three options on supported hardware. Confirm the installer and source archive contain no translation model weights or engine profile.

## Before publishing each release

1. **Rights and privacy.** Retain the approved MIT license for Margin code. Review [third-party obligations](LICENSES.md) and the [privacy guide](PRIVACY.md). Confirm the origin of artwork and fixtures.
2. **Source review.** Export only reviewed project files, build inputs, tests, documentation, notices and workflow definitions. Check each file and any history to be published independently of `.gitignore`. Exclude personal samples, PDFs, captured media, logs, verification output, settings, API keys, certificates, developer state, local tools and generated packages. Scan the source export and ZIP separately for secrets and private paths. Rebuild from the sanitized export.
3. **Installer work.** Follow the [installer guide](INSTALLER.md). Repeat installation, upgrade, rollback and uninstall on a clean Windows profile. Confirm the standard directory, prerequisite handling, UI, launch and credential isolation. Preserve preferences and keys.
4. **Repository and CI.** Confirm the repository owner, roles and multi-factor authentication. Review the exact source tag, release files and publication approval. Review pinned actions and permissions in `.github/workflows/margin-windows.yml`. Verify a clean hosted build, inspect artifacts and compare with local evidence. Keep signing and publication separate from this build.
5. **Public history and signing.** Document functionality, limitations, installation, removal, checksums and signing status on release pages. Release each approved format and establish a verifiable maintenance history. Follow the [Code signing policy](SIGNING.md) before applying or introducing any signing step.
