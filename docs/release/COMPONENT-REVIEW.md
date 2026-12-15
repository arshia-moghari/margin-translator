# Windows distribution review

This review covers the [unsigned 1.10.1 installer](https://github.com/arshia-moghari/margin-translator/releases/tag/v1.10.1) built from [065ce0a](https://github.com/arshia-moghari/margin-translator/commit/065ce0aea353fbdd35ecc1e7823c5ddb798f5a01). The release checksum and build record are in [release verification](READINESS.md#published-build). No third party has approved this package for signing.

## Inventory and scope

The [CycloneDX 1.6 XML inventory](Margin-1.10.1.cdx.xml) identifies the release installer by SHA-256. It was reconstructed from the matching Windows publish dependency graph, source data, packaging inputs and [pinned engine inventory](../../packaging/installer/engine-0.34.3.csv). It includes the installer, 20 .NET project, package and runtime entries, the glossary, two OCR models, native OCR and image libraries, the setup runtime, Ollama and its 28 program and library files.

The inventory records known dependencies. It cannot establish the exact source revision of every statically linked upstream component. NuGet hashes identify package archives when present. File hashes identify the named input or artifact. The inventory excludes cloud services, models users download separately, the system Visual C++ prerequisite and development tools. See [third-party notices](LICENSES.md) and [data flows](PRIVACY.md) for their terms and handling.

## Component decisions

| Item | Evidence and release treatment | Outstanding question |
| --- | --- | --- |
| Original Margin code | [MIT](../../LICENSE). The owner maintains the repository and release scripts. The [signing policy](SIGNING.md#artifact-boundary) lists the only proposed targets. | Review each new dependency and every contribution before signing. |
| Swedish glossary | The [notice](../../src/Translation/Lexicon/NOTICE.txt) identifies the source and changes. The adapted data is separately available under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). The installed notice accompanies the embedded data. | Ask whether the Foundation accepts this non-code data inside a first-party DLL and what distribution boundary it requires. |
| Windows interop | [Microsoft’s redistributable list](https://learn.microsoft.com/en-us/legal/windows-sdk/redist#microsoftwindowssdknetref) covers the two unmodified WinRT projections used by Margin. SHA-256 comparisons with the original net8.0 files from Microsoft.Windows.SDK.NET.Ref 10.0.19041.57 matched for both `Microsoft.Windows.SDK.NET.dll` and `WinRT.Runtime.dll`. Keep upstream files unmodified. | Redistribution terms and the Foundation’s system library exception are separate questions. Confirm that these files qualify. |
| Setup | The [Inno Setup license](../../packaging/licenses/Inno-Setup.txt) permits redistribution subject to its conditions. Preserve upstream copyright and web addresses. Only the generated setup runtime ships. | Confirm acceptance of the generated installer, including its embedded upstream components, before requesting a signature on it. |
| OCR and codecs | The [OCR inventory](LICENSES.md#image-codecs-in-the-native-ocr-library) documents the wrapper, native engine and codec notices. Preserve the two OCR language files and their license. | Review permissive licenses without an exact match in the OSI list with the Foundation, including the native image stack. |
| Local translation engine | The 39 files in the staged runtime matched the pinned SHA-256 inventory. Keep upstream signatures and notices intact. The optional translation weights are separate downloads. | Confirm the treatment of the complete upstream runtime and its notices. Never submit engine files individually for Margin signatures. |

The [OSI list](https://opensource.org/licenses) includes MIT and Apache-2.0. The review found no exact entries for CC BY-SA 4.0, the Windows SDK license or the Inno Setup license. An unmatched name alone does not determine eligibility. The [Foundation’s terms](https://signpath.org/terms.html) and its review of the complete package govern acceptance.

## Glossary separation assessment

The [translation project](../../src/Translation/Translation.csproj) embeds `Lexicon/sv-en.tsv.gz` in `Translation.dll`. [SwedishGlossary.Load](../../src/Translation/SwedishGlossary.cs) opens it as an assembly resource. [Local model preparation](../../src/Translation/OllamaTranslation.cs) loads the glossary even before a Swedish-to-English request. Removing the resource alone would break model preparation.

If separate data is required, a future implementation could load a versioned external data file, check its integrity, and continue translation without glossary hints if it is missing or invalid. Keep attribution and the data license with every copy. Verify Swedish ambiguity and phrase handling, startup in other languages, offline use and missing-data behavior. A file beside the DLL still ships in Setup. Confirm whether a separate opt-in download is required before choosing a design. The 1.10.1 release keeps the embedded resource.

## Repeat for a new release

1. Match the source tag, resolved Windows dependency graph and staged files. Check new native libraries and licenses, including dependencies outside NuGet.
2. Compare the full engine file list and all hashes with the pinned inventory. Recheck upstream publishers and the SDK files. Keep third-party binaries outside the signing targets.
3. Produce a new versioned inventory with the final installer digest. Validate it against the [CycloneDX XML schema](https://github.com/CycloneDX/specification/blob/1.6.1/schema/bom-1.6.xsd) and its SPDX import. Check that references are unique and resolve.
4. Record outstanding component decisions, retain notices and recheck the [release checklist](READINESS.md).
