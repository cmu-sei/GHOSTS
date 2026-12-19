# Aws Configuration

The Aws handler simulates a cloud user or administrator by running AWS CLI commands, for example creating S3 buckets and copying files. Use `"HandlerType": "Aws"`. It works on any platform where the AWS CLI (`aws`) is on the PATH. Configure the CLI with credentials and a default region outside GHOSTS (for example with `aws configure` or `AWS_*` environment variables for the user the client runs as); the handler has no credential settings.

## Commands

The Command is ignored; write `"aws"` for readability. Each event:

1. Waits `DelayBefore`.
2. For each non-empty CommandArg, in order: fills in placeholders, then runs `aws <CommandArg> --no-verify`.
3. Waits `DelayAfter`.

`--no-verify` is added to every command and turns off TLS certificate checking (it is accepted as short for `--no-verify-ssl`), so private or lab endpoints with self-signed certificates work.

Each command is reported to the server with its arguments and its standard output. The reported output accumulates: each report also contains the output of every earlier command in that handler. Standard error is written to the client log as an error.

## CommandArgs

Each CommandArg is the argument string for one `aws` command, without the word `aws`, for example `"s3 ls"`. No shell is involved, so pipes, redirection and shell variables do not work.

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
      "HandlerType": "Aws",
      "HandlerArgs": {
        "bucket": "ghosts-{guid}",
        "local_file": "{random_file:~/Documents}",
        "object_name": "{name}"
      },
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": true,
      "TimeLineEvents": [
        {
          "Command": "aws",
          "CommandArgs": [
            "s3api create-bucket --bucket {bucket}",
            "s3 cp \"{local_file}\" s3://{bucket}/{object_name}",
            "s3 ls s3://{bucket}/",
            "s3 rm s3://{bucket} --recursive",
            "s3api delete-bucket --bucket {bucket}"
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

- `DelayBefore` and `DelayAfter` are milliseconds: a number, or `{"random": true, "min": ..., "max": ...}`. A string such as `"5000"` counts as 0. `delay-jitter` is not supported.
- HandlerArg values are inserted as they are and the command line is split at spaces, so put quotes around a value that can contain spaces, such as a file path (`\"{local_file}\"` in JSON).
- Commands run one after another, each waiting for the previous to finish, and there is no wait between them. A failing command does not stop the rest.
- To target a non-AWS endpoint (for example a lab S3 service), add `--endpoint-url https://...` to each CommandArg or set it in the CLI configuration.
