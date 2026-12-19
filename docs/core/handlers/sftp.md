# SFTP Configuration

The SFTP handler logs in to remote hosts over SFTP and uploads, downloads, lists, creates and deletes files, as a user moving files to and from a server would. Use `"HandlerType": "Sftp"`. It runs on Windows, Linux and macOS clients and needs a target that accepts SFTP password login on port 22.

## Commands

| Command | What it does |
|---|---|
| `random` | Picks one CommandArg at random, connects, runs its SFTP commands, disconnects. |
| anything else | Runs nothing; the event only waits `DelayBefore` and `DelayAfter`. |

`random` is matched exactly and is case-sensitive. With `"Loop": true` the event repeats, so each cycle picks a new CommandArg.

## CommandArgs

Each CommandArg has the form `host|credKey|command1;command2;...`:

- `host`: host name or IP address. The port is always 22.
- `credKey`: a key in the credentials (see HandlerArgs). If the key is unknown or lacks a username or password, the CommandArg is skipped without an error.
- The command list: SFTP commands separated by `;`, run in order in one session, so `cd` carries over.

A CommandArg without all three parts ends the cycle at once, without its delays.

SFTP commands (lowercase; a command is recognised by how the text starts, and anything else is skipped):

| Command | What it does | Reserved word |
|---|---|---|
| `put <file>` | Uploads a local file to the current remote directory, overwriting a file with the same name. | `[localfile]`: a random file from `UploadDirectory`. |
| `get <file>` | Downloads a remote file to `<home>/Downloads`, replacing a local file with the same name. | `[remotefile]`: a random file in the current remote directory. |
| `cd <dir>` | Changes the remote directory. | `[remotedir]`: a random subdirectory of the current remote directory; `.` and `..` count as subdirectories. |
| `ls [dir]` | Lists a remote directory; without an argument, the current one. | `[remotedir]`, as for `cd`. |
| `rm <file>` | Deletes a remote file. | `[remotefile]`, as for `get`. |
| `mkdir <dir>` | Creates a remote directory unless it already exists. | `[randomname]`: a random lowercase name of 7-9 letters and digits. |

Instead of the reserved word you can give a path. If a reserved word finds nothing (for example an empty remote directory), that command is skipped. A command missing its argument (except `ls`) is skipped.

## HandlerArgs

| Key | Type | Default | Effect |
|---|---|---|---|
| `CredentialsFile` | string (path) | none | JSON file with the credentials. |
| `Credentials` | object | none | The same credentials inline. Wins over `CredentialsFile` when both are set. One of the two is required; without them an error is reported and nothing runs (with `Loop` true the handler checks again every second). |
| `UploadDirectory` | string (path) | `<home>/Downloads` | Folder that `[localfile]` picks from (top level only). Environment variables such as `%USERPROFILE%` are expanded. If the folder does not exist, the default is used. |
| `TimeBetweenCommandsMin` | integer (ms) | 0 | Lower bound of the random pause after each SFTP command. |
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
      "HandlerType": "Sftp",
      "HandlerArgs": {
        "Credentials": {
          "Version": "1",
          "Data": {
            "files1": {"username": "exampleuser", "password": "cGFzc3dvcmQ="}
          }
        },
        "UploadDirectory": "/home/ghosts/uploads",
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
            "192.0.2.10|files1|ls;put [localfile];get [remotefile];mkdir [randomname]",
            "192.0.2.10|files1|cd [remotedir];ls;rm [remotefile];cd ..",
            "192.0.2.11|files1|cd /srv/share;get report.txt"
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
- `<home>` is the home folder of the user the client runs as (for example `C:\Users\<user>` on Windows, `/home/<user>` on Linux).
- `[remotedir]` sometimes finds nothing even when subdirectories exist, if the directory also holds files; that `cd` or `ls` is then skipped.
- Command results are not reported; the report holds the host and the command list. A failed connection is reported as an error.
- Prefer `Credentials` when the timeline is managed from the server, so the timeline is self-contained.
