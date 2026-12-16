# WMI Configuration

The WMI handler queries remote Windows hosts over WMI (operating system, BIOS, processes, users and so on), as an administrator or management tool would. Use `"HandlerType": "Wmi"`. The Windows client queries through CIM over WinRM; Linux and macOS clients run impacket's `wmiquery.py`, which must be on the PATH.

## Commands

| Command | What it does |
|---|---|
| `random` | Picks one CommandArg at random and runs its queries against that host. |
| anything else | Runs nothing; the event only waits `DelayBefore` and `DelayAfter`. |

`random` is matched exactly and is case-sensitive. With `"Loop": true` the event repeats, so each cycle picks a new CommandArg.

## CommandArgs

Each CommandArg has the form `host|credKey|query1;query2;...`:

- `host`: host name or IP address of the Windows target.
- `credKey`: a key in the credentials (see HandlerArgs). If the credential has no `domain`, the host name is used as the domain, which suits local accounts. Set `domain` for domain accounts. A missing username or password is reported as an error.
- The query list: query names separated by `;`, run in order.

A CommandArg without all three parts ends the cycle at once, without its delays.

Query names:

| Name | Queries |
|---|---|
| `GetOperatingSystem` | `Win32_OperatingSystem` |
| `GetBios` | `Win32_BIOS` |
| `GetProcessor` | `Win32_Processor` |
| `GetUserList` | `Win32_UserAccount` (Windows client), `Win32_LoggedOnUser` (Linux/macOS client) |
| `GetNetworkInfo` | `Win32_NetworkAdapter` |
| `GetFilesList` | `Win32_Directory`: every directory on the target (Windows client), only `C:\Windows` (Linux/macOS client) |
| `GetProcessList` | `Win32_Process` |

- **Windows client:** names are case-sensitive; any other text is skipped. Raw WQL is not supported.
- **Linux/macOS client:** names are case-insensitive; any other text is sent to `wmiquery.py` as a raw WQL query, for example `SELECT Name FROM Win32_Service`. A raw query must not contain `;`.

## HandlerArgs

| Key | Type | Default | Effect |
|---|---|---|---|
| `CredentialsFile` | string (path) | none | JSON file with the credentials. |
| `Credentials` | object | none | The same credentials inline. Wins over `CredentialsFile` when both are set. One of the two is required; without them an error is reported and nothing runs (with `Loop` true the handler checks again every second). |
| `TimeBetweenCommandsMin` | integer (ms) | 0 | Lower bound of the random pause after each query. |
| `TimeBetweenCommandsMax` | integer (ms) | 0 | Upper bound of that pause. The pause only happens when both are above 0 and Min is less than Max. |
| `delay-jitter` | integer 0-50 | 0 | Varies `DelayAfter` randomly by up to ± this percentage. Other values become 0. |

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
      "HandlerType": "Wmi",
      "HandlerArgs": {
        "Credentials": {
          "Version": "1",
          "Data": {
            "wmi1": {"username": "exampleuser", "password": "cGFzc3dvcmQ=", "domain": "EXAMPLE"}
          }
        },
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
            "192.0.2.10|wmi1|GetOperatingSystem;GetBios;GetProcessor",
            "192.0.2.11|wmi1|GetUserList;GetNetworkInfo;GetProcessList"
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
- Query results are not kept or reported; the report holds the host and the query list and is sent even when queries fail. Failures only show in the client log.
- Windows client: if the connection or its connection test to a host fails, the error is reported, the queries of that CommandArg are skipped and no activity is reported; the next CommandArg tries again.
- Windows client: `GetFilesList` enumerates every directory on the target and can take a long time.
- Linux/macOS client: if `wmiquery.py` is not on the PATH, queries are skipped and only logged.

Preparing targets:

- A domain administrator account is the simplest choice. Another account needs remote WMI rights on the target (for example, membership in the target's local `Administrators` group).
- Windows client (WinRM): WinRM must be enabled on the target (`winrm quickconfig`). When you connect by IP address or outside a domain, add the targets to the client's WinRM TrustedHosts in an elevated PowerShell: show the list with `winrm g winrm/config/client`, set it with `winrm s winrm/config/client '@{TrustedHosts="*"}'` (or list specific hosts instead of `*`).
- Linux/macOS client (impacket over DCOM): open WMI on the target's firewall:

```
netsh advfirewall firewall set rule group="windows management instrumentation (wmi)" new enable=yes
netsh advfirewall firewall set rule group="remote administration" new enable=yes
```
