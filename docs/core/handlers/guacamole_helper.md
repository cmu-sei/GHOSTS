# Guacamole Helper Configuration

The `guacamole` command makes a browser handler (`BrowserChrome` or `BrowserFirefox`; `BrowserEdge` should work but is untested) use an [Apache Guacamole](https://guacamole.apache.org/) web gateway: it signs in to the Guacamole website, opens a connection, types commands into it or holds it open, and then signs out. It has been tested with Guacamole 1.5.5 and 1.6.0.

## Commands

| Command | What it does |
|---------|--------------|
| `guacamole` | Picks one CommandArgs entry at random, signs in, opens that connection, types its commands or holds the session open, and signs out. Every event does all of this. |

The `Command` value must match exactly (case-sensitive). Unknown commands are ignored.

## CommandArgs

Each entry is `connectionName|credKey|cmd1;cmd2`. One entry is picked at random for each event. If the chosen entry has no `|`, the event does nothing.

| Part | Meaning |
|------|---------|
| `connectionName` | The Guacamole connection name. It must match exactly one connection that the Guacamole user can see. |
| `credKey` | The key of the credential whose username and password are typed at the terminal login prompt. Leave it empty (`name||cmd`) if the connection stores its own login; then nothing is typed for the login. |
| `cmd1;cmd2` | Commands, separated by `;`, each typed followed by Enter. Leave it empty (`name|` or `name|credKey|`) to just hold the session open for `guacamole-execution-time`, for example for RDP or VNC. |

- The entry is split on the first two `|` only, so `ps aux | grep sshd` in the commands is kept.
- Write `\;` (in JSON: `\\;`) to type a literal `;`. The remote shell still reads it, so quote it as needed, for example `echo 'a\\;b'`.
- Commands, and the terminal login, are typed only on `ssh` and `telnet` connections. Guacamole decides the protocol. An entry with commands for another protocol is refused: an error is logged and nothing is typed.
- Do not give a `credKey` for a connection that logs in by itself: the username and password would be typed into the remote shell.

## HandlerArgs

| Key | Type | Default | Effect |
|-----|------|---------|--------|
| `guacamole-url` | string | required | The Guacamole base URL, for example `https://guacamole.example.com/guacamole/`. |
| `guacamole-credential-key` | string | required | The key of the credential used to sign in to the Guacamole website. |
| `guacamole-credentials` | object | none | Inline credentials (see below). |
| `guacamole-credentials-file` | string | none | Path to a JSON file with the credentials. `guacamole-credentials` wins if both are set. |
| `guacamole-execution-time` | number (ms) | 20000 | How long to hold a session that has no commands. A value that is not a number of 0 or more makes the event do nothing. |

Without `guacamole-url` or valid credentials, the event does nothing.

Credentials format (the password is base64-encoded UTF-8). One file can hold both the Guacamole and the terminal credentials:

```json
{"Version": "1", "Data": {"guacuser": {"username": "guacuser", "password": "cGFzc3dvcmQ="}, "sshuser": {"username": "sshuser", "password": "cGFzc3dvcmQ="}}}
```

`DelayBefore` and `DelayAfter` are in milliseconds. Each is a number or `{"random": true, "min": 1000, "max": 5000}`; a string becomes 0.

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "BrowserChrome",
      "Initial": "about:blank",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": true,
      "HandlerArgs": {
        "isheadless": "true",
        "accept-insecure-certificates": "true",
        "guacamole-url": "https://guacamole.example.com/guacamole/",
        "guacamole-credential-key": "guacuser",
        "guacamole-execution-time": 60000,
        "guacamole-credentials": {
          "Version": "1",
          "Data": {
            "guacuser": {"username": "guacuser", "password": "cGFzc3dvcmQ="},
            "sshuser": {"username": "sshuser", "password": "cGFzc3dvcmQ="}
          }
        }
      },
      "TimeLineEvents": [
        {
          "Command": "guacamole",
          "CommandArgs": [
            "linux-ssh-server|sshuser|whoami;hostname",
            "linux-ssh-stored||uptime",
            "linux-ssh-server|sshuser|ps aux | grep sshd;echo 'first\\; second' > /tmp/ghosts.txt",
            "windows-rdp-desktop|"
          ],
          "DelayBefore": 0,
          "DelayAfter": 60000
        }
      ]
    }
  ]
}
```

## Notes

- Each step (page load, sign-in, connecting) waits up to 60 seconds. On a timeout or error, the problem is logged, the event is not reported, and the helper signs out.
- It always signs out at the end of an event, which closes the connection. A session left over from an earlier event is signed out first.
- If the Guacamole user has only one connection, Guacamole opens it straight away; the helper still checks that its name matches `connectionName`.
- There is a fixed 2-second wait around the terminal login and after each command. Host-key or other prompts are not handled.
- Connections inside balancing connection groups cannot be opened.
- A successful event is reported as `connectionName|commands`, so do not put secrets in commands.
- Characters outside the Unicode Basic Multilingual Plane (for example emoji) and control characters other than newline and tab are not typed.
- Do not set `blockscripts`: the helper needs JavaScript.
