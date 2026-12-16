# Notepad Configuration

Simulates a user creating, editing, deleting and viewing text files in Notepad. HandlerType `Notepad`. Windows only (starts `notepad.exe`); on other operating systems the handler does nothing.

## Commands

The Command is ignored. For every event the handler first rolls `execution-probability`, then picks one action from the probabilities in HandlerArgs and reports that action as the command:

| Action | Effect |
| --- | --- |
| `create` | Writes random text to a new `<random name>.txt` in `output-directory` and opens it in Notepad. |
| `modify` | Appends random text to a random `.txt` file in `output-directory` and opens it in Notepad. |
| `delete` | Deletes a random `.txt` file in `output-directory`. Opens nothing. |
| `view` | Opens a random `.txt` file from `input-directory` in Notepad. |

`modify` and `view` fall back to `create` when `input-directory` has no `.txt` files; `delete` falls back to `create` when `output-directory` has none. `modify` checks `input-directory` but edits a file in `output-directory`. When the two are different folders and only `output-directory` has no `.txt` files, `modify` opens an empty Notepad and is still reported; when only `input-directory` has none, it creates a file instead. If the four probabilities add up to less than 100, the rest is the chance that an event does nothing (DelayAfter is still waited).

## CommandArgs

Not used. Use `[]`.

## HandlerArgs

| Key | Type | Default | Effect |
| --- | --- | --- | --- |
| `execution-probability` | int 0–100 | `100` | Chance that an event does anything at all. |
| `creation-probability` | int 0–100 | `25` | Chance of `create`. |
| `modification-probability` | int 0–100 | `25` | Chance of `modify`. |
| `deletion-probability` | int 0–100 | `25` | Chance of `delete`. |
| `view-probability` | int 0–100 | `25` | Chance of `view`. |
| `output-directory` | string | `%TEMP%\ghosts` | Folder for `create`, `modify` and `delete`. `%VAR%` is expanded; created if missing. |
| `input-directory` | string | `%TEMP%\ghosts` | Folder for `view`. `%VAR%` is expanded; created if missing. |
| `min-paragraphs` | int > 0 | `1` | Fewest paragraphs of random text written per `create`/`modify`. |
| `max-paragraphs` | int > 0 | `10` | Most paragraphs. Less than `min-paragraphs` is raised to it. |
| `delay-jitter` | int | `0` | Varies DelayAfter by ± this percentage (0–50; other values mean 0). |

A probability outside 0–100 or not a number is ignored (the default stays). If the four action probabilities add up to more than 100, or to 0, all four are reset to 25.

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Notepad",
      "HandlerArgs": {
        "execution-probability": 100,
        "creation-probability": 40,
        "modification-probability": 30,
        "deletion-probability": 10,
        "view-probability": 20,
        "input-directory": "C:\\ghosts_data\\uploads",
        "output-directory": "C:\\ghosts_data\\uploads",
        "min-paragraphs": 4,
        "max-paragraphs": 15,
        "delay-jitter": 50
      },
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": true,
      "TimeLineEvents": [
        {
          "Command": "random",
          "CommandArgs": [],
          "DelayBefore": 0,
          "DelayAfter": 20000
        }
      ]
    }
  ]
}
```

## Notes

- DelayBefore and DelayAfter are in milliseconds: a number, or `{"random": true, "min": 1000, "max": 5000}`. A string counts as 0.
- Notepad stays open after an action; it is closed (killed if needed) when the next action opens Notepad again.
- Files are written directly by the client, not typed into Notepad.
