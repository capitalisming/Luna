# Export formats

Both files come from one `DiagnosticReport` and hold the same values. `SaveAsync` writes the text that the preview already has, as UTF-8 without a byte order mark and with LF line ends.

- **JSON** for tools. Follows [the schema](diagnostic-report.schema.json).
- **Markdown** for GitHub issues. Headings and tables, `unavailable` for a missing value. Values are escaped for tables.

The user chooses the file. Luna writes a draft in the same folder and replaces the chosen file once the draft is complete, so a failed or cancelled export leaves an old file unchanged.
Results are `Saved`, `Cancelled`, `AccessDenied` and `Failed`. The path is not part of the report or of the result.

Examples are in [examples](examples). `unknown-usb-device` and `bluetooth-device` are **synthetic** and say so in the `origin` field and at the top of the Markdown file.
