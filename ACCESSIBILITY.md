# Accessibility in Margin

Margin runs on Windows 11 x64. Its interface is in English. Screen translation and live captions have independent display settings. This page describes features and known limitations in [version 1.10.1](https://github.com/arshia-moghari/margin-translator/releases/tag/v1.10.1).

## Reading and navigation

- Use **Tab** and **Shift+Tab** to move between controls. Use the arrow keys to navigate choices. **Esc** dismisses a selection.
- In **Settings**, adjust the font, size, alignment, colors and background transparency for each overlay. Use the preview before starting a session. A more opaque background can make moving images easier to read through.
- Use the screen translation window’s scrollbar or **Ctrl+Alt+Page Up** and **Ctrl+Alt+Page Down** to read longer passages. **Follow source** returns to the current text.
- In **Voice captions**, choose a continuous transcript to keep earlier text or subtitles for a shorter view. Captions require internet access and an OpenAI API key. [Review the audio privacy details](docs/release/PRIVACY.md#what-goes-where).

## Selecting a screen area

| In the area picker | Action |
| --- | --- |
| Arrow keys | Move the selection by one physical pixel |
| Shift + arrow | Resize the selection |
| Ctrl with either shortcut | Change the step to ten pixels |
| F6 / Shift+F6 | Switch monitors |
| F2 | Move the instruction panel |
| Enter / Esc | Accept / cancel |

## Known limitations

Sentence matching and word lookup rely on pointing at the source. The translation window avoids taking keyboard focus from the source app. Some shortcuts can conflict with other software. Text recognition, speech recognition and translation can make mistakes. Caption accuracy and delay vary with audio quality and service conditions.

The desktop theme includes high-contrast support. Full screen reader compatibility, all display scales, and keyboard access to every overlay interaction have not been independently verified. This page makes no accessibility conformance claim.

## Report a barrier

[Open a bug report](https://github.com/arshia-moghari/margin-translator/issues/new?template=bug_report.yml) and choose **Settings or accessibility** if relevant. Describe what you were trying to do, the control, input method, Windows version, display scale and assistive software if applicable. An invented example is enough. Never include API keys, private recordings or meeting screenshots. For unintended exposure of information, [report privately](SECURITY.md).
