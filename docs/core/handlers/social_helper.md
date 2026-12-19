# Social Helper Configuration

The `social` command makes a browser handler (`BrowserChrome`, `BrowserFirefox` or `BrowserEdge`) use Pandora social-media sites: it posts, likes and browses. Each site runs one Pandora theme: `default` (the older Socializer look), `discord`, `facebook`, `instagram`, `linkedin`, `reddit` or `x`. It needs a folder of post content on the client.

## Commands

| Command | What it does |
|---------|--------------|
| `social` | Each event opens one of the sites at random and does one action: post, like or browse. The first event only opens a site and detects its theme. |

The `Command` value must match exactly (case-sensitive). Unknown commands are ignored.

The actions are:

| Action | What it does |
|--------|--------------|
| post | Posts the `post.txt` of a random post folder for the site's theme. On the `default` theme, an image from the same folder may be added. |
| like | Likes the first post in the feed. |
| browse | Opens the author of the first post in the feed. It does something only on the `default` and `facebook` themes. |

The first action on each theme is always a post.

## CommandArgs

One or more `site:<url>` entries, one per Pandora site, for example `site:http://social.example.com`. URLs are lower-cased, and `http://` is added if no scheme is given. They are read once, on the first `social` event. Without any `site:` entry, `social` stops for as long as the handler runs, even across browser restarts.

## HandlerArgs

| Key | Type | Default | Effect |
|-----|------|---------|--------|
| `social-version` | string | required | Any value, for example `"1.0"`. It is only shown in reports. Without it, every `social` event fails and restarts the browser. |
| `social-content-directory` | string | required | Folder with the post content (see below). Environment variables are expanded. If it does not exist or has no subfolders, `social` stops for as long as the handler runs. |
| `social-topiclist` | string | all topics | Text naming the topics to use, for example `"sports,travel"`. A topic folder is used if its name appears in this text (case-insensitive). If no folder matches, all are used. |
| `social-post-probability` | 0-100 | 0 | Chance (%) of a post. |
| `social-like-probability` | 0-100 | 0 | Chance (%) of a like. |
| `social-browse-probability` | 0-100 | 0 | Chance (%) of a browse. |
| `social-addimage-probability` | 0-100 | 0 | Chance (%) that a post includes an image (`default` theme only). |
| `social-username` | string | none | The Pandora user to act as. Before each action the helper logs in as this user on the site's `/login` page, if it is not that user already. Posts use this name as the author. |
| `social-use-unique-user` | `"true"` or `"false"` | `"true"` | Only used without `social-username`. `"true"` reads the author name from the page before every post; any other value reads it once and reuses it. |
| `delay-jitter` | 0-50 | 0 | Varies `DelayAfter` by up to ± this percent. Other values become 0. |

Like, browse and post are checked in that order. Their sum is not checked: keep it at 100 or less. If it is less than 100, the remaining chance is an event with no action. Values outside 0-100 become 0.

`DelayBefore` and `DelayAfter` are in milliseconds. Each is a number or `{"random": true, "min": 1000, "max": 5000}`; a string becomes 0.

## Content folder

```text
<social-content-directory>/
  <theme>/            one folder per theme name, for example default, facebook, x
    <topic>/          any name
      <post>/         any name
        post.txt      the post text; with several lines, the first is also the title where the theme has one
        image1.png    optional, image*.png or image*.jpg (default theme only)
```

There must be a folder for every theme that the sites use. If a post finds no content for the theme, `social` stops for as long as the handler runs, even across browser restarts.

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
        "social-version": "1.0",
        "social-content-directory": "/opt/ghosts/social",
        "social-post-probability": 40,
        "social-like-probability": 30,
        "social-browse-probability": 30,
        "social-addimage-probability": 50,
        "social-username": "jdoe",
        "delay-jitter": 25
      },
      "TimeLineEvents": [
        {
          "Command": "social",
          "CommandArgs": [
            "site:http://social.example.com",
            "site:http://facebook.example.com",
            "site:http://x.example.com"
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

- If a site cannot be reached, the event does nothing and the site is tried again on a later event.
- If an older Pandora login page does not offer the site's theme, the helper keeps the random user that Pandora assigned instead of `social-username`.
- Any unexpected error closes the browser after a 20-second pause. With `"Loop": true` a new browser starts about 1 minute later; with `"Loop": false` the handler stops.
- Do not set `blockscripts`: the helper needs JavaScript.
