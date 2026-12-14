# Mail Assistant · Mac

[简体中文](README.md) · [Español](README.es.md) · [All features and limits](../README.en.md) · [Latest installer](https://github.com/Benson-YiYan/benson-mail-assistant/releases/latest)

## Install

The current release supports Apple Silicon Macs running macOS 14+. Download `BensonMail-Mac-AppleSilicon-….dmg` and drag the app into Applications. There is no updated Intel Mac package in the current release. No separate Python or Homebrew is required. The app has no Developer ID signature or Apple notarization; verify its source and follow the operating system instructions when opening it.

Update existing installations using the installer or system instructions. Releases include notes and SHA256 checksums; a filename alone does not establish authenticity. Install Codex CLI / DeepSeek Harness separately if needed; API mode does not require them.

For single/batch EML export, message-template sending and memory.md / agent.md controls, see the [shared guide](../README.en.md).


## Setup and replies

The first-run wizard configures mail and AI. Gmail browser sign-in uses the Gmail API; app passwords use IMAP / SMTP. Outlook browser authorization includes IMAP receiving and SMTP sending, subject to organizational policies. A mailbox connection test does not verify every sending path. The assistant shares AI Services settings; Gmail AI features require per-account consent.

Codex models come from the local CLI’s `app-server model/list`: the selector displays names but saves model IDs, and reasoning choices follow the selected model’s advertised options. Choose “Use CLI default model” or refresh the catalog. A saved model missing from the current catalog is marked “Unverified” and is not silently replaced. Catalog failures are shown; listed models may still be restricted by account permissions. “Test AI connection” sends a brief actual request with the saved provider, model and applicable reasoning effort through the conversation request path, rather than checking sign-in alone. The test may consume usage credits.

Opening a report's Reply prefills recipient and subject, preferring Reply-To. Write a body and save or confirm sending without AI generation; attachments are supported. Incoming automatic replies can use AI or fixed custom text. Disabling notification-before-reply permits automatic sending. Assistant actions follow their separate approval settings.

## Features and data

Search, select-all, batch actions, HTML originals, links, Ask about email, assistant, workspace, file generation, rules and capability boundaries are documented in the [shared project README](../README.en.md).

Records are shown newest first. Startup trims the main daemon log and error log separately to their latest 500 lines. This is not 14-day retention or a real-time cap on every log file.

Uninstall offers Keep assistant conversations and workspace, with separate report and configuration options. Reports and assistant conversations / workspace are kept by default; configuration is not. Ask about email chats are not covered by this conversation-retention option. Export important data first. Deleting local reports does not delete server mail; moving originals to mailbox Trash does modify server mail.

## More

[Online guide](https://benson-yiyan.github.io/benson-mail-assistant/guide/en/) · [Build and test](docs/DEVELOPMENT.md) · [Privacy](https://benson-yiyan.github.io/benson-mail-assistant/privacy.html) · [Issues](https://github.com/Benson-YiYan/benson-mail-assistant/issues)

Errors appear in a separate dialog with copyable diagnostic details; the status area keeps the running state. Repeated monitoring failures are deduplicated until a successful recovery. Runtime logs retain background-check diagnostics; an absent server response is never assigned an invented HTTP status.
