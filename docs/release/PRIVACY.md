# Margin privacy guide

This guide covers the [installed edition](../GUIDE.md#install-or-update) and the separate portable build from source. You start screen translation and voice captions separately. Stop both sessions to stop both data flows. Choose an area and an app that contain only material you have permission to share. Check other browser tabs, notifications and meeting participants before you start.

## What goes where

Margin captures the screen and reads the selected area locally with OCR. Screen translation sends text to the model you choose. Screen images stay on the PC. A new window or notification inside the area can change the text sent. Online requests use your provider key for authentication and include the requested language information.

| Your choice | Data and destination |
| --- | --- |
| [Gemini API](https://ai.google.dev/gemini-api/terms) | Google receives recognized text, nearby context and translation instructions at `generativelanguage.googleapis.com`. |
| [OpenAI text](https://developers.openai.com/api/docs/guides/your-data) | OpenAI receives recognized text, nearby context and translation instructions at `api.openai.com`. |
| [Azure Translator](https://learn.microsoft.com/en-us/azure/foundry/responsible-ai/translator/data-privacy-security) | Microsoft receives batches of text and any applicable resource region at `api.cognitive.microsofttranslator.com`. |
| [DeepL](https://www.deepl.com/en/privacy) | DeepL receives sentences and surrounding text at `api-free.deepl.com` or `api.deepl.com` according to your key. |
| [Ollama](https://ollama.com/privacy) | Setup includes a local engine that listens on a loopback port and uses a separate model folder. Clicking Download, Resume or Retry requests the selected model from the Ollama registry and its download hosts. This exposes the requested model and network address. Screen content stays local for on-device translation. Selecting a downloaded model can load it with an empty message list. The local engine receives instructions, text and applicable context or glossary hints. The clean portable edition connects to your own Ollama server at `127.0.0.1:11434`. |
| [OpenAI voice captions](https://developers.openai.com/api/docs/guides/your-data) | After you start captions, Margin streams the selected process tree's playback audio and sends the target language over a secure WebSocket to `api.openai.com`. The app list stays local. A browser can include multiple tabs. Margin opens no separate microphone stream. |

**Word in context** can trigger another request to the selected text service, including the word, its sentence and an existing translation. **Clear** can cause another translation or reconnect a live caption session. Providers may bill these requests. Their terms, retention rules and account settings apply to data they receive. Clearing local content cannot recall previous requests.

## Stored data and removal

Margin uses memory for live screen images, audio, transcript and translation history. It does not write these to session files during normal use. Other software, such as a screen recorder or conferencing app, may capture visible content. Check sharing settings for both overlays. Preview what others can see in the conferencing app before sharing. For a potential privacy or security defect, [report it privately](../../SECURITY.md).

| Location | What remains after closing Margin |
| --- | --- |
| `%LOCALAPPDATA%\Margin` | `session-settings.json` holds languages, model, Azure text region and screen areas. `overlay-appearance.json`, `caption-appearance.json` and `caption-placement.json` hold display preferences. `voice-settings-openai.json` stores the caption target and playback app name. |
| Earlier preferences | A previous `voice-settings.json` may retain the legacy service, spoken language, region, target and app. Margin can also read old model and region defaults under `HKEY_CURRENT_USER\Software\Margin.LiveTranslator`. |
| Windows Credential Manager | Generic credentials named `Margin.LiveTranslator/Gemini`, `Margin.LiveTranslator/OpenAI`, `Margin.LiveTranslator/Azure` and `Margin.LiveTranslator/DeepL` can persist for this Windows account. OpenAI screen and voice features share one entry. A previous `Margin.LiveTranslator/AzureSpeech` entry remains unused. |

For the installed edition, close Margin and select **Settings → Apps → Installed apps → Margin → Uninstall** in Windows. To remove the portable app, close it and delete its extracted folder. Both methods keep your account preferences and credentials. The following steps are optional and affect other copies using the same account.

1. Back up any preferences needed for rollback. To reset preferences, remove the listed JSON files, including legacy voice preferences if present. Older registry defaults can still apply.
2. To forget a saved key, open **Credential Manager → Windows Credentials → Generic Credentials**, check the exact Margin entry and choose **Remove**. To revoke access at the provider, use that provider's account controls. Avoid sharing keys, personal settings or captured content in reports.
3. Setup leaves models, partial downloads and the local engine profile in `%LOCALAPPDATA%\Margin\LocalModels`. Close Margin and remove this folder to reclaim that space. You will need to download the models again.
4. Manage separately installed Ollama models and runtimes through their own tools. Other applications may depend on them.
