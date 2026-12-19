# Blog Helper Configuration

The `blog` command makes a browser handler (`BrowserChrome`, `BrowserFirefox` or `BrowserEdge`) use a Drupal blog: it signs in, then browses, posts, replies to and deletes blog posts. It needs a Drupal 7 site with the Blog module and a user account on it.

## Commands

| Command | What it does |
|---------|--------------|
| `blog` | The first `blog` event signs in to the site and does nothing else. Each later `blog` event does one action, chosen at random by the probabilities below. |

The `Command` value must match exactly (case-sensitive). Unknown commands are ignored.

The actions are:

| Action | What it does | Reported as |
|--------|--------------|-------------|
| browse | Opens `<site>/blog`, goes to a random page of posts and opens a random post. | `download` |
| upload | Opens `<site>/node/add/blog` and posts a random entry from the blog content file. | `upload` |
| reply | Browses to a random post and adds a comment from the blog reply file. | `reply` |
| delete | Browses to a random post and deletes it through its Edit tab. The user must be allowed to delete other users' posts. | `delete` |

## CommandArgs

CommandArgs are `key:value` strings. They are read once, on the first `blog` event.

| CommandArg | Required | Meaning |
|------------|----------|---------|
| `site:<url>` | yes | The blog's base URL, for example `site:http://blog.example.com`. It is lower-cased, and `http://` is added if no scheme is given. |
| `credentialKey:<key>` | yes | The key of the credential to sign in with. |

If either is missing, or the key is not in the credentials, the `blog` command stops for as long as the handler runs, even across browser restarts.

## HandlerArgs

| Key | Type | Default | Effect |
|-----|------|---------|--------|
| `blog-version` | string | required | Must be `"drupal"`. With any other value, or none, `blog` does nothing. |
| `blog-browse-probability` | 0-100 | off | Chance (%) of browse. |
| `blog-upload-probability` | 0-100 | off | Chance (%) of upload. |
| `blog-reply-probability` | 0-100 | off | Chance (%) of reply. |
| `blog-deletion-probability` | 0-100 | off | Chance (%) of delete. |
| `blog-credentials` | object | none | Inline credentials (see below). |
| `blog-credentials-file` | string | none | Path to a JSON file with the credentials. `blog-credentials` wins if both are set, but the file is read first: if it cannot be read or parsed, `blog` stops for as long as the handler runs, so leave this key out when using `blog-credentials` alone. |
| `delay-jitter` | 0-50 | 0 | Varies `DelayAfter` by up to ± this percent. Other values become 0. |

Set all four probabilities. If they add up to more than 100, or to 0, `blog` does nothing. If they add up to less than 100, the remaining chance is an event with no action. Values outside 0-100 become 0.

Credentials format (the password is base64-encoded UTF-8):

```json
{"Version": "1", "Data": {"bloguser": {"username": "jdoe", "password": "cGFzc3dvcmQ="}}}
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
        "blog-version": "drupal",
        "blog-browse-probability": 40,
        "blog-upload-probability": 25,
        "blog-reply-probability": 25,
        "blog-deletion-probability": 10,
        "delay-jitter": 20,
        "blog-credentials": {
          "Version": "1",
          "Data": {
            "bloguser": {"username": "jdoe", "password": "cGFzc3dvcmQ="}
          }
        }
      },
      "TimeLineEvents": [
        {
          "Command": "blog",
          "CommandArgs": [
            "site:http://blog.example.com",
            "credentialKey:bloguser"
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

- One handler uses one blog site. Use another handler for another site.
- Sign-in uses the login form on the site's front page. If sign-in fails, `blog` stops for as long as the handler runs, even across browser restarts.
- Post content comes from `config/blog-content.csv`: one post per line, `Id|Subject|Body`. Replies come from `config/blog-reply.csv`: one reply per line. A literal `\n` in either file becomes a line break. Other files can be set with `Content.BlogContent` and `Content.BlogReply` in `application.json`.
