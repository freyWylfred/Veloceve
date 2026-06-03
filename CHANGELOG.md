# Changelog

All notable changes to this project are documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.0] - 2026-06-03

### Added
- Initial public release.
- WinUI 3 desktop app (.NET 8, Windows 10/11) for triaging defect tickets
  delivered as `.xlsx` workbooks.
- Open and preview every worksheet of an `.xlsx` workbook with ClosedXML.
- "Ask OpenAI" free-form chat dialog with optional worksheet snapshot.
- "Suggest & Post (AI)" flow: sends the workbook contents to OpenAI and
  drafts a Review Board review request (Title / Description / Test) using a
  configurable template (`review-template.txt` or per-section files via
  `[template] TitlePath`, `DescriptionPath`, `TestPath`).
- "Post to Review Board" dialog to manually create a review request and
  attach the source `.xlsx` file.
- Default reviewers: read `TargetGroups` and `TargetPeople` from
  `[reviewboard]` in `config.ini`, editable per-post in the dialog, and
  forwarded to Review Board as `target_groups` / `target_people`.
- "Ship It!" dialog to publish a 1R / 2R / 3R Ship It review on an existing
  review request.
- Email notification on trigger keyword match (`[notification]` + `[smtp]`).
- Microsoft Teams Adaptive Card notification with @-mentions
  (`[teams]` incoming webhook).
- MIT license.

### Security
- `config.ini` is excluded from version control via `.gitignore`. Use
  `config.ini.sample` as a starting point and keep secrets local.
