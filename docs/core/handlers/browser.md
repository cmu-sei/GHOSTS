# Web Browser Handler Configuration

The browser handlers drive a real web browser through Selenium WebDriver to simulate a user browsing, clicking, typing and downloading. Use HandlerType `BrowserChrome`, `BrowserFirefox` or `BrowserEdge`; they run on Linux, Windows and macOS and need the browser installed.

The browser opens when the handler starts and navigates to `Initial` (use `about:blank` for an empty page). The events then run in order; with `"Loop": true` they repeat in the same browser.

## Prerequisites

Each browser needs a WebDriver that matches its major version. GHOSTS uses a driver in the folder of the GHOSTS executable first; otherwise Selenium Manager looks on `PATH` and, with internet access, downloads one.

- Firefox: geckodriver ships with GHOSTS, except in the `linux-arm64` build ([download](https://github.com/mozilla/geckodriver/releases)).
- Chrome: [chromedriver](https://googlechromelabs.github.io/chrome-for-testing/) is not bundled.
- Edge: [msedgedriver](https://developer.microsoft.com/en-us/microsoft-edge/tools/webdriver/) is not bundled.

Firefox is started from `/bin/firefox`, then `/usr/bin/firefox`, then the `FirefoxInstallLocation` set in `application.json`. On Linux, run GHOSTS as a normal user, not root.

## Commands

The `Command` value must match exactly (case-sensitive). Unknown commands are ignored.

| Command | What it does |
|---------|--------------|
| `browse` | Opens one URL, or sends one request described in JSON. |
| `random` | Visits random URLs from CommandArgs, and sometimes follows links on the site. Keeps running (see Notes). |
| `randomalt` | Like `random`, but clicks links on the page and fills in `<gf>` forms. Keeps running (see Notes). |
| `crawl` | Crawls each site in CommandArgs in a new, separate browser. Chrome and Firefox only. |
| `download` | Clicks the element found by an XPath, for example a download link. |
| `type` | Types text into the element with the given `name` attribute. |
| `typebyid` | Types text into the element with the given `id`. |
| `click`, `click.by.name` | Clicks the element with the given `name` attribute. |
| `clickbyid`, `click.by.id` | Clicks the element with the given `id`. |
| `click.by.linktext` | Clicks the link whose visible text matches exactly. |
| `click.by.cssselector` | Clicks the element found by a CSS selector. |
| `js.executescript` | Runs JavaScript in the page. Needs the `javascript-enable` HandlerArg. |
| `manage.window.size` | Resizes the browser window. |
| `outlook` | Uses Outlook Web Access (Exchange webmail). See Outlook Web Access below. |
| `blog` | Uses a Drupal blog. It has its own help page (Blog Helper). |
| `sharepoint` | Uses a SharePoint document library. It has its own help page (SharePoint Helper). |
| `social` | Uses a Pandora social-media site. It has its own help page (Social Helper). |
| `guacamole` | Uses an Apache Guacamole gateway. It has its own help page (Guacamole Helper). |

Element commands wait up to 10 seconds for the element to appear. If an event fails (for example, the element is not found or a CommandArg is missing), the error is logged and the rest of the events in that pass are skipped. With `"Loop": true`, the next pass starts again at the first event.

## CommandArgs

| Command | CommandArgs |
|---------|-------------|
| `browse` | `[0]`: an absolute URL, or a JSON request (see below). If the URL is missing or not valid, the event fails. |
| `random`, `randomalt` | One or more absolute URLs or JSON requests. One is picked at random each time. Invalid entries are skipped. |
| `crawl` | One or more start URLs, one per site. |
| `download` | `[0]`: XPath of the element to click. With no CommandArgs, nothing happens. |
| `type`, `typebyid` | `[0]`: the element's `name` (for `type`) or `id` (for `typebyid`). `[1]`: the text to type. |
| `click`, `click.by.name`, `clickbyid`, `click.by.id`, `click.by.linktext`, `click.by.cssselector` | `[0]`: the name, id, link text or CSS selector. |
| `js.executescript` | `[0]`: the script to run. |
| `manage.window.size` | `[0]`: width in pixels, `[1]`: height in pixels. |

If a required CommandArg is missing, the event fails.

### JSON requests

A `browse`, `random` or `randomalt` entry can be a JSON object (or a string starting with `{`) instead of a URL:

```json
{"Uri": "https://example.com/search", "Method": "POST", "FormValues": {"q": "report"}}
```

- `Uri`: the absolute URL. `Method`: `GET`, `POST`, `PUT` or `DELETE`. `Method` is required in this form; without it, nothing is sent.
- `GET` navigates to the URL.
- `POST`, `PUT` and `DELETE` first open the root of the site, then send `FormValues` form-encoded with `XMLHttpRequest`, and show the response as the page.
- `Headers`, `Body` and `Category` are accepted but have no effect.

### URL placeholders

Placeholders in URLs, including URLs in JSON requests, are replaced each time the URL is used:

| Placeholder | Replaced with |
|-------------|---------------|
| `{now}` | The local short date, for example `12/10/2026` (format depends on the system locale) |
| `{uuid}` | A new random UUID |
| `{c}` | One random letter (`l` and `I` are never used) |
| `{n}` | A random number from 0 to 999 |
| `{<name>}` | A random value from the `url-replace` HandlerArg |

## HandlerArgs

All values are optional. Boolean switches must be the string `"true"`. A JSON `true` (no quotes) makes the browser fail to start (with `"Loop": true` it tries again every minute), and `"True"` or any other string is ignored.

### Browser setup

| Key | Type | Default | Effect |
|-----|------|---------|--------|
| `isheadless` | `"true"` | off | Runs without a visible window. |
| `incognito` | `"true"` | off | Starts a private window. Chrome and Edge only; it has no effect on Firefox. |
| `blockimages` | `"true"` | off | Blocks images on Firefox. It currently has no effect on Chrome and Edge. |
| `blockstyles` | `"true"` | off | Blocks stylesheets on Firefox. It currently has no effect on Chrome and Edge. |
| `blockscripts` | `"true"` | off | Blocks JavaScript on Firefox. It currently has no effect on Chrome and Edge. Do not use it with `outlook`, `social` or `guacamole`. |
| `blockflash` | `"true"` | off | Disables the Flash plug-in on Firefox. It has no effect on Chrome and Edge. |
| `accept-insecure-certificates` | `"true"` | off | Accepts self-signed or otherwise invalid TLS certificates. |
| `javascript-enable` | any value | off | Allows `js.executescript`. The key only needs to be present; even `"false"` turns it on. |
| `ua-string` | string | browser default | Sets the user agent: `random` picks one from any of the client's `config/user-agents/*.txt` files, `strict` picks one from the browser's own file (`chrome.txt`, `edge.txt` or `firefox.txt`), and any other text is used as-is. |
| `command-line-args` | array of strings | none | Extra browser command-line arguments, for example `["--ignore-certificate-errors"]`. |
| `executable-location` | string | installed browser | Path to the browser program. Chrome and Edge only. |
| `browser-id` | string | random UUID | Tags the browser process so that GHOSTS can find and stop it on Linux. Set it only if you need a fixed tag. |

### Browsing behaviour

| Key | Type | Default | Effect |
|-----|------|---------|--------|
| `stickiness` | 0-100 | 0 | `random`, `randomalt`: chance (%) to stay on a site after opening it and follow its links. `crawl`: linked pages are followed on each site until more than this many have been browsed. |
| `stickiness-depth-min` | number | 1 | Fewest links to follow on a site you stay on. |
| `stickiness-depth-max` | number | 10 | Most links to follow, exclusive: `10` means up to 9. Must be at least `stickiness-depth-min`. |
| `visited-remember` | number | 5 | How many recently visited links are not chosen again. |
| `browse-probability` | 0-100 | 100 | `randomalt` only: chance (%) that each chosen URL or link is actually visited. Values outside 0-100 become 100. |
| `delay-jitter` | 0-50 | 0 | Varies `DelayAfter` by up to ± this percent. Other values become 0. It applies only once a `random`, `randomalt`, `outlook`, `blog`, `sharepoint` or `social` event has run. |
| `actions-before-restart` | number | off | `random`, `randomalt`: once the browser has loaded more than this many pages, it is closed. With `"Loop": true` a new browser starts after a 2-second pause, opens `Initial`, runs the events again from the first one, and the count starts again from 0; with `"Loop": false` the handler stops. |
| `url-replace` | array | none | Values for custom placeholders, for example `[{"team": ["red", "blue"]}, {"doc": ["plan", "memo"]}]` replaces `{team}` and `{doc}` in URLs with a random value from each list. |
| `crawl-site-depth` | number | 1 | `crawl`: how many link levels to follow from the start page. With `1`, only the start page is visited, and that crawl browser is not closed; with `2`, the start page and the pages it links to. Any value above 2 has no depth limit: links are followed at every level until more than `stickiness` pages have been browsed. |
| `crawl-proxy-local-url` | string | none | `crawl`: prefix added to links found inside an iframe with id `replay_iframe` (a pywb proxy replay). |
| `crawl-tasks-maximum` | number | 1 | Currently has no effect. All sites in a `crawl` event are crawled at the same time. |

## Delays

`DelayBefore` and `DelayAfter` are in milliseconds. Each is a number or `{"random": true, "min": 1000, "max": 5000}`; a string becomes 0.

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "BrowserFirefox",
      "Initial": "about:blank",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": true,
      "HandlerArgs": {
        "isheadless": "true",
        "blockimages": "true",
        "accept-insecure-certificates": "true",
        "stickiness": 60,
        "stickiness-depth-min": 2,
        "stickiness-depth-max": 6,
        "delay-jitter": 25,
        "url-replace": [
          {"section": ["news", "sports", "weather"]}
        ]
      },
      "TimeLineEvents": [
        {
          "Command": "browse",
          "CommandArgs": ["https://example.com/{section}?id={n}"],
          "DelayBefore": 0,
          "DelayAfter": 5000
        },
        {
          "Command": "random",
          "CommandArgs": [
            "https://example.com",
            "https://example.org",
            "https://example.net"
          ],
          "DelayBefore": 0,
          "DelayAfter": {"random": true, "min": 20000, "max": 60000}
        }
      ]
    }
  ]
}
```

## Notes

- `random` and `randomalt` keep running and never hand over to the next event, so put them last. `random` ends only when a site it stays on has no new link to follow; the next event then runs.
- In `random` and `randomalt`, `DelayAfter` is the wait between page visits, and `delay-jitter` is not applied to it.
- `randomalt` fills in forms wrapped in a `<gf>` element with a generated name, email address and text from the client's blog content file, then submits them. It opens links ending in `.htm` or `.html` directly and clicks all other links.
- On Firefox, `randomalt` clicks through the certificate warning page if one appears. Prefer `accept-insecure-certificates`.
- `crawl` starts one new browser per site, 5 seconds apart, with this handler's HandlerArgs. It follows only links on the same domain. `BrowserEdge` cannot crawl. With `"Loop": true`, each pass starts new crawl browsers, so use a long `DelayAfter`.
- Downloads are saved to `Downloads` in the user's home folder without a prompt.

## Outlook Web Access

The `outlook` command signs in to Exchange Outlook Web Access once, on its first event. Each later `outlook` event does one action, chosen at random: delete, create, read or reply. Nothing happens if `exchange-version` or the URL is missing or invalid, or, without `outlook-integrated-auth`, if the credential key or the credentials are missing or invalid.

| Key | Type | Default | Effect |
|-----|------|---------|--------|
| `exchange-version` | `"2013"`, `"2016"` or `"2019"` | required | The Exchange version of the OWA site. |
| `outlook-url` | string | required | The OWA URL. Overrides a `site:<url>` CommandArg. |
| `outlook-credential-key` | string | required | The key of the credential to sign in with. Overrides a `credentialKey:<key>` CommandArg. |
| `outlook-credentials` | object | none | Inline credentials. The entry must have `username`, `password` (base64) and `domain`. |
| `outlook-credentials-file` | string | none | Path to a JSON file in the same format. `outlook-credentials` wins if both are set, but the file is read first: if it cannot be read or parsed, `outlook` stops for as long as the handler runs, so leave this key out when using `outlook-credentials` alone. |
| `outlook-integrated-auth` | `"true"` | off | Signs in with Windows Integrated Authentication: GHOSTS opens the URL and waits up to a minute for the mailbox (if it does not appear, it tries again every 5 minutes, without end), and no credentials or credential key are needed. |
| `outlook-delete-probability`, `outlook-create-probability`, `outlook-read-probability`, `outlook-reply-probability` | 0-100 | see effect | Chance (%) of each action. Set all four. If they add up to 0 or to more than 100, the defaults are used: delete 10, create 30, read 30, reply 30. |
| `outlook-attachment-probability` | 0-100 | 0 | Chance (%) that a new email gets attachments. |
| `outlook-min-attachments`, `outlook-max-attachments` | number | 0 | Number of attachments, picked from min to max-1. |
| `outlook-max-attachments-size` | number | 10 | Total attachment size limit in MB. |
| `outlook-uploads-directory` | string | `~/Downloads` | Folder that attachments are taken from. Environment variables are expanded. |
| `outlook-save-attachment-probability` | 0-100 | 0 | Chance (%) to save attachments when reading an email. |
| `outlook-email-domain-addresses` | array of strings | none | Addresses used for `Random` recipients. |
| `delay-jitter` | 0-50 | 0 | See above. |

The `create` action reads the event's CommandArgs as an 8-item email: `From` (`CurrentUser`), `To`, `Cc`, `Bcc`, `Subject`, `Body`, `BodyType` (`PlainText`, `HTML` or `RTF`) and `Attachments`. `To`, `Cc`, `Bcc`, `Subject` and `Body` can be `Random`. Any other number of CommandArgs makes `create` fail, so set the URL and credential key in HandlerArgs.

If sign-in fails, it is retried every 5 minutes. After more than 10 failed actions, or any unexpected error, the browser restarts.

Credentials format:

```json
{"Version": "1", "Data": {"mailuser": {"username": "jdoe", "password": "cGFzc3dvcmQ=", "domain": "EXAMPLE"}}}
```
