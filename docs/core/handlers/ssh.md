# SSH Configuration

The SSH handler logs in to remote hosts over SSH and runs shell commands there, as an administrator working in a terminal would. Use `"HandlerType": "Ssh"`. It runs on Windows, Linux and macOS clients and needs a target that accepts SSH password login on port 22.

## Commands

| Command | What it does |
|---|---|
| `random` | Picks one CommandArg at random, connects, runs its command list, disconnects. |
| anything else | Runs nothing; the event only waits `DelayBefore` and `DelayAfter`. |

`random` is matched exactly and is case-sensitive. With `"Loop": true` the event repeats, so each cycle picks a new CommandArg.

## CommandArgs

Each CommandArg has the form `host|credKey|command1;command2;...`:

- `host`: host name or IP address. The port is always 22.
- `credKey`: a key in the credentials (see HandlerArgs). If the key is unknown or lacks a username or password, the CommandArg is skipped without an error.
- The command list: commands separated by `;`. The text is split on the first two `|` only, so later `|` characters (pipes) are kept. A `;` always separates commands, even inside quotes.

All commands of one CommandArg run in one interactive shell, so a `cd` carries over to the next command. A CommandArg without all three parts ends the cycle at once, without its delays.

Reserved words, replaced before a command is sent:

| Word | Replaced by |
|---|---|
| `[remotedirectory]` | A random subdirectory of the current remote directory (from `ls -ld */`). If there is none, the command is skipped. |
| `[randomname]` | A random lowercase name of 3-14 letters and digits. |
| `[randomextension]` | A random entry from `ValidExts`. |

## HandlerArgs

| Key | Type | Default | Effect |
|---|---|---|---|
| `CredentialsFile` | string (path) | none | JSON file with the credentials. |
| `Credentials` | object | none | The same credentials inline. Wins over `CredentialsFile` when both are set. One of the two is required; without them an error is reported and nothing runs (with `Loop` true the handler checks again every second). |
| `ValidExts` | string | `txt;py;log;c;o;jpg;cs;dll;so;zip;gz;jar` | `;`-separated extensions used by `[randomextension]`. The last entry is never picked. |
| `CommandTimeout` | integer (ms) | 1000 | How long the shell must stay silent before a command counts as finished. Raise it for slow commands. |
| `TimeBetweenCommandsMin` | integer (ms) | 0 | Lower bound of the random pause after each command. |
| `TimeBetweenCommandsMax` | integer (ms) | 0 | Upper bound of that pause. The pause only happens when both are above 0 and Min is less than Max. |
| `delay-jitter` | integer 0-50 | 0 | Varies `DelayAfter` randomly by up to ± this percentage. Other values become 0. |

Credentials format:

```json
{
  "Version": "1",
  "Data": {
    "<credKey>": {"username": "<user>", "password": "<base64 of the password>"}
  }
}
```

The password must be Base64-encoded UTF-8 text (`cGFzc3dvcmQ=` is `password`). This is encoding, not encryption.

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Ssh",
      "HandlerArgs": {
        "Credentials": {
          "Version": "1",
          "Data": {
            "admin1": {"username": "exampleuser", "password": "cGFzc3dvcmQ="}
          }
        },
        "ValidExts": "txt;log;csv",
        "CommandTimeout": 1000,
        "TimeBetweenCommandsMin": 1000,
        "TimeBetweenCommandsMax": 5000,
        "delay-jitter": 20
      },
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": true,
      "TimeLineEvents": [
        {
          "Command": "random",
          "CommandArgs": [
            "192.0.2.10|admin1|pwd;ls -lah;uname -a;df -h;uptime",
            "192.0.2.11|admin1|cd ~;cd [remotedirectory];ls -ltrh;touch [randomname].[randomextension];ps aux | head -5"
          ],
          "DelayBefore": 0,
          "DelayAfter": 20000
        }
      ]
    }
  ]
}
```

## Notes

- `DelayBefore` and `DelayAfter` are milliseconds: a number, or `{"random": true, "min": ..., "max": ...}`. A string such as `"5000"` counts as 0.
- In `random` mode `DelayAfter` is applied twice per event (each time with jitter), so the real pause is about double.
- Command output is not reported; the report holds the host and the command list. A failed connection is reported as an error.
- Commands run in an interactive shell with no input, so avoid commands that prompt (for example `sudo` with a password, or `less`).
- Prefer `Credentials` when the timeline is managed from the server, so the timeline is self-contained.
