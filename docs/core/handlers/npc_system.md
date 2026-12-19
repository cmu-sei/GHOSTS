# NPC System Configuration

The NpcSystem handler controls the client itself rather than simulating a user: it pauses and resumes the client's activity. Use `"HandlerType": "NpcSystem"`. It works on every platform and needs nothing installed. While stopped, the client keeps running and stays connected to the server, but runs no handlers.

## Commands

| Command | What it does |
|---|---|
| `stop` | Stops the handlers of the timeline this handler belongs to; see below. |
| `start` | Sets `"Status": "Run"` in the client's local `timeline.json`. The client notices the change and restarts all handlers of that timeline. |
| `npc-scenario-action` | Waits `DelayBefore`, then reports the event to the server (CommandArgs joined with commas, `Initial` as the result). The GHOSTS API sends these when it runs a scenario; you do not write them by hand. |

Commands are case-insensitive (`Stop` works). Unknown commands and empty commands are ignored.

`stop` behaves in one of two ways:

- **Normal timeline** (local `timeline.json` or one sent by the server): cancels every running handler of that timeline, including this one. Nothing is saved: restarting the client, or any change to `timeline.json`, starts them again.
- **Handler run on a Cron schedule**: sets `"Status": "Stop"` in the local `timeline.json` (saved, so it survives a client restart) and ends the processes the timeline's handlers started. The client then runs nothing until `start` runs or `timeline.json` is changed back to `Run`.

## CommandArgs

Not used by `start` and `stop`. For `npc-scenario-action` they are only copied into the report. Use `[]`.

## HandlerArgs

None.

## Example

Pause the client every weekday evening and resume it every weekday morning. Cron times are in the client machine's local time zone.

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "NpcSystem",
      "ScheduleType": "Cron",
      "Schedule": "0 0 18 ? * MON-FRI",
      "Initial": "",
      "Loop": false,
      "TimeLineEvents": [
        {
          "Command": "stop",
          "CommandArgs": [],
          "DelayBefore": 0,
          "DelayAfter": 0
        }
      ]
    },
    {
      "HandlerType": "NpcSystem",
      "ScheduleType": "Cron",
      "Schedule": "0 0 8 ? * MON-FRI",
      "Initial": "",
      "Loop": false,
      "TimeLineEvents": [
        {
          "Command": "start",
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

- `DelayBefore` and `DelayAfter` are ignored for `start` and `stop`. All handlers of a timeline start at the same time, so a `stop` handler and a `start` handler in the same timeline run together. Use a Cron `Schedule` (a Quartz cron expression: seconds, minutes, hours, day of month, month, day of week) to give them separate times.
- In the local `timeline.json`, an unscheduled `start` only runs when the timeline is already running, and the restart it causes runs it again, over and over. Give `start` a Cron schedule there, or send it from the server.
- If the client restarts while stopped, its Cron schedules are not set up again, so a scheduled `start` never fires. Set `"Status": "Run"` in `timeline.json` by hand, or send a `start` from the server.
- Use `"Loop": false`.
