# Veloceve

> AI-assisted Review Board posting for `.xlsx` defect tickets — a Windows desktop app.

Veloceve is a WinUI 3 / .NET 8 desktop application that helps software
engineers triage defect tickets (Japanese: *障害票*) shipped as Excel
workbooks. It opens an `.xlsx` file, lets OpenAI draft a Review Board
review request from its contents (Title / Description / Test), and posts
the request — with the source workbook attached — to a Review Board
server. Optional email and Microsoft Teams notifications are fired when
configurable trigger keywords appear in the published request.

---

## Features

- 📄 **Workbook viewer** — open any `.xlsx` file and preview every
  worksheet with ClosedXML.
- 🤖 **AI suggestion** — *Suggest & Post (AI)* sends the full workbook
  to OpenAI and produces a structured review request following a
  user-supplied template (`[Title]` / `[Description]` / `[Test]`).
- 💬 **Free-form chat** — *Ask OpenAI* opens a chat dialog seeded with a
  snapshot of the active worksheet for ad-hoc questions.
- 🚀 **Review Board integration** — create a review request, upload the
  workbook as a file attachment, set summary / description / target
  groups / reviewers, and publish in one click.
- ✅ **Ship It!** — publish a 1R / 2R / 3R Ship It review against an
  existing review request, with an optional comment.
- 📧 **Email notifications** — send SMTP notifications to a recipient
  list when a published request matches any trigger keyword.
- 📣 **Microsoft Teams notifications** — post an Adaptive Card with
  @-mentions to a Teams Workflows / Power Automate incoming webhook.

---

## Requirements

- Windows 10 1809 (build 17763) or later (Windows 11 recommended).
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (for
  building from source).
- [Windows App SDK 1.5 / 2.x runtime](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads)
  on the target machine if you ship as a framework-dependent build.
- A Review Board server (tested against 5.x) with an API token for the
  posting account.
- An OpenAI API key (or any OpenAI-compatible endpoint such as Azure
  OpenAI) for the AI features.

---

## Getting started

### 1. Clone and build

```powershell
git clone https://github.com/freyWylfred/Veloceve.git
cd Veloceve
dotnet build Veloceve.slnx -c Release
```

To run from Visual Studio, open `Veloceve.slnx`, select the
`Veloceve` project, choose an `x64` / `x86` / `ARM64` configuration,
and press <kbd>F5</kbd>.

### 2. Configure

Copy the sample config file next to the executable and edit it:

```powershell
Copy-Item Veloceve\config.ini.sample Veloceve\config.ini
```

`config.ini` is excluded from version control via `.gitignore`, so your
secrets stay on your machine. The application searches for `config.ini`
in this order:

1. Beside the running executable (`AppContext.BaseDirectory`).
2. The current working directory.

#### Minimal configuration

```ini
[openai]
ApiKey=sk-...
Model=gpt-4o-mini

[reviewboard]
ServerUrl=https://reviews.example.com
Username=alice
ApiToken=rb_token_...
Repository=
TargetGroups=backend-team,qa
TargetPeople=
```

See `config.ini.sample` for the full set of supported keys.

### 3. (Optional) Provide a review-request template

Veloceve will prompt OpenAI to fill in the structure declared in your
template file. Two layouts are supported:

- **Single file** — point `[template] Path` at a file containing
  `[Title]` / `[Description]` / `[Test]` sections.
- **Per-section files** — set any of `TitlePath`, `DescriptionPath`,
  `TestPath`. If `Path` is a directory, those relative names are
  resolved beneath it.

UNC paths (`\\server\share\template.txt`) are supported so a team can
share a single canonical template.

A starter `review-template.txt` ships with the application.

---

## Usage

1. **Open xlsx…** — pick the defect ticket workbook.
2. **Ask OpenAI** *(optional)* — chat about the active sheet.
3. **Suggest & Post (AI)** — let OpenAI draft a review request. Edit
   the dialog as needed (summary, description, repository, review
   groups, reviewers) and submit. The workbook is attached and the
   draft is published.
4. **Post to Review Board** — same as above but without AI assistance.
5. **Ship It!** — publish a 1R / 2R / 3R Ship It review on an existing
   review request id.

When a published request contains any `[notification] TriggerKeywords`
or `[teams] TriggerKeywords`, the corresponding email / Teams card is
sent automatically.

---

## Project layout

```
Veloceve/
├── Veloceve.slnx              # solution
├── README.md
├── LICENSE
├── CHANGELOG.md
├── .gitignore
└── Veloceve/                  # main project
    ├── App.xaml(.cs)
    ├── MainWindow.xaml(.cs)
    ├── AppConfig.cs           # config.ini loader
    ├── OpenAIClient.cs        # OpenAI Chat Completions client
    ├── OpenAIChatDialog.cs    # "Ask OpenAI" dialog
    ├── ReviewBoardClient.cs   # Review Board Web API client
    ├── ReviewBoardPostDialog.cs
    ├── ShipItDialog.cs
    ├── ReviewTemplateLoader.cs
    ├── NotificationService.cs # SMTP email notifier
    ├── TeamsNotifier.cs       # Teams Adaptive Card notifier
    ├── review-template.txt    # default prompt template
    ├── config.ini.sample      # commit-safe configuration template
    └── Veloceve.csproj
```

---

## Security notes

- **Never commit `config.ini`.** It contains your OpenAI API key,
  Review Board API token, SMTP password, and Teams webhook URL. The
  repository's `.gitignore` already excludes it; treat the sample
  file as the only file safe to share.
- If a key has ever been committed, **revoke it immediately** in the
  upstream provider's dashboard and issue a fresh one.
- The app uses HTTPS for all OpenAI and Review Board traffic. Teams /
  SMTP transport security follows your endpoint configuration.

---

## Third-party notices

Veloceve depends on the following open-source packages:

| Package | License |
| --- | --- |
| [ClosedXML](https://github.com/ClosedXML/ClosedXML) | MIT |
| [Microsoft.WindowsAppSDK](https://github.com/microsoft/WindowsAppSDK) | MIT |
| [Microsoft.Windows.SDK.BuildTools](https://www.nuget.org/packages/Microsoft.Windows.SDK.BuildTools) | MIT |

Each package retains its own copyright; refer to the linked
repositories for full license text.

---

## Contributing

Bug reports and pull requests are welcome at
<https://github.com/freyWylfred/Veloceve/issues>.

1. Fork the repository and create a feature branch.
2. Run `dotnet build Veloceve.slnx` to ensure it compiles cleanly.
3. Open a pull request describing the change and the testing
   performed.

---

## License

This project is licensed under the [MIT License](LICENSE) — see the
`LICENSE` file for details.
