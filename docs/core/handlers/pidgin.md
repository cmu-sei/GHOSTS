# Pidgin Configuration

The Pidgin handler simulates instant-messaging traffic: it logs in to an XMPP (Jabber) server and sends short chat messages to other users. Use `"HandlerType": "Pidgin"`. Despite the name, it does not use the Pidgin application; the client speaks XMPP itself, so it works on any platform. You need a reachable XMPP server and an account on it for the client to log in with.

## Commands

The Command is ignored; any value (for example `random`) works. Each event does the following:

1. Waits `DelayBefore`.
2. Picks a number of messages N, a random whole number from `RepliesMin` to `RepliesMax` (both included).
3. Sends N messages. Each goes to a recipient chosen at random from the CommandArgs and contains 3 to 11 random everyday words (for example "Quick question meeting tomorrow sounds good"). Between messages it waits a random time from `TimeBetweenMessagesMin` to `TimeBetweenMessagesMax`.
4. Waits `DelayAfter`.

Every message uses a new connection: connect, optional STARTTLS, log in, send one message, disconnect.

## CommandArgs

A list of recipient JIDs, for example `"bob@chat.example.org"`. Recipients are picked at random, so a JID may receive several messages in one event and another none. An event with no CommandArgs is skipped, including its `DelayAfter`. Empty strings are skipped without sending.

## HandlerArgs

| Key | Type | Default | Effect |
|---|---|---|---|
| `xmpp-server` | string | none, required | Host name or IP address of the XMPP server to connect to. |
| `xmpp-port` | integer | 5222 | TCP port of the server. |
| `xmpp-username` | string | none, required | Account name used to log in (SASL PLAIN), normally the part of the JID before the `@`. |
| `xmpp-password` | string | none, required | Account password, in plain text. |
| `xmpp-domain` | string | none, required | XMPP domain of the account, for example `chat.example.org`. Can differ from `xmpp-server`. |
| `xmpp-use-tls` | true/false | false | `true`: upgrade the connection with STARTTLS before logging in; if the server refuses STARTTLS, no message is sent. The server certificate is not validated. `false`: no encryption, so the password crosses the network in clear text. |
| `TimeBetweenMessagesMin` | integer (ms) | 4000 | Shortest wait between messages in one event. |
| `TimeBetweenMessagesMax` | integer (ms) | 10000 | Longest wait between messages in one event. |
| `RepliesMin` | integer | 1 | Fewest messages per event. |
| `RepliesMax` | integer | 6 | Most messages per event. |
| `delay-jitter` | integer 0-50 | 0 | Varies the wait between messages and `DelayAfter` randomly by up to ± this percentage. Other values become 0. |

If any required key is missing, the handler logs an error and sends nothing; with `Loop` true it checks again (and logs again) every second. Numbers may be written as JSON numbers or strings; negative or unreadable numbers keep the default.

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Pidgin",
      "HandlerArgs": {
        "xmpp-server": "192.0.2.30",
        "xmpp-port": 5222,
        "xmpp-username": "alice",
        "xmpp-password": "<password>",
        "xmpp-domain": "chat.example.org",
        "xmpp-use-tls": true,
        "TimeBetweenMessagesMin": 5000,
        "TimeBetweenMessagesMax": 15000,
        "RepliesMin": 2,
        "RepliesMax": 5,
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
            "bob@chat.example.org",
            "carol@chat.example.org"
          ],
          "DelayBefore": 0,
          "DelayAfter": {"random": true, "min": 60000, "max": 300000}
        }
      ]
    }
  ]
}
```

## Notes

- `DelayBefore` and `DelayAfter` are milliseconds: a number, or `{"random": true, "min": ..., "max": ...}`. A string such as `"5000"` counts as 0. `delay-jitter` does not apply to `DelayBefore`.
- Keep `RepliesMin` at or below `RepliesMax`, and `TimeBetweenMessagesMin` at or below `TimeBetweenMessagesMax`; otherwise the event stops with an error.
- The handler only sends. It does not read or answer incoming messages.
- Only STARTTLS on the normal port is supported, not direct TLS (port 5223). The server must offer SASL PLAIN.
- A message whose STARTTLS or login fails is logged as an error but still reported to the server as sent.
- A message that fails otherwise (for example the server cannot be reached) is only logged, not reported to the server.
