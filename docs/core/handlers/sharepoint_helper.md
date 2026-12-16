# Sharepoint Helper Configuration

The `sharepoint` command makes a browser handler (`BrowserChrome`, `BrowserFirefox` or `BrowserEdge`) use the document library of an on-premises SharePoint 2013 or 2019 site: it signs in, then downloads, uploads and deletes documents. The site must accept the username and password in the URL (basic or NTLM authentication).

## Commands

| Command | What it does |
|---------|--------------|
| `sharepoint` | The first `sharepoint` event signs in and opens the document library; it does nothing else. Each later `sharepoint` event does one action, chosen at random by the probabilities below. |

The `Command` value must match exactly (case-sensitive). Unknown commands are ignored.

The actions are:

| Action | What it does |
|--------|--------------|
| download | Selects a random document and clicks Download. The file goes to the browser's download folder. |
| upload | Uploads a random file from `sharepoint-upload-directory`. |
| delete | Selects a random document and deletes it. |

## CommandArgs

CommandArgs are `key:value` strings. They are read once, on the first `sharepoint` event.

| CommandArg | Required | Meaning |
|------------|----------|---------|
| `site:<url>` | yes | The site's base URL, for example `site:http://portal.example.com`. It is lower-cased, and `http://` is added if no scheme is given. |
| `credentialKey:<key>` | yes | The key of the credential to sign in with. |

If either is missing, or the key is not in the credentials, the `sharepoint` command stops for as long as the handler runs, even across browser restarts.

## HandlerArgs

| Key | Type | Default | Effect |
|-----|------|---------|--------|
| `sharepoint-version` | string | required | `"2013"` uses `<site>/Documents/Forms/Allitems.aspx`. `"2019"` uses `<site>/Shared Documents/Forms/Allitems.aspx` and switches to the classic view. With any other value, or none, `sharepoint` does nothing. |
| `sharepoint-download-probability` | 0-100 | off | Chance (%) of download. |
| `sharepoint-upload-probability` | 0-100 | off | Chance (%) of upload. |
| `sharepoint-deletion-probability` | 0-100 | off | Chance (%) of delete. |
| `sharepoint-upload-directory` | string | `~/Downloads` | Folder that uploads are taken from. Environment variables are expanded. If the folder does not exist, `~/Downloads` is used. |
| `sharepoint-credentials` | object | none | Inline credentials (see below). |
| `sharepoint-credentials-file` | string | none | Path to a JSON file with the credentials. `sharepoint-credentials` wins if both are set, but the file is read first: if it cannot be read or parsed, `sharepoint` stops for as long as the handler runs, so leave this key out when using `sharepoint-credentials` alone. |
| `delay-jitter` | 0-50 | 0 | Varies `DelayAfter` by up to ± this percent. Other values become 0. |

Set all three probabilities. If they add up to more than 100, or to 0, `sharepoint` does nothing. If they add up to less than 100, the remaining chance is an event with no action. Values outside 0-100 become 0.

Credentials format (the password is base64-encoded UTF-8):

```json
{"Version": "1", "Data": {"spuser": {"username": "jdoe", "password": "cGFzc3dvcmQ="}}}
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
        "sharepoint-version": "2019",
        "sharepoint-download-probability": 50,
        "sharepoint-upload-probability": 35,
        "sharepoint-deletion-probability": 15,
        "sharepoint-upload-directory": "/home/user/uploads",
        "delay-jitter": 20,
        "sharepoint-credentials": {
          "Version": "1",
          "Data": {
            "spuser": {"username": "jdoe", "password": "cGFzc3dvcmQ="}
          }
        }
      },
      "TimeLineEvents": [
        {
          "Command": "sharepoint",
          "CommandArgs": [
            "site:http://portal.example.com",
            "credentialKey:spuser"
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

- One handler uses one SharePoint site. Use another handler for another site.
- If sign-in fails, it is retried every 5 minutes, up to 10 times; then `sharepoint` stops for as long as the handler runs, even across browser restarts.
- After more than 3 failed actions, or any unexpected error, the browser closes. With `"Loop": true` a new browser starts about 1 minute later (an unexpected error adds a 20-second pause first) and signs in again; with `"Loop": false` the handler stops.
