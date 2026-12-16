# Light Office Configuration

Creates Office documents without Office: each event writes one file of random text. HandlerTypes `LightWord` (`.docx`), `LightExcel` (`.xlsx`) and `LightPowerPoint` (`.pptx`). Runs on any operating system; no Office installation or COM is needed. Nothing is opened or typed, only the file appears. For simulating a user working in the Office applications on Windows, use `Word`, `Excel` and `PowerPoint`.

## Commands

The Command is not read; it is only copied into the activity report (`create` is the usual value). Every event:

1. Waits DelayBefore, then 3 seconds.
2. Writes a new file with a random name to the folder in CommandArgs `[0]`: a Word document with a bold title and paragraphs, a workbook with random text in its first cell, or a one-slide presentation with a title and text.
3. Reports the Command and the folder to the server.

## CommandArgs

| Entry | Effect |
| --- | --- |
| `[0]` folder | Required. Where the file is written. `%VAR%` is expanded. The folder must already exist. Other entries are ignored. |

## HandlerArgs

None.

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "LightWord",
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": false,
      "TimeLineEvents": [
        {
          "Command": "create",
          "CommandArgs": ["%USERPROFILE%\\Documents"],
          "DelayBefore": 0,
          "DelayAfter": 0
        }
      ]
    },
    {
      "HandlerType": "LightExcel",
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": false,
      "TimeLineEvents": [
        {
          "Command": "create",
          "CommandArgs": ["%USERPROFILE%\\Documents"],
          "DelayBefore": 60000,
          "DelayAfter": 0
        }
      ]
    },
    {
      "HandlerType": "LightPowerPoint",
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": false,
      "TimeLineEvents": [
        {
          "Command": "create",
          "CommandArgs": ["%USERPROFILE%\\Documents"],
          "DelayBefore": 120000,
          "DelayAfter": 0
        }
      ]
    }
  ]
}
```

## Notes

- DelayBefore is in milliseconds: a number, or `{"random": true, "min": 1000, "max": 5000}`. DelayAfter is ignored: with `Loop` true the next round starts as soon as the last event is done, so space events out with DelayBefore.
- The file path is built as `<folder>\<random name>.<extension>`, with a backslash on every operating system. On Linux and macOS a backslash is part of a file name, so `/home/user/Documents` writes a file named `Documents\<random name>.docx` in `/home/user`.
- An error (no `[0]`, a missing or unwritable folder) is logged and ends that round: later events in the handler are skipped until the next loop.
- On Linux and macOS, `--handle word|excel|powerpoint` runs these handlers in place of `Word`, `Excel` and `PowerPoint`.
- The client records every file it writes and deletes it once it is older than `OfficeDocsMaxAgeInHours` in `application.json` (default 72; `-1` keeps the files).
