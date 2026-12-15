# Code signing policy

The [public 1.10.1 installer](https://github.com/arshia-moghari/margin-translator/releases/tag/v1.10.1) is unsigned. The [Windows workflow](../../.github/workflows/margin-windows.yml) builds and checks release candidates with read-only repository access. The project has no SignPath sponsorship or approved signing workflow. A checksum alone cannot establish publisher identity. Follow Windows and organizational security policy if the app is blocked.

## Before applying

The [SignPath Foundation terms](https://signpath.org/terms.html) describe a draft code of conduct. Recheck them before applying. The project must be actively maintained, documented and already released in each requested format. Its maintainers must control the repository. Review every component against the OSI licensing, commercial dual-licensing and proprietary software restrictions, including the narrow system library exception. Resolve the [licensing questions](LICENSES.md) first.

Document actual public releases, maintenance and community use. Executable applications need verifiable reputation. A new project may lack sufficient history. Acceptance is discretionary. Submit through the [Foundation application](https://signpath.org/apply.html) only after owner authorization and review of the [release checklist](READINESS.md).

## Responsibilities

Require multi-factor authentication for all team members on the repository and SignPath. The single maintainer currently owns the repository and reviews contributions. The proposed approver assignment is subject to Foundation approval. Signing is disabled.

| Role | Responsibility | Current assignment |
| --- | --- | --- |
| Authors | Maintain source, build scripts and workflows. Control direct changes. | [Arshia Moghari](https://github.com/arshia-moghari) |
| Reviewers | Review every outside contribution, including dependency and workflow changes. | [Arshia Moghari](https://github.com/arshia-moghari) |
| Approvers | Verify the release commit, checks and artifacts, then manually approve each signing request. | [Arshia Moghari](https://github.com/arshia-moghari) |

Link this **Code signing policy** from the project home, download and release pages. Include the current teams and the [privacy guide and provider policies](PRIVACY.md). Add the Foundation's exact attribution and required links only after acceptance. Cooperate with any investigation of reported violations.

## Artifact boundary

The proposed first-party allowlist is limited to `Margin.exe`, `Margin.dll`, `Contracts.dll`, `Capture.dll`, `Translation.dll` and `Voice.dll`. Treat the final `Margin-<version>-Setup-win-x64.exe` as a separate approval after reviewing the packaged contents. No wildcard selects files for signing. Exclude all upstream binaries, including the local engine, .NET runtime, Windows SDK projections and OCR libraries.

The canonical numeric version for the 1.10.1 release is `1.10.1.0`. Compare both numeric PE file and product versions and the trimmed product name `Margin` across all seven targets. The six first-party files also record a commit suffix in their textual product version. Setup reports the four-part number. Verify the [metadata restrictions](https://docs.signpath.io/artifact-configuration/reference) against the actual candidate. If the policy reads text, align the text fields in a future build before signing. Do not waive a failed comparison.

Review the [component decisions](COMPONENT-REVIEW.md) before enabling any signing job.

## Proposed signing process after acceptance

1. Follow [SignPath's GitHub integration requirements](https://docs.signpath.io/trusted-build-systems/github). Connect the approved repository and trusted build system. Run every job leading to a signing request on GitHub-hosted runners. Preserve the unsigned workflow artifact and its link to the reviewed source commit.
2. Limit signing to explicitly approved products built from maintained source. Apply the artifact boundary above. Verify the first-party signatures before assembling the final installer.
3. Keep signing access out of pull requests. Require manual approval for every release. Verify signatures, publisher, timestamps and file inventory, test the resulting package on clean Windows and generate fresh hashes before any authorized distribution.
