# Command (cmd.exe) Configuration

The Command handler runs Windows command lines through `cmd.exe`, as a user typing into a command prompt would. Use `"HandlerType": "Command"`. Windows only: it starts `cmd`, which does not exist on Linux or macOS (use the Bash handler there).

## Commands

| Command | What it does |
|---|---|
| `random` | Runs forever: each round it checks `execution-probability`, runs one randomly chosen CommandArg, then waits `DelayAfter` (with `delay-jitter`). The event never ends, so later events in the same handler never run. |
| anything else | Runs the Command text itself as a command line, then each non-empty CommandArg in order, then waits `DelayAfter` once. |

`random` is matched exactly and is case-sensitive; `Random` is treated as a command line.

## CommandArgs

Each CommandArg is a complete command line. Every one (and the Command itself in sequence mode) runs as a separate `cmd /c <line>` process, so nothing carries over between them: a `cd` in one line does not affect the next. To keep state, chain commands in one line with `&&` (or `&`).

There are no reserved words. Windows environment variables such as `%USERPROFILE%`, `%USERNAME%` and `%TEMP%` are expanded by `cmd.exe`. In JSON, write a backslash as `\\`.

In `random` mode CommandArgs must not be empty. Empty strings are skipped.

## HandlerArgs

| Key | Type | Default | Effect |
|---|---|---|---|
| `execution-probability` | integer 0-100 | 100 | `random` mode only. Chance that a round runs a command; a skipped round just waits `DelayAfter`. Out-of-range values become 100. |
| `delay-jitter` | integer 0-50 | 0 | `random` mode only. Varies `DelayAfter` randomly by up to ± this percentage. Other values become 0. |

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Command",
      "HandlerArgs": {
        "execution-probability": 80,
        "delay-jitter": 25
      },
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": false,
      "TimeLineEvents": [
        {
          "Command": "cd /d %USERPROFILE%\\Downloads && dir",
          "CommandArgs": [
            "ipconfig /all",
            "powershell -ExecutionPolicy Bypass -File C:\\scripts\\report.ps1",
            "xcopy %USERPROFILE%\\Documents\\*.txt %USERPROFILE%\\Backup\\ /Y"
          ],
          "DelayBefore": 10000,
          "DelayAfter": 5000
        },
        {
          "Command": "random",
          "CommandArgs": [
            "whoami",
            "netstat -an",
            "tasklist",
            "ping -n 2 192.0.2.10",
            "cd /d %TEMP% && dir"
          ],
          "DelayBefore": 0,
          "DelayAfter": {"random": true, "min": 30000, "max": 120000}
        }
      ]
    }
  ]
}
```

## Notes

- `DelayBefore` and `DelayAfter` are milliseconds: a number, or `{"random": true, "min": ..., "max": ...}`. A string such as `"5000"` counts as 0.
- Standard output of each command is captured and reported to the server; standard error is not.
- Each command waits for its process to exit, then 1 second more. A command that never exits (for example `cmd /k` or an interactive program) blocks the handler.
