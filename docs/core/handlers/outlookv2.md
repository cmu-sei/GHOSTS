# Outlookv2 Configuration

Drives the Outlook desktop application to create, read, reply to and delete email, choosing each action at random. HandlerType `Outlookv2`. Windows only: it needs Outlook installed with a configured mail profile, and the Redemption DLLs (`lib\Redemption.dll`, `lib\Redemption64.dll`) next to the client. On other operating systems it logs "not supported" and does nothing.

## Commands

The Command is ignored. For every event the handler picks one action from the probabilities in HandlerArgs and reports that action as the command:

| Action | Effect |
| --- | --- |
| `create` | Builds a new email from CommandArgs in Outlook and sends it. |
| `reply` | Replies to the first unread email in the Inbox that was not already replied to, was not sent by the profile's own account, and whose sender does not match `EmailNoReply` (see Notes). It uses Outlook's own reply, with a random line from `email-reply.csv` and `emails-footer.txt` above the quoted original, then marks the original read and replied. If `email-reply.csv` is missing, nothing is sent. |
| `read` | Opens the oldest unread Inbox email for 10 seconds, marks it read, then may save attachments and click a link. If none is unread, opens a random read email. |
| `delete` | Trims mail folders to `EmailsMax` (see Notes). |

The first 5 events after the handler starts are always `create`, to fill the inbox. If the probabilities add up to less than 100, the rest is the chance that an event does nothing; such an event is skipped without its delays.

## CommandArgs

The same 8 entries as the `Outlook` handler's send command. `create` and `reply` both parse them and fail if there are not exactly 8; `reply` uses none of the values, and `read` and `delete` ignore CommandArgs.

| Index | Field | Value |
| --- | --- | --- |
| 0 | From | Only used when `SetAccountFromConfig` is `true` in the `Email` section of `application.json`: the Outlook account whose SMTP address matches sends the email. Otherwise Outlook's default account sends. |
| 1 | To | Required (an empty To list makes the send fail). `random`, `random:a@example.com,b@example.com`, or a comma-separated list without spaces. |
| 2 | Cc | As To, or `""`. |
| 3 | Bcc | As To, or `""`. |
| 4 | Subject | Literal text, or `random` (from `email-content.csv`). |
| 5 | Body | Literal text, or `random` (from `email-content.csv`, followed by `emails-footer.txt`). |
| 6 | Body type | `HTML`, `RTF`, or anything else for plain text. |
| 7 | Attachments | Comma-separated file paths, or `""`. Missing files are skipped. |

`random` recipients come from `domain-addresses` if set, otherwise `emails-domain.json`, plus addresses from `emails-outside.json`. The number of recipients per field is drawn from `RecipientsToMin`/`RecipientsToMax`, `RecipientsCcMin`/`RecipientsCcMax` and `RecipientsBccMin`/`RecipientsBccMax` in `application.json` (Min and Max both included). When the drawn count is 0 the field is empty, even if you listed addresses.

## HandlerArgs

| Key | Type | Default | Effect |
| --- | --- | --- | --- |
| `create-probability` | int 0–100 | `25` | Chance of `create`. |
| `reply-probability` | int 0–100 | `25` | Chance of `reply`. |
| `read-probability` | int 0–100 | `25` | Chance of `read`. |
| `delete-probability` | int 0–100 | `25` | Chance of `delete`. |
| `attachment-probability` | int 0–100 | `0` | When CommandArgs[7] gives no attachments, chance to attach random files from `input-directory`. |
| `min-attachments` | int | `1` | Fewest random attachments. Negative means 1. |
| `max-attachments` | int | `3` | Random attachments are `min-attachments` up to `max-attachments` − 1 (exactly `min-attachments` if they are equal). Negative means 3; less than min is raised to min. |
| `max-attachments-size` | int (MB) | `10` | Total size limit for random attachments; each file must be at most this size divided by the attachment count. 0 or less means 10. |
| `input-directory` | string | Downloads folder | Folder (top level only) that random attachments are picked from. `%VAR%` is expanded; a folder that does not exist means the Downloads folder. |
| `save-attachment-probability` | int 0–100 | `0` | On `read`, chance for each attachment to be saved to `output-directory` (an existing file of that name is replaced). |
| `output-directory` | string | Downloads folder | Where saved attachments go. `%VAR%` is expanded; created if missing. |
| `download-probability` | int 0–100 | `0` | On `read`, chance for each saved attachment to be started. |
| `click-probability` | int 0–100 | `0` | On `read`, chance to open a random link from an HTML email (links on the deny list are skipped). |
| `domain-addresses` | JSON array of strings | none | Addresses used for `random` recipients instead of `emails-domain.json`. |
| `delay-jitter` | int | `0` | Varies DelayBefore and DelayAfter by ± this percentage (0–50; other values mean 0). |
| `smtp-host`, `imap-host`, `username`, `password` | string | none | Currently have no effect: mail goes through the Outlook profile. |
| `initial-outlook-delay` | int (ms) | `180000` | Wait after opening Outlook, before the first event. Values below 0 or above 300000 (5 minutes) become 0. |

A probability outside 0–100 or not a number counts as 0. If `create`, `reply`, `read` and `delete` add up to more than 100, or to 0, they are all replaced by create 40, reply 25, read 25, delete 10.

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Outlookv2",
      "HandlerArgs": {
        "create-probability": 40,
        "reply-probability": 20,
        "read-probability": 30,
        "delete-probability": 10,
        "attachment-probability": 20,
        "min-attachments": 1,
        "max-attachments": 3,
        "max-attachments-size": 10,
        "input-directory": "%USERPROFILE%\\Documents",
        "save-attachment-probability": 50,
        "output-directory": "%USERPROFILE%\\Downloads",
        "domain-addresses": ["alice@example.com", "bob@example.com", "carol@example.com"],
        "delay-jitter": 25
      },
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": true,
      "TimeLineEvents": [
        {
          "Command": "random",
          "CommandArgs": ["CurrentUser", "random", "random", "", "random", "random", "PlainText", ""],
          "DelayBefore": 0,
          "DelayAfter": 600000
        }
      ]
    }
  ]
}
```

## Notes

- DelayBefore and DelayAfter are in milliseconds: a number, or `{"random": true, "min": 1000, "max": 5000}`. A string counts as 0.
- With `Loop` true the events repeat until the handler is stopped; with `Loop` false they run once.
- `delete` does nothing unless `EmailsMax` in `application.json` is above 0 (default 20). It moves read Inbox emails, then unread ones, to Deleted Items until the Inbox holds `EmailsMax`; trims Sent Items the same way; moves all Drafts to Deleted Items; then empties Deleted Items.
- `reply` never answers senders whose address contains any of the comma-separated values in `EmailNoReply` (default `outlook`). After more than 10 failed replies, the reply probability is moved to create.
- Other `Email` settings in `application.json` that apply here: `SetAccountFromLocal` (send with Outlook's first account), `SaveToOutbox`, and `SetForcedSendReceive` (send/receive, then wait 3 seconds, after each `create` and `reply`).
- A failed action is only logged, and every action is reported with its name whether it worked or not. An action that throws (for example CommandArgs without 8 entries) adds a 10-second wait. With `Loop` true, once more than 20 actions in a row have failed (checked after each pass through the events), the handler kills Outlook, waits 10 seconds and starts it again.
- `download-probability` starts the file without the Windows shell, so only executable attachments actually run; documents fail with a logged error and are not reported.
- `click-probability` currently opens nothing: the link is opened without the Windows shell, which fails silently, yet a `click-link` is still reported.
