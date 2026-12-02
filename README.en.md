# Email Assistant

[简体中文](README.md) · [Español](README.es.md) · [Download](https://github.com/Benson-YiYan/benson-mail-assistant/releases/latest)

Turn each new email into six sections: **notice, sender, summary, actions, attachment contents and a suggested reply**.

Native Windows and Mac interfaces, multiple mailboxes and your choice of AI. **Checks without new mail do not call AI. After a check fails, the service keeps running; choose Check now or wait for the next scheduled check to retry. Replies are never sent automatically.**

## Download

Download an installer from the [latest release](https://github.com/Benson-YiYan/benson-mail-assistant/releases/latest). You do not need the source code or a terminal.

| Computer | Package | Requirements |
| --- | --- | --- |
| Windows x64 | `BensonMail-Windows-x64-Setup-….exe` | Windows 10 / 11 |
| Apple silicon Mac | `BensonMail-Mac-AppleSilicon-….dmg` | macOS 14+ |
| Intel Mac | `BensonMail-Mac-Intel-….dmg` | macOS 14+ |

Windows and Mac packages in one release may have different version numbers. Verify downloads using `SHA256SUMS.txt`.

- **Windows:** run Setup and choose the installation folder and shortcuts. Existing installations can be upgraded in place.
- **Mac:** open the matching DMG and drag the app into Applications. Check your processor in About This Mac.
- Windows Setup checks .NET 8 and Windows App Runtime 1.8 (WinUI 3), asks for confirmation before downloading missing components, shows actual transfer progress in a responsive window with cancellation, and reuses compatible installations. Mac includes its required runtime. Neither platform requires Python or Homebrew setup.
- Installers are not publisher code-signed, and the Mac app is not Apple-notarized. Verify the download source and follow the operating system's approval controls if prompted.

## Get started

1. **Connect a mailbox.** Choose a preset and sign in on the provider’s official page. Gmail browser sign-in uses the Gmail API and does not require IMAP. Outlook/Microsoft 365 and other IMAP providers need IMAP enabled. Users do not register OAuth apps or enter client IDs, secrets, tenants or tokens. Other providers may require an app password or authorization code. A setup guide is available in the app.
2. **Choose AI.** Configure a Chat Completions-compatible API base URL, key and model, or use your installed and configured Codex / DeepSeek Harness. Harness is not bundled, and no free AI service is included. API mode does not require Codex.
3. **Choose a report folder and start monitoring.** Checks default to 60 seconds and can be customized. Empty checks do not call AI.

**A newly added mailbox's first check records a starting point; it does not analyze your entire old inbox.** After that, monitoring catches up on messages received while paused or powered off, provided they remain in scope. Mailbox settings keep the selected folder and add an optional Read all mail folders switch for every selectable folder exposed by the provider.

## Features

- Multiple mailboxes, provider presets and custom IMAP host, port and encryption; choose one folder per account or enable reading all selectable folders.
- Six-section Markdown reports, with legacy TXT viewing support.
- Custom summary prompts and one combined report from previously read emails, including messages from different mailboxes.
- Reports organized by receiving mailbox, date and sender; optional Report tree browsing alongside the flat list.
- Local search across message bodies, senders and attachment names; date, sender and attachment filters.
- Simplified Chinese, English and Spanish interfaces and new reports; existing reports remain unchanged.
- Tray/menu bar operation, configurable intervals and report locations.
- In-app update downloads: when several sources are available, bounded speed probes select a faster route; network failures try another source. SHA256 is verified before installation. Uninstall can retain settings and reports.

Attachment analysis depends on extractable text; scanned images and encrypted documents may not be readable. Search covers locally saved mail data and reports, not your entire remote inbox.

### Report folders and Report tree

Choose a report root in General settings, for example `Documents/Mail`. Reports use this structure:

```text
Mail/
└── 123@456.com/
    └── 2026-10-21/
        └── From 234@567.com/
            └── example-11-53.md
```

The first folder identifies the added mailbox that received the message. Dates and filename times use Beijing time; sender folders use email addresses. Unknown receiving accounts and senders use `unknown-account` and `From unknown-sender`, respectively. Characters unsuitable for filenames are safely replaced.

Enable Report tree in Mail reports to browse mailbox → date → sender → report. Disable it to return to the flat list. Changing the view does not change where files are saved.

Report folders contain report files only. Original message data and JSON indexes stay in the application's own data folder; indexes stored beside reports by older versions move there automatically. No manual cleanup is needed. Keeping reports during uninstall also retains this internal data so that reading original messages and asking questions can continue after reinstalling.

## Screenshots

Screenshots show synthetic test messages, not real user mail.

![Windows report view](docs/images/windows.png)

![Mac report view](docs/images/macos.png)

## Data and limitations

Your selected AI service receives message text and readable attachment text. Choose a service suitable for that data. Credentials use operating system protection; never include credentials or private messages in issues. AI connection tests may use provider credits.

Gmail and Outlook/Microsoft 365 use browser OAuth sign-in with automatic renewal; users do not enter tokens or OAuth app details. Gmail uses `gmail.readonly` to read mail and `gmail.send` to send replies only after confirmation. Outlook uses IMAP to receive mail and SMTP to send replies; Microsoft work/school accounts may require administrator approval. Windows installer/update flows were tested on a GitHub Windows runner. Intel Mac tests ran under Rosetta, not on physical Intel hardware. Google permission verification is pending; an unverified-app warning and the current OAuth user cap may apply. Gmail content is not sent to AI by default. Before using AI features with Gmail, enable the per-mailbox consent switch; turning it off blocks future transfers.

## Guides and development

| Platform | User guide | Build and test |
| --- | --- | --- |
| Windows | [English](windows/README.en.md) / [中文](windows/README.md) / [Español](windows/README.es.md) | [Development](windows/docs/DEVELOPMENT.md) |
| Mac | [English](macos/README.en.md) / [中文](macos/README.md) / [Español](macos/README.es.md) | [Development](macos/docs/DEVELOPMENT.md) |

Source lives in `windows/` and `macos/`. Public build adaptations may differ from the commits used for the verified downloadable packages; release notes identify their versions and test scope.

[Report a problem](https://github.com/Benson-YiYan/benson-mail-assistant/issues) with your OS version, app version and sanitized error details.

If this little secretary saves you time, a ⭐ is welcome.

## Languages and language packs

The interface, installer and uninstaller support **Simplified Chinese, English and Spanish**. First use selects Chinese for Chinese system languages, Spanish for Spanish system languages and English otherwise. You can change it in General settings. Windows Setup offers **Download Simplified Chinese**, **Download English** and **Download Spanish**.

Only installed language packs can be used. Choosing a missing language asks “You have not downloaded this language. Download it now?” Confirm to download; cancelling or a failed download keeps the current language. New reports use the selected language with the same six analysis requirements; existing reports are not translated. The product name is **Email Assistant** in English and **Asistente de correo electrónico** in Spanish.

## Mailbox proxies

Each mailbox can use Direct, System proxy, HTTP CONNECT or SOCKS5. In mailbox settings, open Advanced connection and proxy options; start v2rayN or your proxy app and use its actual listening host, port and protocol. Save and test before resuming monitoring. A failed proxy never silently switches to Direct. The setting covers Gmail API, OAuth requests, and other providers’ IMAP/SMTP connections, not AI API traffic. PAC scripts and authenticated proxies are not supported.

## Update distribution / 更新分发

Stable manifest: [`distribution/manifest.json`](distribution/manifest.json). Source, documentation, language packs and installers are maintained in this repository: [Benson-YiYan/benson-mail-assistant](https://github.com/Benson-YiYan/benson-mail-assistant). Platform packages remain separate assets in the same release.

The legacy update address `benson-mail-updates/main/manifest.json` remains available. The update server synchronizes the same manifest there so older versions can continue checking for and downloading updates. The separate `benson-mail-updates` repository contains only this compatibility entry. If an update check fails, a “Download the latest version from GitHub” button appears. Installing over the existing version preserves mailbox and AI settings and reports.

## MailAgent

Ask MailAgent to find or read messages directly. When no mailbox is specified, it can search message bodies across configured accounts that are allowed to send content to AI; an explicit selection limits access to those accounts. Gmail still follows each account’s AI-consent switch. You can also select specific emails or upload files to discuss. The Require/Forbid controls for web search, workspace references and file generation constrain that turn. For troubleshooting, ask MailAgent to check the runtime logs; it can use the app’s retained records and available diagnostics on follow-up questions.

When asking MailAgent to send an email, name the files to attach. You can also ask it to save a selected email original, report, or upload to the workspace. If approval is enabled, mail drafts go to Reply Review and other actions go to Pending Actions. Manage credentials, connection destinations, and MailAgent’s own settings manually.

## Summarize again and ask about an email

Select a report and choose Summarize again to regenerate all six sections in the current interface language. A failed attempt preserves the previous report. The saved email index provides the original message; older reports without that index show an explanation.

Ask about this email supports follow-up questions and additional files selected with the file picker. Each email has its own saved conversation that can be reopened. Factual answers use the original email and readable original attachments. Conversation is included, but generated reports, previous answers and compressed summaries are not factual evidence. Long conversations compress earlier turns into a summary while keeping recent messages, with a compression indicator. Compression is not word-for-word preservation; the complete conversation remains locally saved. Quote and verify critical figures or wording. Internal source labels are kept out of reports and chat answers.

Automatic, historical, regenerated and multi-email summaries no longer use a fixed 60,000-character context cap; when the provider advertises a model window, preflight checks use a token budget with room reserved for the answer. Unknown limits are left to the provider; default chat estimates only trigger earlier-message compression and do not impose a hard cap on the original email or current question. File extraction, individual questions, request transport and local history still have their own resource limits; incomplete extraction is disclosed.

These actions call your configured AI and may incur charges. Supplementary files are read only for text extraction; unreadable or oversized files cause an explicit error. No emails are sent. Conversation history is stored in local application data. Uninstalling removes it even when mailbox and AI settings are retained; copy any conversations you need before uninstalling.

## Sender rules and spam

Under **Mailbox & checks** (Mac) or **Email and checks** (Windows) → Block emails, choose a blacklist or whitelist. Blacklisted senders are skipped; a whitelist summarizes only listed senders. An empty whitelist skips all new emails. Rules apply to every configured mailbox and match complete sender addresses without case sensitivity. Add, select in bulk, or remove addresses.

“Do not summarize spam (some providers may not support this)” uses explicit server flags, spam headers or the configured spam-folder names. Defaults are `Spam`, `Junk`, `Junk Email`, `Junk E-mail`, `[Gmail]/Spam`, `垃圾邮件` and `垃圾箱`; all are enabled by default. Uncheck a name to disable it while keeping it in the list. Use its Remove button or bulk delete to remove it, or restore defaults. Checked names match in full, case-insensitively, across all added accounts; an ordinary folder with the same name will also be skipped, so remove that entry to avoid a false positive. Only folders actually read by the app are checked. Providers that expose no spam indicators cannot be recognized. The option is off by default.

All skipped emails, including those skipped by spam rules, stay in the same local Skipped mail list and are grouped by sender. Summarize one or several with the current language and AI settings. This is a one-time override and does not change the rules; failures keep the records. Delete record removes only the local record, never the original email. Rules apply to newly checked messages and do not remove existing reports.

To keep skipped messages visible in “Mail reports”, enable “Use blocked email originals in Mail Reports” and save the blocking settings. Messages skipped by sender or spam rules will then create a readable local original-email report; this does not call AI or change the original message in the mailbox. The option is off by default. Reports use the current interface language and include the sender, recipient, subject, date, receiving mailbox, body and attachment names. Turning it off stops reports for newly skipped messages; existing reports are not deleted automatically.

Drag the divider between the report and the email conversation to resize both areas.

## New workflows and reliability improvements

- **Reply drafts:** choose tone, language and instructions, then edit the recipient, subject and body before saving locally or copying. The app never sends the draft automatically.
- **Enhanced attachment reading:** images and scanned PDFs first use native local OCR; extracted text then goes to the selected AI. System language support, file limits and recognition quality apply. Unreadable content is reported, and recognition is not guaranteed.
- **Older-mail processing:** on Mac, open **Mailbox & checks → Summarize older mail**; on Windows, open its card under **Email and checks**. Select a mailbox and date range, then preview the message list. Search by subject or sender. **Select all** and **Select none** apply to every candidate; **Select all current search results** selects only matches and keeps selections outside the search. You can also adjust messages individually. **Apply mail blocking rules** is on by default and includes sender blocklist/allowlist plus Do not summarize spam; the preview shows how many messages are skipped. Turn it off to include all unsummarized mail in this run without changing saved rules. Confirming queues processing and may incur AI charges.
- **Summary prompts and multi-email summaries:** set a custom prompt on **AI Service** and save it with that page. It adds guidance while the app keeps its email-safety requirements and six-section report structure. On **Mail reports**, select at least two previously read emails, including emails from different mailboxes, and confirm to send their originals and readable attachment text to the current AI for one combined report. Its filename joins the email subjects in selection order with commas and is saved under `全部邮箱/多选总结/YYYY-MM-DD/`; Report tree shows this under All mailboxes → Multi-summary → date. The filename stem is capped at 64 characters and ends in `-` when truncated. AI charges may apply.
- **Sources and continuous questions:** inspect saved original mail, attachment extraction and reading limitations. Questions use the original message and readable original attachments as factual evidence; generated reports and earlier AI replies do not replace originals. Missing sources for older mail are reported.
- **Notifications and quiet hours:** system notifications can be paused independently of monitoring. Quiet hours, including overnight periods, keep checking mail and saving reports.
- **Diagnostics:** manually export sanitized operational information for troubleshooting, excluding keys, message bodies, attachments and chat contents.
- **One Save per settings page:** mailbox, AI and General settings stage edits until their page Save. Leaving a page with unsaved edits asks for confirmation. Language, report folder and login startup are managed in General settings.
- **Windows update downloads:** General settings is a separate page. Later dismisses the download dialog while progress continues in the background; only explicit cancellation stops it. Interrupted downloads support retry/resume, package size and SHA256 are verified, and installation still requires your action.

| Complete guides | 简体中文 | English | Español |
| --- | --- | --- | --- |
| Mac | [中文](macos/Resources/Quick-start-zh.txt) | [English](macos/Resources/Quick-start-en.txt) | [Español](macos/Resources/Quick-start-es.txt) |
| Windows | [中文](windows/docs/Quick-start-zh.txt) | [English](windows/docs/Quick-start-en.txt) | [Español](windows/docs/Quick-start-es.txt) |

## Complete feature and settings guide

Step-by-step entry points for every feature and setting:

- [Mac](macos/Resources/Quick-start-en.txt)
- [Windows](windows/docs/Quick-start-en.txt)

## Cost sources and account balances

Open **AI Service → View usage records** to see input/output tokens, upstream-reported costs, local estimates and the number of calls covered by each source. Upstream costs take precedence per call; those calls are excluded from local estimates. Missing costs are estimated from saved rates and token usage, or shown as Unknown when the required data is absent. Currencies are kept separate; historical records are not guessed or repriced.

Official OpenRouter `usage.cost` is recorded in USD. Compatible APIs must explicitly return `usage.cost` with `cost_currency`, or a cost object containing `amount` and `currency`. Other providers continue to use estimates. An upstream-reported amount is not a substitute for the final bill.

Query account balance runs only when clicked, supports official DeepSeek and OpenRouter endpoints, and does not generate AI content. Balances belong to the entire provider account and may include other applications; balance changes cannot be attributed to this app. OpenRouter balance queries require management permissions, so a normal inference key may be refused. Do not replace an inference key with a management key merely to query balances. A failed query is not displayed as a zero balance.

After an update downloads and passes SHA256 verification, the app asks whether to install and restart. Choosing Later keeps the verified package for installation without downloading again.

Email questions: AI replies are rendered as Markdown, including headings, paragraphs, nested lists, block quotes, tables, code blocks, links and common inline formatting.

When troubleshooting, copy the full error. Where available, error messages and runtime logs retain the failing stage, HTTP status, provider error codes, and system error codes. Credentials are excluded.

## Windows features

Historical-mail summaries include mailbox and date selection, subject/sender search, individual selection, Select all, Select none and Select all current search results. Mail rules are enabled by default. Candidates scroll separately while counts remain visible.

Reports offer original-email viewing and copying. Replies support a saved sender mailbox and a full recipient/subject/body review before confirmed SMTP delivery. Chat supports restoring saved conversations and removing individual extra attachments. Known-sender filters, runtime records and expanded tray commands are available.

Chinglish is an additional, bundled interface language available in General settings. English words are rendered as playful Chinese sounds separated by middle dots, for example 喵·瑞泼特斯. Interface labels, guides and newly generated AI email summaries use these sounds, including automatic, historical, regenerated and multi-email summaries. Markdown, addresses, links, paths, filenames, code, dates and numbers are preserved. Copyable reply drafts retain the incoming message language. Original mail and existing reports are preserved; email chat still uses normal English.
