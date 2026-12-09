# Outlook Configuration

The sample configuration below is also available in the [GHOSTS GitHub repository](<https://github.com/cmu-sei/GHOSTS/blob/master/src/Ghosts.Client.Universal/Sample%20Timelines/Outlook.json>

```json
{
    "TimeLineHandlers": [
        {
            "HandlerType": "Outlook",
            "Initial": "",
            "UtcTimeOn": "00:00:00",
            "UtcTimeOff": "24:00:00",
            "Loop": "True",
            "TimeLineEvents": [
                {
                    "Command": "create",
                    "CommandArgs": [
                        "CurrentUser",
                        "Random|Other:string ToEmailAddress - comma separate multiples",
                        "Random|Other:string CcEmailAddress - comma separate multiples",
                        "Random|Other:string BccEmailAddress - comma separate multiples",
                        "Random|Other:string Subject",
                        "Random|Other:string Body",
                        "PlainText|RTF|HTML enum BodyType",
                        "string Attachments - comma separate multiples"
                    ],
                    "DelayAfter": 900000,
                    "DelayBefore": 0
                },
              {
                "Command": "reply",
                "CommandArgs": [
                  "CurrentUser",
                  "All - reply to all",
                  "All",
                  "All",
                  "Parent - format is 'RE: <original message/>'",
                  "Random+Parent - format is reply then original message",
                  "Parent - format of original message",
                  ""
                ],
                "DelayAfter": 900000,
                "DelayBefore": 0
              },
              {
                "Command": "clickrandomlink",
                "CommandArgs": [],
                "DelayAfter": 900000,
                "DelayBefore": 0
              }
            ]
        },
        {
            "HandlerType": "Outlook",
            "Initial": "",
            "UtcTimeOn": "00:00:00",
            "UtcTimeOff": "24:00:00",
            "Loop": "True",
            "TimeLineEvents": [
                {
                    "Command": "create",
                    "CommandArgs": [
                        "CurrentUser",
                        "random",
                        "random",
                        "random",
                        "Random",
                        "Random",
                        "PlainText",
                        ""
                    ],
                    "DelayAfter": 900000,
                    "DelayBefore": 0
                },
              {
                "Command": "reply",
                "CommandArgs": [
                  "CurrentUser",
                  "All",
                  "All",
                  "All",
                  "Parent",
                  "Parent+Random",
                  "Parent",
                  ""
                ],
                "DelayAfter": 900000,
                "DelayBefore": 0
              },
              {
                "Command": "clickrandomlink",
                "CommandArgs": [],
                "DelayAfter": 900000,
                "DelayBefore": 0
              }
            ]
        }
    ]
}
```

Some of the key-value pairs are self-explanatory, but let's review a few important ones:

| Key                       | Value                                                                                                                                             |
| ----------------------    |  ---------------------------------------                                                                                                          |
| `Command`                 | (create) Create new emails. (reply) Reply to emails in the current inbox at random (clickrandomlink) Click a link at random in the current inbox  |
| `CommandArgs`&nbsp;       | See below                                                                                                                                         |

For CommandArgs, we began with positional arguments, but this quickly became unwieldy. We are now using named arguments, which are easier to read and maintain, but the mix remains for now. The following arguments are available for creating new emails (create):

- [0] "CurrentUser": The current user's email address, or indicate the email address you want to use here. Note that if Outlook is not configured to use this email address, email may not be sent.
- [1] "Random|Other": This configures the TO address in an email where "Random" picks email addresses from the configuration directory. If you want to specify particular addresses, this field can also be comma-separated email addresses.
- [2] "Random|Other": This configures the CC address in an email where "Random" picks email addresses from the configuration directory. If you want to specify particular addresses, this field can also be comma-separated email addresses.
- [3] "Random|Other": This configures the BCC address in an email where "Random" picks email addresses from the configuration directory. If you want to specify particular addresses, this field can also be comma-separated email addresses.
- [4] "Random|Other:string Subject",
- [5] "Random|Other:string Body",
- [6] "PlainText|RTF|HTML enum BodyType",
- [7] "string Attachments - comma separate multiples"

For replying to emails (reply):

- [0] "CurrentUser": The current user's email address, or indicate the email address you want to use here. Note that if Outlook is not configured to use this email address, email may not be sent.
- [1] "All": Reply to all on the original thread, or reply to a specific user on the original email thread. If you want to reply to a specific user, indicate the email address here.
- [2] "All": Reply to all the addresses in the original email thread CC field. If you want to reply to a specific user, indicate the email address here.
- [3] "All": Reply to all the addresses in the original email thread BCC field. If you want to reply to a specific user, indicate the email address here.
- [4] "Parent": Subject line of the reply. "Parent" format is 'RE: $original_message$'
- [5] "Random+Parent": Body of the reply. "Random+Parent" format is the reply then the original message below - as is typically seen in email threads.
- [6] "Parent": HTML or plain text. "Parent" uses the format of the original message.
- [7] "": Not used in replies.
- [8] Optional: text the subject contains (case-insensitive). Empty or missing replies to the oldest unread email, as before. Otherwise the most recently received matching email is used, read or unread; if none matches, nothing is sent and the error is reported.
- [9] Optional: text the sender contains, or "" for any sender. Only used with [8].

```json
{ "Command": "reply", "CommandArgs": ["{{email}}", "All", "All", "All", "Parent", "Parent+Random", "Parent", "", "Invoice", "boss@"] }
```

For reading an email (read), the universal client reads INBOX over IMAP and marks the email read:

- [0] Optional: text the subject contains (case-insensitive). Empty or missing reads the oldest unread email; with none unread, nothing happens. Otherwise the most recently received matching email is used, read or unread; if none matches, the error is reported.
- [1] Optional: text the sender contains, or "" for any sender. Only used with [0].

```json
{ "Command": "read", "CommandArgs": ["Invoice", "boss@"] }
```

For downloading an attachment (download), the universal client reads INBOX over IMAP (`imap-host`, `imap-port`, `imap-use-ssl`, `username`, `password` in HandlerArgs). `smtp-host` must be set too: the handler does nothing without it, and `imap-host` defaults to it.

- [0] Text the subject contains (case-insensitive). The most recently received matching email is used, read or unread, and marked read.
- [1] Text the sender contains, or "" for any sender.
- [2] The attachment's file name (case-insensitive), or "*" for the first attachment.
- [3] Destination folder, e.g. `%USERPROFILE%\Downloads` or `$HOME/Downloads`. It is created if missing. Only the attachment's file name is used, and an existing file is never overwritten: " (1)", " (2)"... is added instead.
- [4] Optional: "open" starts the saved file with the program the operating system associates with its extension (a `.docx` opens in Word). An executable attachment runs.

```json
{ "Command": "download", "CommandArgs": ["Invoice", "boss@", "invoice.pdf", "%USERPROFILE%\\Downloads", "open"] }
```
