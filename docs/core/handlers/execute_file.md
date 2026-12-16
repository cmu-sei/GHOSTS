# ExecuteFile Configuration

The ExecuteFile handler simulates a user running programs that land in a folder, such as downloads or attachments: it starts every file in a folder, stops it after a short time, and moves it away. Use `"HandlerType": "ExecuteFile"`. The defaults are Windows paths; on Linux or macOS set `folderPath` and `outFolder`. Nothing needs to be installed, but the files must be directly executable.

## Commands

| Command | What it does |
|---|---|
| `random` | Runs forever: each round, with chance `execution-probability`, runs the folder (below), then waits `DelayAfter` (with `delay-jitter`). The event never ends, so later events in the same handler never run. |
| anything else | Runs the folder once, then waits `DelayAfter`. |

`random` is matched exactly and is case-sensitive.

Running the folder means, for every file in `folderPath` and all its subfolders:

1. Start the file.
2. Wait `execWaitTime` ms, then kill the process (only that process, not programs it started) and wait another 10 seconds.
3. Move the file into `outFolder` (created if missing). If a file of that name is already there, the moved file is renamed `name (1).ext`, `name (2).ext` and so on.

Each started file is reported to the server with its full path. Because files are moved away, a later round only runs files that have arrived since.

## CommandArgs

Ignored. Use `[]`.

## HandlerArgs

| Key | Type | Default | Effect |
|---|---|---|---|
| `folderPath` | string | `C:\temp` | Folder whose files are run, including subfolders. `%VAR%` environment variables are expanded. If the folder does not exist, the handler fails. |
| `outFolder` | string | `C:\users\public` | Folder the files are moved to after running. `%VAR%` environment variables are expanded. An empty string leaves files in place, so they run again every round. |
| `execWaitTime` | integer (ms) | 1000 | How long each file runs before it is killed. An unreadable value becomes 0. |
| `execution-probability` | integer 0-100 | 100 | `random` mode only. Chance that a round runs the folder; a skipped round just waits `DelayAfter`. Out-of-range values become 100. |
| `delay-jitter` | integer 0-50 | 0 | `random` mode only. Varies `DelayAfter` randomly by up to ± this percentage. Other values become 0. |

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "ExecuteFile",
      "HandlerArgs": {
        "folderPath": "%USERPROFILE%\\Downloads\\run",
        "outFolder": "%USERPROFILE%\\Downloads\\done",
        "execWaitTime": 5000,
        "execution-probability": 50,
        "delay-jitter": 20
      },
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": false,
      "TimeLineEvents": [
        {
          "Command": "random",
          "CommandArgs": [],
          "DelayBefore": 0,
          "DelayAfter": 300000
        }
      ]
    }
  ]
}
```

## Notes

- `DelayBefore` and `DelayAfter` are milliseconds: a number, or `{"random": true, "min": ..., "max": ...}`. A string such as `"5000"` counts as 0.
- Files are started directly, not through the file's associated application: use programs and scripts the system can execute (for example `.exe` files on Windows, files with the execute permission on Linux and macOS). A document such as a `.pdf` makes the handler fail.
- `execution-probability` 0 still runs about one round in 100.
- Files from subfolders all land directly in `outFolder`.
