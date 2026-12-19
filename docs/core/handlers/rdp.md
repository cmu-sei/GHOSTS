# Remote Desktop (RDP) Configuration

The RDP handler opens a Remote Desktop session to a target, keeps it open for a while, then closes it, as a user or administrator connecting to a remote machine would. Use `"HandlerType": "Rdp"`. The Windows client uses `mstsc` and drives its dialogs, so it needs an interactive desktop; the Linux client uses `xfreerdp` or `rdesktop`, which must be installed. macOS is not supported.

## Commands

| Command | What it does |
|---|---|
| `random` | Checks `execution-probability`, picks one CommandArg at random, and runs one session to it. |
| anything else | Runs nothing; the event only waits `DelayBefore` and `DelayAfter`. |

`random` is matched exactly and is case-sensitive. With `"Loop": true` the event repeats, so each cycle picks a new target.

## CommandArgs

Each CommandArg has the form `target|credKey`:

- `target`: host name or IP address, optionally with a port (`192.0.2.10:3390`).
- `credKey`: a key in the credentials (see HandlerArgs). If the credential has a `domain`, the user is sent as `domain\username`.

A CommandArg without `|` ends the cycle at once, without its delays. There are no reserved words.

What a session does:

- **Windows:** starts `mstsc /v:<target>`. When a credential prompt appears, it types the password; if a `username` is given that differs from the logged-in user, it chooses "use a different account" and types username and password too (or runs `custom-login` instead). If no session window appears within 15 seconds, it reports a connection-failure dialog (for example a wrong password) as an error and ends the session; otherwise it accepts an untrusted-certificate prompt. It then waits up to about 4 minutes for the session window; if none appears, that is reported as an error. During the session it moves the mouse inside the window every `mouse-sleep-time` until `execution-time` has passed, then closes the window. The password is required; the username is optional.
- **Linux:** runs `xfreerdp /v:<target> /u:<user> /p:<password> /cert:ignore`, or `rdesktop -u <user> -p <password> <target>` if xfreerdp is not installed, and keeps the session open for `execution-time`. No input is sent to the session. Username and password are both required. If the client exits early (for example on a wrong password), its output is reported as an error.

## HandlerArgs

| Key | Type | Default | Effect |
|---|---|---|---|
| `CredentialsFile` | string (path) | none | JSON file with the credentials. |
| `Credentials` | object | none | The same credentials inline. Wins over `CredentialsFile` when both are set. One of the two is required; without them an error is reported and nothing runs (with `Loop` true the handler checks again every second). |
| `execution-time` | integer (ms) | 20000 | How long a session stays open. Negative values become 20000. |
| `mouse-sleep-time` | integer (ms) | 10000 | Interval between mouse moves (Windows) or between session checks (Linux). The session lasts until the sum of intervals reaches `execution-time`. Negative values become 10000. |
| `execution-probability` | integer 0-100 | 100 | Chance that a cycle opens a session; a skipped cycle just waits `DelayAfter` once. Out-of-range values become 100. |
| `delay-jitter` | integer 0-50 | 0 | Varies `DelayAfter` randomly by up to ± this percentage; on Linux also `mouse-sleep-time`. Other values become 0. |
| `custom-login` | string | none | Windows only. Replaces the built-in credential-prompt handling with a script, one step per line (`\n`): `#USERNAME` types the username, `#PASSWORD` types the password, `#DELAY<ms>` waits (for example `#DELAY1000`), and any other line is sent as keystrokes in AutoIt `Send` syntax (for example `{TAB}`, `{ENTER}`). |

Credentials format:

```json
{
  "Version": "1",
  "Data": {
    "<credKey>": {"username": "<user>", "password": "<base64 of the password>", "domain": "<domain>"}
  }
}
```

The password must be Base64-encoded UTF-8 text (`cGFzc3dvcmQ=` is `password`). This is encoding, not encryption. `domain` is optional.

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Rdp",
      "HandlerArgs": {
        "Credentials": {
          "Version": "1",
          "Data": {
            "rdp1": {"username": "exampleuser", "password": "cGFzc3dvcmQ=", "domain": "EXAMPLE"}
          }
        },
        "execution-time": 60000,
        "mouse-sleep-time": 10000,
        "execution-probability": 100,
        "delay-jitter": 25
      },
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": true,
      "TimeLineEvents": [
        {
          "Command": "random",
          "CommandArgs": [
            "192.0.2.10|rdp1",
            "192.0.2.11|rdp1"
          ],
          "DelayBefore": 0,
          "DelayAfter": 20000
        }
      ]
    }
  ]
}
```

A `custom-login` value looks like `"#DELAY1000\n{TAB}{TAB}{ENTER}\n#DELAY1000\n#USERNAME\n{TAB}\n#PASSWORD\n{ENTER}"`.

## Notes

- `DelayBefore` and `DelayAfter` are milliseconds: a number, or `{"random": true, "min": ..., "max": ...}`. A string such as `"5000"` counts as 0.
- On Windows, keep `mouse-sleep-time` above 0: with 0 the session never ends. `delay-jitter` does not vary the mouse interval on Windows.
- On Windows the client reports every mouse move (handler name `RDP`); on Linux it reports once per completed session.
- On Linux the password is passed on the command line, so other local users can see it in the process list.

Preparing a Windows target: a domain administrator account is the simplest choice. For another user, allow it to log on through Remote Desktop (for example, add it to `Remote Desktop Users` on the target). To enable RDP on the target, run in an elevated PowerShell:

```powershell
Set-ItemProperty -Path 'HKLM:\System\CurrentControlSet\Control\Terminal Server' -Name fDenyTSConnections -Value 0
Enable-NetFirewallRule -DisplayGroup 'Remote Desktop'
```
