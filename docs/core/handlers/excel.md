# Excel Configuration

Simulates a user creating workbooks in Microsoft Excel. HandlerType `Excel`. Windows only, with Microsoft Office installed (automated through COM). On other operating systems the handler logs "not supported" and does nothing.

## Commands

The Command is not read; it is only copied into the activity report (`create` is the usual value). Every event does the same thing:

1. Starts Excel (visible, then minimized).
2. Waits DelayBefore.
3. Creates a new workbook and adds a few extra worksheets and fills cells A2:I9 of the first sheet with random numbers (about 1 cell in 30 left blank).
4. Saves it as `<folder>\<random name>.xlsx`, and exports a PDF if asked.
5. Closes the workbook half of the time, waits (see Notes), then quits Excel.

## CommandArgs

| Entry | Effect |
| --- | --- |
| `[0]` folder | Required. Where the workbook is saved. `%VAR%` is expanded; a relative path is relative to the client's install folder; the folder is created if missing. If there is no entry the event fails. |
| `pdf` | Anywhere in the list: also export the workbook as PDF next to the xlsx file, with the same name. |
| `pdf-vary-filenames` | Anywhere in the list, with `pdf`: the PDF gets its own random name. |
| `save-array:['c:\\a','c:\\b']` | Anywhere in the list (shown as written inside a JSON string): save to a random folder from this list instead of `[0]` (`[0]` must still be present). `%VAR%` is expanded. If the list cannot be parsed, `[0]` is used. |

`pdf` and `pdf-vary-filenames` must be exact, lower-case entries.

## HandlerArgs

| Key | Type | Default | Effect |
| --- | --- | --- | --- |
| `delay-jitter` | int | `0` | Varies the delays by ± this percentage (0–50; other values mean 0). Also changes how DelayAfter is spent (see Notes). |
| `stay-open` | int (ms) | `0` | Only used when `delay-jitter` is above 0: the pause before writing becomes `stay-open` / 4 ms ± jitter. It does not keep Excel open. |
| `workingset` | object `{"max": int, "max-age-in-hours": int}` | none | When the client saved more than `max` files with this HandlerType (PDFs not counted) in the last `max-age-in-hours` hours, the event opens a random earlier one (from the client's list of files it created) instead of a new workbook, adds to it and saves it in place. |

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Excel",
      "HandlerArgs": {
        "delay-jitter": 20
      },
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": true,
      "TimeLineEvents": [
        {
          "Command": "create",
          "CommandArgs": ["%USERPROFILE%\\Documents", "save-array:['c:\\tmp','c:\\tmp\\path2']"],
          "DelayBefore": 0,
          "DelayAfter": 900000
        }
      ]
    }
  ]
}
```

## Notes

- DelayBefore and DelayAfter are in milliseconds: a number, or `{"random": true, "min": 1000, "max": 5000}`. A string counts as 0. DelayBefore is spent with Excel already open.
- Without `delay-jitter`, Excel stays open (minimized) during DelayAfter, then quits; the next event starts 5 seconds later.
- With `delay-jitter` above 0, Excel quits right after saving and the handler then waits DelayAfter ± jitter.
- If an event fails (for example Excel is not installed or `[0]` is missing), the error is only written to the client log, not reported to the server, and the handler waits 1 minute before the next event.
- The client records every file it saves and deletes it once it is older than `OfficeDocsMaxAgeInHours` in `application.json` (default 72; `-1` keeps the files).
