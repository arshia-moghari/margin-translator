# Security policy

## Report a vulnerability

Use [GitHub private vulnerability reporting](https://github.com/arshia-moghari/margin-translator/security/advisories/new) while signed in. Choose **Report a vulnerability** on the repository’s [Security page](https://github.com/arshia-moghari/margin-translator/security) if you prefer to start there. Keep possible security issues out of public issues and pull requests.

Include the affected release, Windows version, installation method, impact and minimal steps using invented content. Mention whether the issue involves screen capture, audio, an API provider, local model downloads or Setup. Remove credentials, private paths, personal documents and meeting content even from private reports.

If you exposed an API key, revoke or rotate it with the provider. Removing a local credential only removes the saved copy on that PC. See [stored data and removal](docs/release/PRIVACY.md#stored-data-and-removal).

## Versions and distribution

Please report issues against the [latest public release](https://github.com/arshia-moghari/margin-translator/releases/latest) or `main`. If an older build is affected, include its version. The project does not maintain separate security branches for older releases.

Margin 1.10.1 is unsigned. Compare the installer with the published SHA-256 before running it. Stop if it differs and follow your device’s security policy if blocked. A matching digest does not authenticate the publisher. See the [code signing policy](docs/release/SIGNING.md).

For ordinary bugs without a security impact, use the [public bug form](https://github.com/arshia-moghari/margin-translator/issues/new?template=bug_report.yml).
