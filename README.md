<p align="center">
  <img src="packaging/Assets/App.png" width="72" alt="">
</p>
<h1 align="center">Margin</h1>
<p align="center">
  <strong>Read the slides. Follow the conversation.</strong><br>
  Translate a region of your screen and get live subtitles from a Windows app, separately or together.
</p>

<p align="center">
  <a href="https://github.com/arshia-moghari/margin-translator/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/arshia-moghari/margin-translator?color=14755c"></a>
  <a href="https://github.com/arshia-moghari/margin-translator/actions/workflows/margin-windows.yml"><img alt="Windows build status" src="https://github.com/arshia-moghari/margin-translator/actions/workflows/margin-windows.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/arshia-moghari/margin-translator/releases"><img alt="Total release asset downloads" src="https://img.shields.io/github/downloads/arshia-moghari/margin-translator/total?label=asset%20downloads&amp;color=14755c"></a>
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-14755c"></a>
  <img alt="Windows 11 x64" src="https://img.shields.io/badge/Windows_11-x64-176bb5">
</p>

<p align="center">
  <a href="https://github.com/arshia-moghari/margin-translator/releases/download/v1.10.1/Margin-1.10.1-Setup-win-x64.exe"><img alt="Download Margin 1.10.1 for Windows 11 x64" src="https://img.shields.io/badge/Download_for_Windows_11_x64-146650?style=for-the-badge"></a><br>
  <strong>1.10.1 · Unsigned installer</strong> &nbsp;·&nbsp;
  <a href="https://github.com/arshia-moghari/margin-translator/releases/download/v1.10.1/Margin-1.10.1-Setup-win-x64.exe.sha256">SHA-256</a> &nbsp;·&nbsp;
  <a href="https://github.com/arshia-moghari/margin-translator/releases/tag/v1.10.1">Release notes</a> &nbsp;·&nbsp;
  <a href="docs/release/SIGNING.md">Code signing policy</a>
</p>

![A Swedish travel diary next to Margin. Hovering over “Anna sitter vid fönstret” highlights “Anna sits by the window” in English.](docs/images/screen-demo.png)

Draw a box around a shared slide or a page of a PDF. Margin reads the text directly from your screen. Point to a sentence to find its translation, or switch to **Word in context** to look up a word. Keep earlier translations as you scroll or follow the current page.

[Quick start](#quick-start) · [Languages](#languages) · [User guide](docs/GUIDE.md) · [Privacy](docs/release/PRIVACY.md) · [FAQ](#faq) · [Contributing](CONTRIBUTING.md)

## Quick start

1. **Install Margin.** Download [the Windows installer](https://github.com/arshia-moghari/margin-translator/releases/download/v1.10.1/Margin-1.10.1-Setup-win-x64.exe) and [check its SHA-256](docs/GUIDE.md#install-or-update). This release is unsigned. Follow your device's security policy if Windows blocks it.
2. **Choose two areas.** In **Settings → Screen translation**, draw a rectangle around the text and another where you want the translation. Select **TranslateGemma 4B** and click **Download**. Setup includes the local engine.
3. **Start reading.** Once the model says **Ready on this PC**, open **Screen translation**, choose Swedish or English as the source, pick the translation language and select **Start translation**.

<details>
<summary>See the screen controls and model download</summary>

![Screen translation with Swedish and English selected](docs/images/screen.png)

![Settings showing the two screen areas and the TranslateGemma download](docs/images/settings.png)

</details>

## Live voice captions

Choose a playback app in **Settings → Voice captions**, save your OpenAI API key, then select a caption language and **Start captions**. Switch between a running transcript and two-line subtitles. Move and resize the caption window independently of the translation window.

![Margin’s subtitle window over a video of the northern lights, with Clear and Stop controls](docs/images/voice-demo.png)

*These examples use Margin’s actual overlays with sample content. The screen example uses selected Qwen3 0.6B translations. The video uses a scripted caption.*

**Before starting**, get permission to share the audio. Captions stream the selected app's playback to OpenAI. A browser can include several tabs. [Set up voice captions](docs/GUIDE.md#caption-playback-audio)

<details>
<summary>See the playback app and caption language controls</summary>

![Voice captions with Chrome selected and English as the caption language](docs/images/voice.png)

</details>

## Local or online?

| Feature | What you need | What leaves the PC during translation |
| --- | --- | --- |
| Offline screen translation | One [model download](#use-ollama-for-local-screen-translation), no API key | Screen content stays on your PC. |
| Online screen translation | A key for Gemini, OpenAI, Azure Translator or DeepL | Recognized text and applicable context go to your chosen provider. Screen images stay local. |
| Live captions | OpenAI API access to realtime translation | The selected app’s playback audio and caption language go to OpenAI. |

Online services may charge for use, including word lookups. [Review data flows, saved keys and removal](docs/release/PRIVACY.md).

### Use Ollama for local screen translation

The installed edition runs its own engine. Download a model in Settings and track progress, cancel or resume there. Start with **TranslateGemma 4B** (3.3 GB). **Qwen3 0.6B** (523 MB) uses less space but can miss meaning even in short sentences. **Qwen3.5 9B** (6.6 GB) needs more memory. [Model terms and portable setup](docs/GUIDE.md#use-ollama-for-local-screen-translation)

## Languages

| Mode | Input | Output choices |
| --- | --- | --- |
| Screen | English or Swedish text via local OCR | 34 options in 33 languages, including Persian and Chinese (Simplified and Traditional) |
| Voice | Automatic speech language detection | 13 options, including English |

<details>
<summary>All output languages in the English interface</summary>

**Screen** · Arabic, Bengali, Chinese (Simplified), Chinese (Traditional), Czech, Danish, Dutch, English, Finnish, French, German, Greek, Hebrew, Hindi, Hungarian, Indonesian, Italian, Japanese, Korean, Malay, Norwegian Bokmål, Persian, Polish, Portuguese, Romanian, Russian, Spanish, Swedish, Tamil, Thai, Turkish, Ukrainian, Urdu and Vietnamese.

**Voice** · Chinese, English, French, German, Hindi, Indonesian, Italian, Japanese, Korean, Portuguese, Russian, Spanish and Vietnamese.

These are the choices in version 1.10.1. Support and translation quality vary by provider and language pair.

</details>

## FAQ

**Can I translate a meeting without a copy of the slides?**

Yes. Select the part of the screen where the slides appear. Keep it visible. Protected windows may prevent capture.

**Can I use Margin offline?**

Screen translation works offline after a local model downloads. Voice captions always need OpenAI and an internet connection.

**Will others see my translation while I share my screen?**

The screen overlay requests capture exclusion by default. Check the preview in your sharing app before sharing private content. [Sharing controls](docs/GUIDE.md#translate-the-screen)

**Which file should I download?**

Choose the Setup EXE. The source archives on GitHub are for developers. The [user guide](docs/GUIDE.md) covers installation, controls, troubleshooting and removal.

## Build and verification

Build on Windows 11 x64 with PowerShell 7 and the .NET 10 SDK. Read the [build and test instructions](CONTRIBUTING.md#build-and-test), [installer guide](docs/release/INSTALLER.md) and [release checklist](docs/release/READINESS.md).

[Accessibility](ACCESSIBILITY.md) · [Code of conduct](CODE_OF_CONDUCT.md) · [Changelog](CHANGELOG.md) · [Report a bug](https://github.com/arshia-moghari/margin-translator/issues/new?template=bug_report.yml) · [Suggest a feature](https://github.com/arshia-moghari/margin-translator/issues/new?template=feature_request.yml) · [Report a vulnerability privately](SECURITY.md)

## License

Margin's original code is available under the [MIT license](LICENSE). Third-party software, OCR data and the adapted glossary have [separate terms](docs/release/LICENSES.md). This software is based in part on the work of the Independent JPEG Group.

[Software bill of materials for 1.10.1](docs/release/Margin-1.10.1.cdx.xml) · [Component review](docs/release/COMPONENT-REVIEW.md)
