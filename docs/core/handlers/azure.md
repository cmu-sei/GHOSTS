# Azure Configuration

The Azure handler simulates a cloud user or administrator by running Azure CLI commands, for example creating storage containers and uploading blobs. Use `"HandlerType": "Azure"`. It needs the Azure CLI (`az`) on the PATH, signed in outside GHOSTS (for example with `az login` as the user the client runs as); the handler has no credential settings. It works on Linux and macOS; on Windows the CLI is installed as `az.cmd`, which the client cannot start by the name `az`.

## Commands

The Command is ignored; write `"az"` for readability. Each event:

1. Waits `DelayBefore`.
2. For each non-empty CommandArg, in order: fills in placeholders, then runs `az <CommandArg>`.
3. Waits `DelayAfter`.

Each command is reported to the server with its arguments and its standard output. The reported output accumulates: each report also contains the output of every earlier command in that handler. Standard error is written to the client log as an error.

## CommandArgs

Each CommandArg is the argument string for one `az` command, without the word `az`, for example `"storage container list --account-name <account>"`. No shell is involved, so pipes, redirection and shell variables do not work.

`{key}` in a CommandArg is replaced with the value of HandlerArg `key`. Text in braces that matches no HandlerArg is left as is.

## HandlerArgs

There are no fixed keys. Every HandlerArg defines a variable for the CommandArgs. Its value may contain these placeholders:

| Placeholder | Replaced with |
|---|---|
| `{guid}` | A new random GUID. |
| `{name}` | `file_<guid>_<yyyyMMddHHmmss>`, a new unique name. |
| `{random_file:<folder>}` | Full path of a random file directly in `<folder>`. `~` means the home folder of the client's user; `%VAR%` environment variables are expanded. |

Placeholders work only inside HandlerArg values, not directly in CommandArgs. They are resolved once each time the handler runs through its events, so every CommandArg in that pass sees the same values; with `"Loop": true` the next pass gets new ones. If a `{random_file:...}` folder is missing or empty, the handler fails.

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Azure",
      "HandlerArgs": {
        "account": "<storage-account-name>",
        "container": "ghosts-{guid}",
        "local_file": "{random_file:~/Documents}",
        "blob_name": "{name}"
      },
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": true,
      "TimeLineEvents": [
        {
          "Command": "az",
          "CommandArgs": [
            "storage container create --name {container} --account-name {account} --auth-mode login",
            "storage blob upload --file \"{local_file}\" --container-name {container} --name {blob_name} --account-name {account} --auth-mode login",
            "storage blob list --container-name {container} --account-name {account} --auth-mode login",
            "storage container delete --name {container} --account-name {account} --auth-mode login"
          ],
          "DelayBefore": 0,
          "DelayAfter": {"random": true, "min": 600000, "max": 1800000}
        }
      ]
    }
  ]
}
```

## Notes

- HandlerArg values are inserted as they are and the command line is split at spaces, so put quotes around a value that can contain spaces, such as a file path (`\"{local_file}\"` in JSON).
- `DelayBefore` and `DelayAfter` are milliseconds: a number, or `{"random": true, "min": ..., "max": ...}`. A string such as `"5000"` counts as 0. `delay-jitter` is not supported.
- Commands run one after another, each waiting for the previous to finish, and there is no wait between them. A failing command does not stop the rest.
- Nothing is added to the command line; TLS certificate checking follows the CLI's own configuration.
