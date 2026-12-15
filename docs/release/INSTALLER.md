# Windows installer

For installation and updates, see the [user guide](../GUIDE.md#install-or-update). The [public 1.10.1 installer](https://github.com/arshia-moghari/margin-translator/releases/tag/v1.10.1) was built by the [Windows workflow](https://github.com/arshia-moghari/margin-translator/actions/runs/49574838098). The following instructions are for maintainers.

Use Windows 11 x64, PowerShell 7 x64, .NET SDK 10 and [Inno Setup 7](https://jrsoftware.org/inno-setup/downloads). Version 7.1.1 was used locally. Verify the compiler download [publisher signature](https://jrsoftware.org/inno-setup/downloads/verify) before use. Build unsigned artifacts only from reviewed local inputs in a fresh checkout.

## GitHub Actions

Run **Margin Windows x64 (unsigned)** manually on the reviewed branch. The Windows runner runs synthetic tests and builds the application with the system VC++ prerequisite. It downloads [Inno Setup 7.1.1](https://github.com/jrsoftware/issrc/releases/tag/is-7_1_1) and the [Ollama Windows x64 ZIP](https://github.com/ollama/ollama/releases/tag/v0.34.3) into temporary storage. The [build script](../../tools/build/Build-HostedInstaller.ps1) checks both archive digests and verifies the compiler publisher. The engine is staged from the pinned inventory. Treat every mismatch as a failed build and review changes before updating pins.

The workflow keeps Setup and its checksum for seven days. It has read-only repository access. Publishing and signing are separate manual decisions. Pull requests run the tests and payload checks without packaging the installer.

## Create Setup

The build machine needs the Ollama 0.34.3 Windows x64 runtime. The default source is `%LOCALAPPDATA%\Programs\Ollama`. Pass `-RuntimeDir` for another location containing the same signed files. Stage-Engine.ps1 checks the exact paths, hashes and publisher against the reviewed engine inventory. Only the local server, CPU and Vulkan support files and notices ship. No model weights, user profile, desktop client, CUDA or ROCm package is included. Recheck the license inventory, signatures and model smoke tests before changing versions.

Run `python tools/build/Export-Source.py` with Python 3.10 or later for a local source snapshot. It uses `tools/build/source-files.txt` as the list of approved inputs. Review changes to the list and the actual files before publishing. Private PDF scenarios and test captures stay in the local workspace. Extract the archive in a clean folder before the following commands.

The following path leaves the system Visual C++ runtime outside the installer. It requires no Visual Studio redistributable source for packaging.

```powershell
./tools/build/Publish-Portable.ps1 -UseSystemVcRuntime
./tools/build/Publish-Installer.ps1 -Archive ./dist/Margin-1.10.1-SystemVC-win-x64.zip
```

With a licensed app-local runtime source, the default [portable build](../../README.md#build-and-verification) is also supported. The installer omits the three standalone VC DLLs and the x86 OCR directory in either case. Use `-Compiler` to specify the ISCC.exe path. Supply `-ExpectedSha256` for a previously approved portable checksum. The default compares with the adjacent checksum file for accidental corruption. A matching checksum cannot authenticate an untrusted source.

The script writes `dist/Margin-1.10.1-Setup-win-x64.exe` and its SHA-256 sidecar. It refuses to overwrite an existing release. The evidence folder printed during the build holds the staged files and `payload.csv`. Keep local evidence private.

## Setup behavior

- Fresh installs default to `%LOCALAPPDATA%\Programs\Margin`. Choose another writable, new or empty folder using Browse. The destination appears again before installation. Setup uses the current account without elevation. Updates show the existing path read-only. Uninstall first to relocate the program. Preferences and translation models remain under `%LOCALAPPDATA%\Margin` and keys stay in Windows Credential Manager.
- The x64 OCR engine requires the [Microsoft VC++ v14 x64 runtime](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist). Setup checks for the three runtime files at version 14.43 or newer. It does not install system software or download anything.
- Start menu integration is automatic. The desktop shortcut and immediate launch are optional. No translation starts during installation.
- Close Margin and rerun Setup to update in place. Keep the application ID stable. Check for retired files when introducing new package layouts. Uninstall through Installed apps before returning to an older release. Only installed app files and shortcuts are removed. See the [privacy guide](PRIVACY.md) for removal of stored information.

## Local verification

In a non-elevated disposable Windows profile, run `./verification/installer/Test-Installer.ps1 -Inventory <path-to-payload.csv>`. This maintainer test requires the original internal 1.10.0 installer in `dist`. It is unavailable from public releases. The script refuses to run over existing registration or shortcuts. If you lack the predecessor, record upgrade and rollback as untested.

The test installs and removes the current installer, installs the predecessor, upgrades it, verifies the payload and shortcuts, tests six synthetic profiles using the installed assemblies, then removes it and reinstalls and removes the predecessor. It uses a temporary install path and test delegates for data and credentials. It does not launch a live service or alter existing credentials.

For optional network checks, stage the engine with `tools/build/Stage-Engine.ps1` under `LocalEngine` beside each test binary. Run Translation.Checks with `--download-smoke` to translate a synthetic sentence and Interface.Checks with `--local-model-smoke` for cancel, resume and reopening. Each uses its own profile and downloads about 523 MB. Close test processes before removing test profiles.

For each new release candidate, inspect the wizard and launch the app from the standard installation directory on a separate clean machine. Include tests with missing runtime files, no stored credentials and a subsequent real release. Recheck [licensing](LICENSES.md) and [signing](SIGNING.md).
