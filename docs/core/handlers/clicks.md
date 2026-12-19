# Clicks Configuration

Performs a left mouse click wherever the cursor currently is, for example to keep a machine active. HandlerType `Clicks`. Runs on Windows, Linux (X11 with the XTest extension and a running display) and macOS. It cannot click a chosen position or button.

## Commands

The Command is ignored; it is only copied into the activity report. Each event is one click.

## CommandArgs

Optional: `[base, low, high]`, all in milliseconds. After the click the handler waits `base` plus a random amount from `low` to `high` (high excluded). If the result is negative, it waits `base` plus up to 99 ms. With fewer than 3 entries there is no extra wait.

## HandlerArgs

None.

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Clicks",
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": true,
      "TimeLineEvents": [
        {
          "Command": "click",
          "CommandArgs": [],
          "DelayBefore": 0,
          "DelayAfter": 10000
        },
        {
          "Command": "click",
          "CommandArgs": [5000, -2000, 2000],
          "DelayBefore": 0,
          "DelayAfter": 10000
        }
      ]
    }
  ]
}
```

## Notes

- DelayBefore and DelayAfter are in milliseconds: a number, or `{"random": true, "min": 1000, "max": 5000}`. A string counts as 0.
- On Linux the click goes to the display in `DISPLAY`; it does not work without a display.
