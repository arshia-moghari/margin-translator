# Margin user guide

[Download and quick start](../README.md#quick-start) · [Screen translation](#translate-the-screen) · [Local models](#use-ollama-for-local-screen-translation) · [Voice captions](#caption-playback-audio) · [Troubleshooting](#troubleshooting)

## Install or update

Download the Setup EXE and its checksum from the [1.10.1 release](https://github.com/arshia-moghari/margin-translator/releases/tag/v1.10.1). On Windows 11 x64, open PowerShell in the download folder and run `Get-FileHash .\Margin-1.10.1-Setup-win-x64.exe -Algorithm SHA256`. Compare the result with a trusted copy of the SHA-256. Stop if the values differ. This release is [unsigned](release/SIGNING.md). A matching checksum checks file integrity but cannot verify the publisher. Follow your device’s security policy if blocked.

Close Margin and run `Margin-1.10.1-Setup-win-x64.exe`. On **Select Destination Location**, use **Browse** to choose a new or empty folder you can write to, or keep `%LOCALAPPDATA%\Programs\Margin`. Setup creates a Start menu entry for your account. The desktop shortcut is optional. If Setup reports a missing prerequisite, install the [Microsoft Visual C++ x64 Redistributable](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist) separately. That prerequisite may require an administrator.

Updates use the existing installation folder. To move Margin or return to an older version, uninstall the current release under **Windows Settings → Apps → Installed apps → Margin**, then run Setup again. Preferences, credentials and downloaded models stay in the Windows account. Changing the program folder does not move the models. Read the [privacy guide](release/PRIVACY.md) before starting a session.

## Portable first run (separate build)

This section applies only to a [portable build from source](../CONTRIBUTING.md#build-and-test). The public 1.10.1 release provides Setup. GitHub’s source archives contain no runnable copy of Margin.

1. Compare the SHA-256 of `Margin-1.10.1-Portable-Clean-win-x64.zip` with the expected digest from a trusted source. In PowerShell, run `Get-FileHash .\Margin-1.10.1-Portable-Clean-win-x64.zip -Algorithm SHA256`. A matching digest checks file integrity. Publisher identity remains unverified.
2. Extract the whole ZIP to a new folder. Keep the DLLs, models and notices beside `Margin.exe` and launch it there. The .NET runtime is included. This build requires no installer or development certificate.
3. Read the [privacy guide](release/PRIVACY.md) before translating private material. Try a short, invented sample first. Online services require your own account and may charge for use, including repeated requests. A **Free tier** label describes a possible quota. Check your API plan and model access.

## Translate the screen

The interface is in English. See [language choices](../README.md#languages) for screen and voice output.

1. In **Screen translation**, set **Read from** to Swedish or English. The 1.10.1 installer and portable build include both OCR languages. **Translate into** has a separate list, including Persian. Support for a language pair depends on the chosen service.
2. Open **Screen settings**. Under **Screen areas**, select the text to read, then the area for the translation. Each rectangle must fit on one monitor. You can put the two rectangles on different monitors. Press Enter to accept each one or Esc to cancel.
3. Under **Translation model**, choose a [local model](#use-ollama-for-local-screen-translation) or select Gemini, OpenAI, Azure Translator or DeepL. For online translation, enter the matching API key. Azure Translator uses a text resource key and region. Leave the region blank for a global resource. DeepL accepts API Free and Pro keys.
4. Choose **Save key** or start screen translation to store a newly entered key in Windows Credential Manager. Use **Change key** to replace it. Return to **Screen translation** and select **Start translation**.

**Area controls.** Drag to redraw, Alt-drag to move or drag a corner to resize. Arrow keys move the rectangle. Shift with an arrow resizes it and Ctrl increases the step. F6 changes monitors and F2 moves the instructions.

**Reading.** Hover over the source to highlight a sentence. **Word in context** can make another billable request for a missing word match. Scroll with the mouse or Ctrl+Alt+Page Up or Page Down. Select **Follow source** to return to the current text. Drag the title bar to move the overlay or a border to resize it. Adjust the font, colors, alignment and transparency in settings and use **Preview overlay** to check them.

**History and sharing.** Turn off **Replace translations when the source changes** to append new translations. **Clear** resets history and translates the current screen again, on resume if paused. **Show translation when sharing the entire screen** is off by default. To share the translation, enable it, place the overlay beside the source and share its whole display. Check what viewers can see before showing private content.

**Pausing.** The overlay's **Stop** pauses reading and **Start** resumes on the current screen. Open Margin from the taskbar and select **Stop** in **Screen translation** to end the session or choose a new source area.

### Use Ollama for local screen translation

**Installed edition.** In **Settings → Screen translation → Translation model**, select an **On device** model and click **Download**. Each model downloads separately. Follow the percentage and byte count, cancel, or resume from this card. Wait for **Ready on this PC** before translating. The engine is included and launches automatically. No separate Ollama installation, account or API key is needed. Voice captions still use OpenAI.

| Model | Approximate size | Typical use |
| --- | ---: | --- |
| [TranslateGemma 4B](https://ollama.com/library/translategemma:4b) | 3.3 GB | Everyday translation |
| [Qwen3 0.6B](https://ollama.com/library/qwen3:0.6b) | 523 MB | Short, simple text on a smaller machine |
| [Qwen3.5 9B](https://ollama.com/library/qwen3.5:9b) | 6.6 GB | More demanding passages on a machine with more memory |

Allow extra disk space for partial downloads. Review the model terms on its library page before downloading. The installed edition keeps its own models across updates and removal. See [local storage](release/PRIVACY.md) for cleanup.

**Portable edition.** Install [Ollama for Windows](https://ollama.com/download/windows) separately. Download the model once with `ollama pull translategemma:4b`. Keep Ollama running, select **TranslateGemma 4B · On device** and wait for **Ready on this PC**. For the larger **Qwen3.5 9B** option, run `ollama pull qwen3.5:9b` and select that model. The portable ZIP includes a Swedish-to-English glossary. Ollama and its translation model weights are separate downloads.

## Caption playback audio

**Starting captions streams audio to OpenAI Realtime Translation.** A browser can include other tabs and child processes. Check the source and get permission from participants before starting. Choosing a local screen model leaves this audio path unchanged.

1. Open the playback app. In **Settings → Voice captions**, choose **Playback app**. Select **Refresh** if needed. Type the first letters of the name, use Backspace to shorten the search, Enter to select or Esc to restore the previous choice.
2. Use an OpenAI API key with access to realtime translation. If entering a new key, select **Save key** before starting. OpenAI screen translation and captions share this key.
3. In **Voice captions**, choose **Caption language**, for example English, then select **Start captions**. OpenAI detects the spoken language automatically.
4. Use **Caption display** to switch between **Continuous transcript** and **Subtitles**. Subtitles show up to two lines and clear after five seconds without new text. **Preview captions** lets you adjust the separate caption appearance without starting audio. Drag the caption bar to move the window or the lower-right handle to resize it.
5. In the caption window, **Stop** disconnects and keeps the text visible. **Start** resumes with live audio. **Clear** removes the text and reconnects if active. Select **Stop captions** in Margin to end the session and close the window.

## Upgrade, rollback and removal

Close Margin and keep the previous release and a private backup of `%LOCALAPPDATA%\Margin` before upgrading. Extract each portable version separately. To roll back a portable copy, close the new version and reopen the previous copy. Keep a backup of newer settings before restoring any earlier preferences.

If you used a pre-release build from before 1.9.11, Azure Speech and manual spoken-language selection have been removed. Azure Translator remains available for screen text. Check the migration notice and caption language before starting. Supported targets carry over. Unsupported targets such as Persian fall back to English for captions. An old Azure Speech key stays inactive and never becomes the OpenAI key. Migration does not start a session.

To remove a portable copy, close Margin and remove its extracted folder. For optional cleanup of preferences and keys, see [Stored data and removal](release/PRIVACY.md#stored-data-and-removal).

## Troubleshooting

- If the source looks blank, uncover it, enlarge the text and choose a stable region. Protected windows may prevent capture. OCR and translations can contain errors.
- If OCR fails to load, check that the installation includes `Models` and that the PC has the [Microsoft Visual C++ x64 runtime](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist).
- If translation stops, check the network, API key, model access and quota, then restart the affected session. For local models, check the model card in Settings. Portable users should check their local Ollama server.
