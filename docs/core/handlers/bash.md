# Bash Configuration

The Bash handler runs shell command lines, as a user typing into a terminal would. Use `"HandlerType": "Bash"`. It works on any client where `bash` (or the shell named in `Initial`) is on the PATH: normally Linux and macOS.

## Commands

| Command | What it does |
|---|---|
| `random` | Runs forever: each round it checks `execution-probability`, runs one randomly chosen CommandArg, then waits `DelayAfter` (with `delay-jitter`). The event never ends, so later events in the same handler never run. |
| anything else | Runs the Command text itself as a command line, then each non-empty CommandArg in order, then waits `DelayAfter` once. |

`random` is matched exactly and is case-sensitive; `Random` is treated as a command line.

## CommandArgs

Each CommandArg is a complete command line. Every one (and the Command itself in sequence mode) runs as a separate `<shell> -c "<line>"` process, so nothing carries over between them: a `cd` in one line does not affect the next. To keep state, chain commands in one line with `&&` or `;`.

The shell is `bash`, or the value of the handler's `Initial` field if it is set (any program that accepts `-c`, for example `sh` or `/bin/zsh`). Double quotes in a line are escaped for you; pipes, redirection, `$VARS` and `~` work as in a terminal.

There are no reserved words. In `random` mode CommandArgs must not be empty. Empty strings are skipped.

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
      "HandlerType": "Bash",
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
          "Command": "cd ~/Downloads && ls -la",
          "CommandArgs": [
            "uname -a",
            "df -h",
            "mkdir -p ~/backup && cp ~/Documents/*.txt ~/backup/"
          ],
          "DelayBefore": 10000,
          "DelayAfter": 5000
        },
        {
          "Command": "random",
          "CommandArgs": [
            "whoami",
            "ps aux | head -20",
            "ping -c 2 192.0.2.10",
            "cd /tmp && ls -la",
            "curl -s -o /dev/null http://192.0.2.20/"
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
- Results are reported to the server with handler name `Command`, not `Bash`, and with the event's `TrackableId`.
- Standard output is reported; standard error is not. The reported output accumulates: each report also contains the output of every earlier command in that handler.
- Each command waits for its process to exit. A command that never exits (for example `top` or `tail -f`) blocks the handler.
