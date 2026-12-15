# Contributing to Margin

Margin translates screen text and captions playback audio on Windows 11 x64. Start with the [user guide](docs/GUIDE.md) to see how each session works.

Please follow the [code of conduct](CODE_OF_CONDUCT.md). The [accessibility guide](ACCESSIBILITY.md) describes the keyboard controls and how to report barriers.

## Report a problem or suggest a change

- Search [open issues](https://github.com/arshia-moghari/margin-translator/issues) first. Use the [bug form](https://github.com/arshia-moghari/margin-translator/issues/new?template=bug_report.yml) for reproducible problems or the [feature form](https://github.com/arshia-moghari/margin-translator/issues/new?template=feature_request.yml) to describe a use case.
- Use invented examples. A short source sentence and the expected translation are more useful than a private document. Omit API keys, personal paths, meeting content, logs with credentials and screenshots of other people.
- Follow the [security policy](SECURITY.md) for possible vulnerabilities or data exposure.

## Build and test

Fork the repository, create a branch from `main` and run the following from the project root on Windows 11 x64. Use PowerShell 7 x64, the .NET 10 SDK selected by [global.json](global.json) and NuGet access for the first restore. The [Windows workflow](.github/workflows/margin-windows.yml) uses SDK 10.0.404.

```powershell
dotnet build src/Classic/Classic.csproj -c Release
dotnet run --project tests/Translation/Translation.Checks.csproj -c Release
dotnet run --project tests/Capture/Capture.Checks.csproj -c Release
dotnet run --project verification/v1/Verify.csproj -c Release -- --replay
```

These checks use synthetic data and require no personal API keys. For UI changes, run `dotnet run --project tests/Interface/Interface.Checks.csproj -c Release` in an isolated interactive desktop session. Check mouse and keyboard operation, focus, contrast and display scaling. The [release checklist](docs/release/READINESS.md#interactive-verification) covers additional tests that can capture screen content or play audio.

### Optional packaging

```powershell
pwsh -NoProfile -File tools/build/Publish-Portable.ps1
pwsh -NoProfile -File tools/build/Publish-Installer.ps1
```

Use a clean checkout and a verified Visual C++ x64 redistributable source for the default portable build. Setup also needs Inno Setup 7 and the pinned Ollama runtime. The [installer guide](docs/release/INSTALLER.md) covers the system runtime alternative. Pull requests run checks without signing or publishing software.

## Dependency updates

[Dependabot](.github/dependabot.yml) checks the NuGet projects with direct package references and the GitHub Actions workflow weekly. Add the relevant directory when a new project takes a direct dependency. Review each proposed change, including upstream licenses, pinned action commits and the Windows test result. Check manually pinned downloads, the .NET runtime, native OCR components and local engine separately. Refresh the [component inventory](docs/release/COMPONENT-REVIEW.md) for each release.

## Submit a pull request

1. Keep the change focused. Use English for the interface and documentation. Explain the behavior before and after the change.
2. Add a regression test where practical. Describe what you ran and anything you could not verify. For UI changes, use synthetic screenshots and include the display scale.
3. Keep the [source inventory](tools/build/source-files.txt) in sync with intended additions and removals. Check that `python tools/build/Export-Source.py` succeeds with Python 3.10 or later in a fresh checkout. Use a new output directory for repeat runs. Review your diff for private files and avoid committing build outputs.
4. Explain new dependencies, license terms, network calls and data retention. Update the [privacy guide](docs/release/PRIVACY.md) and [third-party notices](docs/release/LICENSES.md) when relevant.

Submit only work you have permission to share. Original code contributions follow the project's [MIT license](LICENSE).
