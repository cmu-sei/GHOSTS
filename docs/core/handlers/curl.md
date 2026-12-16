# Curl Configuration

The Curl handler simulates command-line web traffic by running `curl` against URLs. Use `"HandlerType": "Curl"`. It works on any platform where `curl` is on the PATH (included in current Windows, macOS and most Linux distributions).

## Commands

The Command is not a keyword: it is run as a curl request too. Each event:

1. Waits `DelayBefore`.
2. Runs `curl <Command>`, then `curl <CommandArg>` for each non-empty CommandArg, in order.
3. Waits `DelayAfter`.

Each run is reported to the server with the full curl arguments and output. The reported output accumulates: each report also contains the output of every earlier request in that handler.

## CommandArgs

Each CommandArg (and the Command) is the argument string passed to `curl`: usually just a URL, but any curl options can be added, for example `"-s -L https://www.example.com/"`. No shell is involved, so pipes, redirection and shell variables do not work.

The client adds `-A "<user agent>"` unless the string already contains `--user-agent ` or `-A`. The user agent is picked at random from the files in the client's `config/user-agents/` folder when the handler starts, and is used for every request after that.

So make the Command a URL as well. A word such as `random` is treated by curl as a host name; that request fails, and the CommandArgs still run.

## HandlerArgs

| Key | Type | Default | Effect |
|---|---|---|---|
| `stickiness` | integer 0-100 | 0 | Meant as the percent chance of following links on the same site after a request. Currently has no effect: no link is ever followed. |
| `stickiness-depth-min` | integer | 1 | Meant as the fewest links to follow. Currently has no effect. |
| `stickiness-depth-max` | integer | 10 | Meant as the most links to follow. Currently has no effect. |

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Curl",
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": true,
      "TimeLineEvents": [
        {
          "Command": "https://www.example.com/",
          "CommandArgs": [
            "-s -L https://intranet.example.org/news",
            "-s https://192.0.2.50/status"
          ],
          "DelayBefore": 3000,
          "DelayAfter": {"random": true, "min": 30000, "max": 90000}
        }
      ]
    }
  ]
}
```

## Notes

- `DelayBefore` and `DelayAfter` are milliseconds: a number, or `{"random": true, "min": ..., "max": ...}`. A string such as `"5000"` counts as 0. `delay-jitter` is not supported.
- Each request waits for curl to finish. Add `--max-time <seconds>` to a request that may hang.
- curl's standard output is captured and reported; its standard error (including `-v` output and errors) is not.
