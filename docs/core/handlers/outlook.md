# Outlook Configuration

Sends, reads and replies to email and downloads attachments, talking directly to a mail server over SMTP and IMAP (MailKit). HandlerType `Outlook`. Runs on any OS and does not need Outlook installed; it needs a mail account the client can log in to. For automating the Outlook desktop application on Windows, use `Outlookv2`.

## Commands

The Command is matched case-insensitively.

| Command | Effect |
| --- | --- |
| `reply` | Replies to an email in INBOX (IMAP), sends the reply over SMTP and marks the original read. |
| `read` | Marks an email in INBOX read (IMAP). |
| `download` | Saves an attachment from an email in INBOX to a folder and marks the email read. |
| anything else | Sends a new email over SMTP. `create` and `send` are the usual values; an empty or unknown Command also sends. |

## CommandArgs

### Sending (`create`, `send` or any other Command)

Exactly 8 entries are required; any other count makes the event fail with an error.

| Index | Field | Value |
| --- | --- | --- |
| 0 | From | A literal email address the account is allowed to send as. `CurrentUser` is not resolved and is sent as is. |
| 1 | To | See recipients below. |
| 2 | Cc | See recipients below. |
| 3 | Bcc | See recipients below. |
| 4 | Subject | Literal text, or `random` for a subject from `email-content.csv`. |
| 5 | Body | Literal text, or `random` for a body from `email-content.csv` (the same record as a random subject) followed by `emails-footer.txt`. |
| 6 | Body type | `HTML`, `RTF`, or anything else (e.g. `PlainText`) for plain text. |
| 7 | Attachments | Comma-separated file paths, or `""`. Files that do not exist are skipped. |

Recipients (To, Cc, Bcc):

- `random`: addresses picked from `emails-domain.json`, plus 0 or more addresses from `emails-outside.json` (`RecipientsOutsideMin`/`RecipientsOutsideMax`).
- `random:a@example.com,b@example.com`: addresses picked from the given list.
- `a@example.com,b@example.com`: all of these addresses. Separate with commas only, no spaces; invalid addresses are dropped.
- `""`: no recipients.

For every field the client first draws a recipient count from the `Email` section of `application.json` (`RecipientsToMin`/`RecipientsToMax`, `RecipientsCcMin`/`RecipientsCcMax`, `RecipientsBccMin`/`RecipientsBccMax`; Min and Max both included, so 1/3 gives 1, 2 or 3). For `random` that many addresses are picked (duplicates possible). For an explicit list all addresses are used, but if the drawn count is 0 the field is left empty. With the shipped defaults (To 1/3, Cc 0/2, Bcc 2/2) Cc is empty about a third of the time even when you list addresses, and `random` always adds two Bcc recipients.

### `reply`

| Index | Value |
| --- | --- |
| 0 | Sender address. If it is not a valid address, `username` is used. |
| 1–7 | Ignored. Keep them as placeholders if you use 8 and 9. |
| 8 | Optional: text the subject contains (case-insensitive). |
| 9 | Optional: text the sender contains, or `""` for any sender. Only used with 8. |

Without index 8 (or with it empty) the oldest unread email is used, and index 9 is ignored; if none is unread, nothing happens. With index 8 the most recently received matching email is used, read or unread; if none matches, nothing is sent and an error is reported.

The reply goes to the original's Reply-To address (or From if there is none), with subject `RE: <original subject>` and a plain-text body: a random line from `email-reply.csv`, then the original text quoted with `> `.

### `read`

| Index | Value |
| --- | --- |
| 0 | Optional: text the subject contains (case-insensitive). |
| 1 | Optional: text the sender contains, or `""` for any sender. Only used with 0. |

Without index 0 (or with it empty) the oldest unread email is marked read, and index 1 is ignored; if none is unread, nothing happens. With index 0 the most recently received matching email is used, read or unread; if none matches, an error is reported.

### `download`

| Index | Value |
| --- | --- |
| 0 | Text the subject contains (case-insensitive). The most recently received matching email is used, read or unread. `""` matches any email. |
| 1 | Text the sender contains, or `""` for any sender. |
| 2 | The attachment's file name (case-insensitive), or `*` for the first attachment. |
| 3 | Destination folder, e.g. `%USERPROFILE%\Downloads` or `$HOME/Downloads`. `%VAR%` and `$VAR` are expanded and the folder is created if missing. |
| 4 | Optional: `open` (any case) then starts the saved file with the program the operating system associates with it; an executable runs. |

Only the attachment's file name is used, and an existing file is never overwritten: ` (1)`, ` (2)`… is added instead. If no email or attachment matches, an error is reported.

## HandlerArgs

| Key | Type | Default | Effect |
| --- | --- | --- | --- |
| `smtp-host` | string | none (required) | SMTP server. If missing, an error is reported and no event runs; with `Loop` true the handler checks again every second. |
| `smtp-port` | int | `587` | SMTP port. |
| `smtp-use-ssl` | bool | `true` | `true` uses STARTTLS; `false` uses no encryption. Implicit TLS (port 465) is not supported. |
| `imap-host` | string | `smtp-host` | IMAP server for `read`, `reply` and `download`. |
| `imap-port` | int | `993` | IMAP port. |
| `imap-use-ssl` | bool | `true` | `true` uses implicit TLS (port 993); `false` connects unencrypted (port 143). |
| `username` | string | `""` | Login for both SMTP and IMAP. |
| `password` | string | `""` | Password for both SMTP and IMAP. |
| `delay-jitter` | int | `0` | Varies DelayAfter by ± this percentage (0–50; other values mean 0). |

A value that cannot be parsed becomes `false` (bools) or `0` (ports).

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Outlook",
      "HandlerArgs": {
        "smtp-host": "mail.example.com",
        "smtp-port": 587,
        "smtp-use-ssl": true,
        "imap-host": "mail.example.com",
        "imap-port": 993,
        "imap-use-ssl": true,
        "username": "user@example.com",
        "password": "<password>",
        "delay-jitter": 25
      },
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": true,
      "TimeLineEvents": [
        {
          "Command": "create",
          "CommandArgs": ["user@example.com", "random", "random", "", "random", "random", "PlainText", ""],
          "DelayBefore": 0,
          "DelayAfter": 900000
        },
        {
          "Command": "create",
          "CommandArgs": ["user@example.com", "boss@example.com", "", "", "Weekly report", "Report attached.", "PlainText", "C:\\Users\\Public\\Documents\\report.docx"],
          "DelayBefore": 0,
          "DelayAfter": 900000
        },
        {
          "Command": "read",
          "CommandArgs": [],
          "DelayBefore": 0,
          "DelayAfter": 300000
        },
        {
          "Command": "reply",
          "CommandArgs": ["user@example.com", "", "", "", "", "", "", "", "Invoice", "boss@"],
          "DelayBefore": 0,
          "DelayAfter": 900000
        },
        {
          "Command": "download",
          "CommandArgs": ["Invoice", "boss@", "invoice.pdf", "%USERPROFILE%\\Downloads"],
          "DelayBefore": 0,
          "DelayAfter": 900000
        }
      ]
    }
  ]
}
```

## Notes

- DelayBefore and DelayAfter are in milliseconds: a number, or `{"random": true, "min": 1000, "max": 5000}`. A string counts as 0. `delay-jitter` applies to DelayAfter only.
- `random` subjects, bodies and recipients need `email-content.csv`, `emails-domain.json` and `emails-outside.json` in the client's config folder; `reply` uses `email-reply.csv` (an empty reply line if it is missing).
- An error in one event is reported and the handler continues with the next event.
