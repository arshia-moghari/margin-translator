# Margin licensing and third-party inventory

Copyright (c) 2026 Arshia Moghari. The [MIT license](../../LICENSE) covers Margin's original code. Preserve the copyright and permission notice in redistributed copies. External dependencies and data retain their own licenses. The installer places the project license and third-party notices under `Licenses`, `Lexicon` and `Models`.

[CycloneDX software bill of materials](Margin-1.10.1.cdx.xml) · [Distribution review and outstanding questions](COMPONENT-REVIEW.md)

## What ships in 1.10.1

The inventory comes from the resolved win-x64 dependency graph, NuGet manifests, package licenses and the matching x64 OCR tools. Review the same inputs again when changing versions.

| Component | License and handling |
| --- | --- |
| .NET Core and Windows Desktop runtime packs 10.0.15 | MIT. The package includes runtime licenses and the .NET third-party notice. |
| Microsoft.Extensions.Logging.Abstractions and DependencyInjection.Abstractions 10.0.3, System.Numerics.Tensors 9.0.0 | MIT. See the [common notice](../../packaging/NOTICE.txt) and runtime notice files. |
| NAudio.Core and NAudio.Wasapi 3.3.0 | MIT, Mark Heath. Preserve the [NAudio license](../../src/Voice/Licenses/NAudio.txt). |
| SharpGen.Runtime and SharpGen.Runtime.COM 2.4.2-beta, Vortice.Direct3D11, DirectX and DXGI 3.8.3, Vortice.Mathematics 2.1.0 | MIT. Copyright notices and terms are in the common notice. |
| Microsoft.Windows.SDK.NET.Ref 10.0.19041.57 | The [Windows SDK license](https://aka.ms/WinSDKLicenseURL) and [REDIST list](https://learn.microsoft.com/en-us/legal/windows-sdk/redist#microsoftwindowssdknetref) apply. The two shipped files Microsoft.Windows.SDK.NET.dll and WinRT.Runtime.dll matched the original net8.0 package files by SHA-256. Retain them unmodified for WinRT interop. |
| TesseractOCR 5.5.2, Tesseract and tessdata_fast | Apache-2.0. The package's x64 CLI reported engine 5.5.0. Keep the [model license](../../src/Capture/Models/LICENSE) and [origin](../../src/Capture/Models/ORIGIN.txt). |
| Leptonica 1.85.0 | Preserve its [permissive license](../../packaging/Leptonica-LICENSE.txt) and the image codec notices below. |
| Installer | Built with Inno Setup 7.1.1. Keep the [Inno Setup license](../../packaging/licenses/Inno-Setup.txt) and upstream branding and notices. No compiler is bundled. |
| Local engine (Setup only) | Ollama 0.34.3 for Windows x64. Keep the [MIT notice](../../packaging/ollama-license.txt) and upstream third-party notices under LocalEngine. Verify the [file inventory](../../packaging/installer/engine-0.34.3.csv) before redistribution. Model downloads have separate terms. |

### Embedded engine and language data

Setup adds 39 upstream files from the Windows x64 runtime inventory and the Ollama MIT license. The pinned inventory covers 28 program and library files plus 11 notices. The build verifies SHA-256 and Ollama publisher signatures. Preserve the upstream copyright notices in the engine folder. Supplementary notices in Licenses cover [libc++](../../packaging/licenses/libcxx.txt), [libunwind](../../packaging/licenses/libunwind.txt), [OpenMP](../../packaging/licenses/openmp.txt) and [winpthreads](../../packaging/licenses/winpthreads.txt). Notice sources are [LLVM](https://github.com/llvm/llvm-project/tree/llvmorg-20.1.8) and [mingw-w64](https://github.com/mingw-w64/mingw-w64/blob/v13.0.0/mingw-w64-libraries/winpthreads/COPYING). These reference tags identify notice texts, not the exact compiler toolchain used by Ollama.

The [adapted glossary](../../src/Translation/Lexicon/sv-en.tsv.gz) remains separately available as CC BY-SA 4.0 data in the source tree. Its attribution accompanies the application. Model weights are absent from both source and Setup. Review the provider terms for [TranslateGemma](https://ollama.com/library/translategemma), [Qwen3](https://ollama.com/library/qwen3) or [Qwen3.5](https://ollama.com/library/qwen3.5) before downloading. The logo is generated with the [project asset script](../../tools/build/Generate-Assets.ps1). The README uses the project’s own UI with synthetic selections, an original Swedish travel example with selected local Qwen3 0.6B outputs, and an original procedural aurora scene with a scripted caption.

### Image codecs in the native OCR library

This software is based in part on the work of the Independent JPEG Group. The following notices accompany the installed edition. The package's x64 Tesseract version command identified all five libraries.

- [GIFLIB 5.2.1](../../packaging/licenses/giflib-5.2.1.txt) uses the MIT-style GIFLIB terms. [Upstream mirror](https://github.com/mirrorer/giflib/blob/master/COPYING).
- [libjpeg-turbo 2.0.6](../../packaging/licenses/libjpeg-turbo-2.0.6.txt) uses IJG, BSD and zlib terms. Keep the [IJG text](../../packaging/licenses/libjpeg-turbo-IJG.txt) and [upstream requirements](https://github.com/libjpeg-turbo/libjpeg-turbo/blob/2.0.6/LICENSE.md).
- [libpng 1.6.37](../../packaging/licenses/libpng-1.6.37.txt) uses the [PNG Reference Library license](https://github.com/pnggroup/libpng/blob/v1.6.37/LICENSE).
- [libtiff 4.3.0](../../packaging/licenses/libtiff-4.3.0.txt) uses the [libtiff terms](https://github.com/libsdl-org/libtiff/blob/v4.3.0/COPYRIGHT).
- [zlib 1.2.11](../../packaging/licenses/zlib-1.2.11.txt) includes the [upstream zlib notice](https://github.com/madler/zlib/blob/v1.2.11/README).

## Review before redistribution

| Material | Required review |
| --- | --- |
| Embedded Swedish-to-English glossary | The [glossary notice](../../src/Translation/Lexicon/NOTICE.txt) identifies English Wiktionary contributors, Kaikki.org, Wiktextract, the snapshot and adaptations. Keep that attribution, the changes and the [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) terms with the adapted data. Retain the [generation script](../../tools/build/SwedishGlossary.py). Review ShareAlike obligations and confirm SignPath eligibility for this embedded data before applying. |
| OCR | Check native library provenance and security updates separately. A wrapper version alone cannot establish the native version. The bundled GIFLIB notice matched COPYING from the [5.2.1 source archive](https://deb.debian.org/debian/pool/main/g/giflib/giflib_5.2.1.orig.tar.gz). |
| Visual C++ runtime | Check [Microsoft's redistribution guidance](https://learn.microsoft.com/en-us/cpp/windows/redistributing-visual-cpp-files) and the applicable Visual Studio license and redistributable list. Record source package, version, architecture, hashes and Microsoft signature evidence. Confirm redistribution rights and SignPath's system library treatment separately. |
| Optional models and services | Keep external Ollama model weights out of the clean ZIP. Each model and API has its own terms. See [service policies](PRIVACY.md). |

The installer relies on the system VC++ runtime. Earlier portable builds can contain three additional Microsoft DLLs and lack newer notices. Rebuild the portable package before public distribution. Check asset provenance including the icon generator, test fixtures and glossary snapshot. Ask the Foundation to clarify exceptions under its [project terms](https://signpath.org/terms.html) for the adapted data, Windows SDK and installer components. This inventory does not establish signing eligibility.
