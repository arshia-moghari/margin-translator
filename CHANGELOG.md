# Changelog

This log covers public releases of Margin for Windows. See [GitHub Releases](https://github.com/arshia-moghari/margin-translator/releases) for downloads and checksums.

## [1.10.1](https://github.com/arshia-moghari/margin-translator/releases/tag/v1.10.1) · 2026-12-15

First public release for Windows 11 x64.

### Screen translation

- Read Swedish and English text from a selected screen area. Display translations in a movable, resizable overlay with independent font and color settings.
- Highlight a sentence or look up a word in context. Keep earlier translations while scrolling or follow the current source.
- Download TranslateGemma 4B, Qwen3 0.6B or Qwen3.5 9B from Settings with progress, cancellation and resume. The installer includes the local engine.
- Use Gemini, OpenAI, Azure Translator or DeepL with your own API key.

### Voice captions

- Translate playback from a selected app through OpenAI. Choose a continuous transcript or short subtitles, with separate appearance and playback controls.
- Run voice captions and screen translation independently or together.

### Distribution and privacy

- The [unsigned installer and checksum](https://github.com/arshia-moghari/margin-translator/releases/tag/v1.10.1) are published together. Model weights download separately.
- Preferences, saved keys and downloaded models remain on the account after uninstall. See [cleanup instructions](docs/release/PRIVACY.md#stored-data-and-removal).
