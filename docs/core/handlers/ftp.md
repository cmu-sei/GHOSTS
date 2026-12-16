# FTP Configuration

The FTP handler logs in to FTP servers and uploads, downloads or deletes a random file, as a user moving files to and from a server would. Use `"HandlerType": "Ftp"`. It runs on Windows, Linux and macOS clients and needs a plain FTP server (no TLS) that accepts username and password login.

## Commands

| Command | What it does |
|---|---|
| `random` | Picks one CommandArg at random, chooses one action (upload, download or delete) by the probability HandlerArgs, and runs it. |
| anything else | Runs nothing; the event only waits `DelayBefore` and `DelayAfter`. |

`random` is matched exactly and is case-sensitive. With `"Loop": true` the event repeats, so each cycle picks a new CommandArg and action.

## CommandArgs

Each CommandArg has the form `host|credKey`:

- `host`: host name or IP address, optionally with a port (`192.0.2.10:2121`). Default port 21.
- `credKey`: a key in the credentials (see HandlerArgs). If the key is unknown or lacks a username or password, the CommandArg is skipped without an error.

A CommandArg without `|` ends the cycle at once, without its delays. There are no reserved words.

The actions work in the FTP login directory only:

| Action | What it does |
|---|---|
| upload | Uploads a random file from `UploadDirectory`, overwriting a remote file with the same name. |
| download | Downloads a random entry of the remote listing to `<home>/Downloads`, replacing a local file with the same name. |
| delete | Deletes a random entry of the remote listing. |

## HandlerArgs

| Key | Type | Default | Effect |
|---|---|---|---|
| `CredentialsFile` | string (path) | none | JSON file with the credentials. |
| `Credentials` | object | none | The same credentials inline. Wins over `CredentialsFile` when both are set. One of the two is required; without them the handler does nothing. |
| `upload-probability` | integer 0-100 | 40 | Chance (%) that a cycle uploads. |
| `download-probability` | integer 0-100 | 40 | Chance (%) that a cycle downloads. |
| `deletion-probability` | integer 0-100 | 20 | Chance (%) that a cycle deletes. |
| `UploadDirectory` | string (path) | `<home>/Downloads` | Folder that uploads pick from (top level only). Environment variables such as `%USERPROFILE%` are expanded. If the folder does not exist, the default is used. |
| `delay-jitter` | integer 0-50 | 0 | Varies `DelayAfter` randomly by up to ± this percentage. Other values become 0. |

A probability outside 0-100 falls back to its default; a value that is not a number is ignored. If the three add up to more than 100, all three fall back to 40/40/20. If they add up to less than 100, the rest is the chance that a cycle does nothing.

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
      "HandlerType": "Ftp",
      "HandlerArgs": {
        "Credentials": {
          "Version": "1",
          "Data": {
            "ftp1": {"username": "exampleuser", "password": "cGFzc3dvcmQ="}
          }
        },
        "upload-probability": 40,
        "download-probability": 40,
        "deletion-probability": 20,
        "UploadDirectory": "C:\\ghosts_data\\uploads",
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
            "192.0.2.10|ftp1",
            "192.0.2.11:2121|ftp1"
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
- Download and delete pick from the names in the remote listing, which can include directories; picking a directory fails and is reported as an error. Keep only files in the FTP login directory.
- The report holds the host and the action. A failed action is reported as an error.
