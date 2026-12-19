# Print Configuration

Meant to send files to the printer through the Windows "print" verb. HandlerType `Print`. Intended for Windows, using the file type's default print handler and the default printer.

**Currently it most likely prints nothing.** The client starts each file with the "print" verb but without the Windows shell, which .NET requires for verbs. A document (for example a `.txt` or `.pdf`) then fails to start and the error is only logged; nothing is reported. An executable file would simply be run.

## Commands

The Command does not choose a printer or an action; it is only copied into the activity report. Use any label, e.g. `print`.

## CommandArgs

Each entry is the full path of a file to print, handled in order. With an empty list the event does nothing. If one file fails, the remaining files of that event are skipped.

## HandlerArgs

None.

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Print",
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": false,
      "TimeLineEvents": [
        {
          "Command": "print",
          "CommandArgs": ["C:\\Temp\\print_test.txt"],
          "DelayBefore": 0,
          "DelayAfter": 900000
        }
      ]
    }
  ]
}
```

## Notes

- DelayBefore and DelayAfter are in milliseconds: a number, or `{"random": true, "min": 1000, "max": 5000}`. A string counts as 0.
- Each event also waits 1 second before printing, and 3 seconds after each file before closing the program that opened it.
