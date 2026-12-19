# Watcher Configuration

Watches files and folders: reports changes to a file, or keeps a folder below a size limit by deleting files. HandlerType `Watcher`. Runs on any OS.

## Commands

| Command | Effect |
| --- | --- |
| `folder` | Folder size watcher. Whenever a file in the folder (or a subfolder) changes size, the folder's total size is checked; if it is above `size`, files are deleted until it is under. Each deletion is reported as `folder-delete`. |
| anything else | File watcher. Reports `file-changed` each time the watched file, or a file directly in the watched folder, is changed (at most once per second per change). |

`folder` is case-sensitive: `Folder` sets up a file watcher.

## CommandArgs

### `folder`

`key:value` entries, in any order. Keys are case-sensitive.

| Entry | Effect |
| --- | --- |
| `path:<folder>` | Required. Folder to watch; `%VAR%` is expanded. Must exist. Files in subfolders count toward the size and can be deleted. |
| `size:<MB>` | Required. Size limit in MB (whole number). |
| `deletionApproach:oldest\|largest\|random` | Which files to delete first: `oldest` (by creation time), `largest`, or `random`. Default `random`; an unknown value means `random`. |

If `path` or `size` is missing or invalid, or the folder does not exist, the watcher is not set up (only logged).

### File watcher

| Index | Effect |
| --- | --- |
| 0 | Required. File or folder to watch; `%VAR%` is expanded. Must exist, otherwise the watcher is not set up (only logged). For a folder, only files directly in it are watched. |
| 1 and later | Ignored. |

## HandlerArgs

None.

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Watcher",
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": false,
      "TimeLineEvents": [
        {
          "Command": "file",
          "CommandArgs": ["C:\\Temp\\test.txt"],
          "DelayBefore": 0,
          "DelayAfter": 0
        },
        {
          "Command": "folder",
          "CommandArgs": ["path:%USERPROFILE%\\Downloads", "size:2000", "deletionApproach:oldest"],
          "DelayBefore": 0,
          "DelayAfter": 0
        }
      ]
    }
  ]
}
```

## Notes

- All watchers in the handler are set up at once and run until the client stops the handler. DelayBefore, DelayAfter and `Loop` have no effect.
- Watching a browser download folder can delete a file that is still downloading, which makes that download fail.
