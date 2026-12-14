# Mail Assistant

[简体中文](README.md) · [Español](README.es.md) · [Download](https://github.com/Benson-YiYan/benson-mail-assistant/releases/latest) · [User guide](https://benson-yiyan.github.io/benson-mail-assistant/guide/en/) · [Privacy](https://benson-yiyan.github.io/benson-mail-assistant/privacy.html)

Turn incoming mail into six sections: **new-mail notice, sender, summary, actions, attachment content and suggested reply**. Native Mac / Windows interfaces, multiple mailboxes and your choice of AI. You can also write replies yourself.

The application is free. API, Codex CLI and DeepSeek Harness costs and terms depend on their providers. Monitoring without new mail or queued analysis retries does not call AI; chats, search planning and draft generation can still incur AI costs.

## Download and install

| Platform | Current installer | Requirements |
| --- | --- | --- |
| Windows x64 | `BensonMail-Windows-x64-Setup-….exe` | Windows 10 / 11 |
| Apple Silicon Mac | `BensonMail-Mac-AppleSilicon-….dmg` | macOS 14+ |

**[Latest release and notes](https://github.com/Benson-YiYan/benson-mail-assistant/releases/latest)**. The current release has no updated Intel Mac package; an Apple Silicon package is not an Intel installer. Filenames contain build versions; `SHA256SUMS.txt` is included.

- **Windows:** run the installer and choose locations, shortcuts, report folder and assistant workspace. Missing .NET 8 / Windows App Runtime 1.8 components are downloaded after consent, with actual progress and cancellation; compatible installed components are reused.
- **Mac:** open the DMG and drag the app into Applications. The package has no Developer ID signature or Apple notarization; check its source and follow the operating system's opening instructions.
- Both packages include their Python runtime. No separate Python / Homebrew installation is needed. Install and configure Codex CLI / DeepSeek Harness separately if using them.

## First use

1. **Mailbox:** Gmail browser sign-in uses the Gmail API; app-password connections use IMAP / SMTP. Outlook / Microsoft 365 browser sign-in uses IMAP / SMTP and may need IMAP enabled or administrator approval. Other providers use app passwords or client authorization codes. Custom IMAP servers and mailbox proxies are supported. Browser sign-in does not require users to create OAuth applications or enter client secrets. A production publishing status does not by itself remove Google's unverified-app warning.
2. **AI:** configure a Chat Completions-compatible API, Codex CLI or DeepSeek Harness, including model and applicable reasoning level. The assistant uses the same AI service settings. The first-run wizard supports mailbox and AI setup.
3. **Reports and monitoring:** choose a report folder and start monitoring; the default interval is 60 seconds. A newly added mailbox establishes its starting point without analyzing all old mail. Use historical-mail analysis for earlier messages. Monitoring resumes from saved progress, provided the mail remains in scope.

Codex models come from the local CLI’s `app-server model/list`: the selector displays names but saves model IDs, and reasoning choices follow the selected model’s advertised options. Choose “Use CLI default model” or refresh the catalog. A saved model missing from the current catalog is marked “Unverified” and is not silently replaced. Catalog failures are shown; listed models may still be restricted by account permissions. On Windows, select the native `codex.exe`; script-only wrappers are rejected and must be replaced. “Test AI connection” sends a brief actual request with the saved provider, model and applicable reasoning effort through the conversation request path, rather than checking sign-in alone. The test may consume usage credits.

Errors appear in a separate dialog with copyable diagnostic details; the status area keeps the running state. Repeated monitoring failures are deduplicated until a successful recovery. Runtime logs retain background-check diagnostics; an absent server response is never assigned an invented HTTP status.

Gmail AI features require explicit per-account consent before mail content is used for analysis, questions or generated replies. **Handwritten replies do not call AI.** A connection test does not verify the entire receive / AI / send workflow.

## Reports and Ask about email

| Feature | Behavior |
| --- | --- |
| Reports and tree | Markdown reports, with older text reports readable; organize by receiving account, date and sender email, or use a flat list. |
| Search and filters | Submit with Search or Enter, rather than every keystroke. Date, sender and attachment filters apply to locally saved data. |
| Multi-select | Enter from a report's context menu, select all, then use Batch actions to delete reports or move original messages to mailbox Trash. Deleting a report moves it to the system Trash / Recycle Bin without deleting server mail. Trashing the original does not delete its local report. |
| Original email | View cached original content; HTML defaults to readable text; Mac additionally offers a raw-HTML view, while Windows shows readable content. Missing originals are reported, not replaced with generated summaries. |
| Links | List email URLs in a dialog. Hyperlinks use anchor text as their heading; plain URLs contact the domain’s public HTTPS homepage for a site title, falling back to the domain. This is not necessarily the exact linked page title. Open in the default browser. Links in reports and chats are clickable too. |
| Regenerate / combined summary | Re-analyze original mail using current AI settings, or summarize multiple messages together. This can incur AI charges. Failed regeneration preserves the previous report. |
| Ask about email | Follow-up questions grounded in selected originals and readable attachments; Markdown, extra files, loading conversations and streaming. History browsing and conversation switching remain available during generation. |

Default report layout: `Mail/receiving-account/date/From sender/report.md`. Times use Beijing time. Originals, attachment caches and internal indexes live in application data rather than requiring manual JSON management.

### Reply with AI or write it yourself

Opening Reply prefills the recipient and reply subject, preferring the original `Reply-To` when present. Write a body, choose a saved sending mailbox, attach files and save or send: **AI draft generation is optional**. Generated drafts accept tone and extra instructions. Mac follows the interface language; Windows lets you choose a separate draft language.

Manual sending displays the sender, recipient, subject, body and attachments for confirmation. Gmail OAuth sends through the Gmail API; other supported connections use SMTP. A custom IMAP server does not imply the app can infer its SMTP endpoint. Delivery depends on provider permissions, networking and proxy settings. If submission is uncertain, check Sent mail before retrying.

## The assistant

- Multiple conversations, naming after the first message, empty-chat cleanup, context compression, Markdown, streaming and copying a conversation as Markdown.
- Select mailboxes, messages or uploaded files. **Remote mailbox searches require explicit mailbox selection**; selecting one report supplies that message's original, not access to every mailbox. Gmail AI consent still applies.
- Read diagnostic events, times, stages, error codes and sanitized diagnostics from retained application logs, not arbitrary raw log messages; propose or perform supported sending, moving mail to Trash, batch report deletion, report grouping, incoming-rule changes and selected application settings.
- Gmail Trash operations require additional modification permission; IMAP moves depend on provider Trash / MOVE support.
- Supported settings include check interval, model / reasoning, notifications / quiet hours, language, report location, summary prompt, startup, usage rates and mailbox monitoring. Credentials, connection targets and the assistant's own approval controls are excluded. **Not every application setting is editable by the assistant.**
- Mailbox folder listing is available. Current conversation actions do not create, rename or delete server mailbox folders; report-tree groups and workspace folders are different objects.

### Web, workspace and generated files

Use the chat's “+” menu to select inputs and require or forbid web search, workspace references and file generation independently. Unspecified options are omitted from the selection banner.

Automatic public search and page reading are enabled by default in AI Services → assistant settings. The application asks the current AI to plan queries and retrieves public results and text; it does not control your browser. Login pages, CAPTCHAs and JavaScript-only content may be unavailable. Web content is not guaranteed to be reliable.

The workspace defaults to Documents and can be moved to another path. Organize folders, save original mail / reports / uploads, read workspace files and generate or modify supported files. Output formats include TXT, Markdown, CSV, DOCX, XLSX and PPTX; direct text editing supports TXT, Markdown and CSV. Office output uses structured content templates, not a complete Office editor. Reading has file-count, size and context limits, and does not ingest an unlimited workspace at once. The assistant has no general-purpose terminal or unrestricted access to the whole computer.

### Approval and incoming rules

Assistant operations require approval by default. Sending goes to Reply Review; other operations go to Pending Actions. Disabling approval for an operation lets the application attempt it directly. Use application receipts to determine success, not the AI's wording alone. Review drafts are editable and accept attachments.

Incoming rules match **body, subject, sender email or receiving mailbox** using equals / contains / does not contain. Actions include moving mail, saving originals, moving to Trash, downloading attachments and automatic replies. Multiple matching rules run in order; a successful move or Trash operation stops subsequent processing. Rules do not automatically replay against all old mail.

Even Reply to all skips automated mail, mailing lists, delivery reports, spam, self-addressed mail and noreply / no-reply / mailer-daemon / postmaster addresses to avoid reply loops.

Automatic replies can use AI or fixed custom text; custom text does not call AI. Notify before automatic reply queues a review; disabling it permits automatic sending. This setting is separate from assistant-operation approvals: **the app can send automatically when configured to do so**.

## Blocking, settings and data

- Sender allowlists / blocklists and spam policies control automatic summaries. “Use original content as the report for blocked emails” creates readable local original-mail reports without AI. Turning it off does not remove existing reports.
- Saving settings temporarily pauses active monitoring and then restores it; already-paused monitoring stays paused. Notifications, quiet hours, logs, historical analysis, diagnostic export and AI usage / cost records are available. Estimates are not provider invoices.
- Mailboxes support direct, system, HTTP CONNECT and SOCKS5 proxies. AI and webpage retrieval use different network paths; do not assume browser or mailbox proxy choices govern every request. Retain error stages, HTTP / SMTP / OS codes and application versions when reporting failures.
- In-app updates download and verify SHA256 before installation confirmation; installation can be deferred and downloads cancelled. Usage distinguishes provider-reported costs from estimates. Supported official DeepSeek / OpenRouter endpoints offer manual balance checks; account balance is not this app’s spending.
- Mac mailbox management provides batch connection tests and Keychain authorization access; operating-system prompts depend on current permissions and credential state.
- Simplified Chinese, English, Spanish and Chinglish are supported through bundled or downloadable language data. New reports follow the chosen language; existing reports and originals are not translated automatically.
- Credentials use macOS Keychain or Windows current-user protection. Mail, reports, attachments, drafts and conversations are primarily local. AI features send relevant inputs to your configured provider; public web retrieval contacts websites. Do not post secrets or private messages in issues.
- Uninstallers offer “Keep assistant conversations and workspace,” alongside separate report / configuration retention choices. **This does not preserve every Ask about email conversation.** Export important content first. Deleting local reports does not delete server mail; moving originals to mailbox Trash changes server mail.

## EML import/export and assistant notes

Choose Export email from a report context menu to save .eml, or use the same Batch actions item for multiple reports and select a directory. Exports use complete original messages, not AI reports. New messages cache exact originals; older records may be fetched read-only, with unverifiable items reported as failures. Batch exports avoid name collisions.

Import EML in Reply uses the file as a message template, retaining HTML, inline images and built-in attachments rather than attaching the .eml itself. Sender, recipient and subject use the reviewed values; original Cc/Bcc recipients are not automatically reused. Body edits update the template body. Incoming automatic replies also support EML templates, copied into an application-managed snapshot when rules are saved.

The workspace contains memory.md for long-term memory and agent.md for custom instructions. Edit them in AI Services → Assistant → Memory & instructions. Both load on the first and subsequent turns of new conversations and are sent to the selected AI; do not store credentials. agent.md is always included, without a per-turn switch. The + menu offers Forbid / Automatic / Require memory updates. Forbidden turns cannot change memory; required turns attempt a grounded update and report failure rather than claiming success.

Workspace migration includes both files and stops if the destination already contains conflicting notes. Concurrent edits require reload; oversized or invalid text can be repaired in the editor. Each file allows at most 32000 characters. Keeping the assistant workspace during uninstall keeps these files.

## Guides, verification and development

[Full guide](https://benson-yiyan.github.io/benson-mail-assistant/guide/en/) · [Windows setup](windows/README.en.md) · [Mac setup](macos/README.en.md) · [Windows development](windows/docs/DEVELOPMENT.md) · [Mac development](macos/docs/DEVELOPMENT.md)

Windows builds test packaged startup and relevant installation flows; release notes describe each release's actual verification scope. Offline and connection tests do not establish delivery for every provider. Attachment extraction depends on format, size, encryption and OCR quality.

Synthetic screenshots; appearance may differ from the current version:

![Windows reports](docs/images/windows.png)
![Mac reports](docs/images/macos.png)

[Privacy](https://benson-yiyan.github.io/benson-mail-assistant/privacy.html) · [Terms](https://benson-yiyan.github.io/benson-mail-assistant/terms.html) · [Report an issue](https://github.com/Benson-YiYan/benson-mail-assistant/issues)
