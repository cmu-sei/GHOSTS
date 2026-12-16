# Reboot Configuration

The Reboot handler restarts the machine, as a user rebooting their workstation would. Use `"HandlerType": "Reboot"`. It runs `shutdown.exe -r -t 0` on Windows, `shutdown -r now` on Linux (the client must run as root) and `sudo shutdown -r now` on macOS (the client's user needs passwordless `sudo` for `shutdown`).

## Commands

The Command is ignored: every event waits `DelayBefore` and then reboots at once, without warning and without closing applications. Write `"reboot"` for readability.

## CommandArgs

Ignored. Use `[]`.

## HandlerArgs

None.

## Example

Reboot every day at 03:00 (client local time):

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Reboot",
      "ScheduleType": "Cron",
      "Schedule": "0 0 3 * * ?",
      "Initial": "",
      "Loop": false,
      "TimeLineEvents": [
        {
          "Command": "reboot",
          "CommandArgs": [],
          "DelayBefore": 0,
          "DelayAfter": 0
        }
      ]
    }
  ]
}
```

## Notes

- Without a schedule, the handler reboots as soon as the client starts (after `DelayBefore`). If the client starts at boot, that is a reboot loop. `"Loop": true` does not help: it repeats the reboot.
- Schedule reboots with `"ScheduleType": "Cron"` and a `Schedule` Quartz cron expression (seconds, minutes, hours, day of month, month, day of week), as in the example. The handler then runs only at those times, not when the client starts. Cron times are in the client machine's local time zone.
- `UtcTimeOn`/`UtcTimeOff` make the handler wait until the window opens, but a client that starts inside the window reboots again. Prefer Cron.
- `DelayBefore` is milliseconds: a number, or `{"random": true, "min": ..., "max": ...}`. A string counts as 0. `DelayAfter` is ignored.
- Nothing is reported to the server. If the reboot command fails (for example, no root rights on Linux), the failure is not logged.
