# PowerShell Configuration

The PowerShell handler runs PowerShell commands, as a user typing into a PowerShell console would. Use `"HandlerType": "PowerShell"`. Windows only: the handler always starts `powershell.exe` (Windows PowerShell), also on Linux and macOS, where that program does not exist: the handler fails on its first command and does not run again, even with `"Loop": true`.

## Commands

| Command | What it does |
|---|---|
| `random` | Runs forever: each round it checks `execution-probability`, runs one randomly chosen CommandArg, then waits `DelayAfter` (with `delay-jitter`). The event never ends, so later events in the same handler never run. |
| anything else | Runs the Command text itself as PowerShell input, then each non-empty CommandArg in order, then waits `DelayAfter` once. |

`random` is matched exactly and is case-sensitive; `Random` is treated as PowerShell input.

## CommandArgs

Each CommandArg is PowerShell input. Every one (and the Command itself in sequence mode) starts a new `powershell.exe` process; the text is written to its standard input, then input is closed and the handler waits for the output. Nothing carries over between them: a `Set-Location` or variable in one line is gone in the next. Put dependent commands on one line, separated by `;`.

Placeholders of the form `{name}` are replaced using the `replace` HandlerArg (see below). Text in braces that has no matching name is left as it is. There are no other reserved words.

In `random` mode CommandArgs must not be empty. Empty strings are skipped.

## HandlerArgs

| Key | Type | Default | Effect |
|---|---|---|---|
| `execution-probability` | integer 0-100 | 100 | `random` mode only. Chance that a round runs a command; a skipped round just waits `DelayAfter`. Out-of-range values become 100. |
| `delay-jitter` | integer 0-50 | 0 | `random` mode only. Varies `DelayAfter` randomly by up to ± this percentage. Other values become 0. |
| `replace` | array of objects | none | Placeholder values. Each object maps a name to an array of strings, for example `[{"host": ["srv1", "srv2"]}]`. Before each command runs, every `{host}` in it is replaced by one value picked at random from the list. |

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "PowerShell",
      "HandlerArgs": {
        "execution-probability": 90,
        "delay-jitter": 20,
        "replace": [
          {"host": ["192.0.2.10", "192.0.2.11", "fileserver01"]},
          {"folder": ["Documents", "Downloads", "Desktop"]}
        ]
      },
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": false,
      "TimeLineEvents": [
        {
          "Command": "random",
          "CommandArgs": [
            "Get-Process | Sort-Object CPU -Descending | Select-Object -First 10",
            "Test-Connection -ComputerName {host} -Count 2",
            "Get-ChildItem $env:USERPROFILE\\{folder} | Measure-Object",
            "Get-Service | Where-Object Status -eq 'Running'",
            "Resolve-DnsName {host}"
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
- The handler waits 1 second after starting PowerShell before sending the command.
- Standard output is captured and reported to the server. Because the command is fed through standard input, the output can also include the PowerShell banner and prompt text.
- A placeholder name is used as a regular expression, so keep names to letters and digits.
