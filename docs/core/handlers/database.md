# Database Configuration

The Database handler simulates an application using a database: it counts, inserts, deletes and reads rows in tables you describe. Use `"HandlerType": "Database"`. It works on any platform and talks to MySQL/MariaDB or Microsoft SQL Server directly; no database client software is needed, but the databases, tables and an account must already exist on the server.

## Commands

| Command | What it does |
|---|---|
| `random` | Runs one database cycle (below) against a target chosen at random from the CommandArgs. |
| anything else | Does nothing except the event's delays. |

`random` is case-sensitive.

One cycle:

1. Picks a random database from the target's `Databases`, then a random table from that database.
2. Runs `SELECT COUNT(*)` on the table.
3. If the table is empty, inserts 10 generated rows and ends the cycle (reported as `noaction`).
4. Otherwise, if `max-rows` is above 0 and the table has more rows than that, deletes one row.
5. Otherwise, picks one action by probability, in this order: delete (`delete-probability`), insert (`insert-probability`), query (`query-probability`). If the probabilities add up to less than 100, some cycles do nothing.

- **Insert** adds one generated row.
- **Delete** removes the row with the lowest `id` (MySQL: the first row returned).
- **Query** reads up to `query-limit` rows (from a random position when the table holds at least twice that many) and writes them to the client log. With `query-limit` 0 it reads the whole table.

Each cycle is reported to the server with the target host and the action taken (`insert`, `delete`, `query`, or `noaction`).

## CommandArgs

Each CommandArg is a target in the form `"<host>|<dbKey>"`: the server's host name or IP address, and a key in `DatabaseTargets.Data` that holds the account and schema to use. Each cycle picks one at random.

With `random`, CommandArgs must not be empty, and every entry needs the `|<dbKey>` part; otherwise the error is logged and the rest of the events in that pass are skipped (with `"Loop": true`, the next pass starts about a second later). A `dbKey` not found in `DatabaseTargets` is logged and skipped.

## HandlerArgs

| Key | Type | Default | Effect |
|---|---|---|---|
| `DatabaseTargets` | object | none, required | Accounts and table descriptions; see below. Without it (or if it cannot be read) the handler logs an error and does nothing; with `"Loop": true` it tries again, and logs the error again, about once a second. |
| `ismssql` | string | `"false"` | The string `"true"` targets Microsoft SQL Server; anything else targets MySQL. Write it as a string: a JSON `true` makes the handler fail. |
| `port` | integer | 3306, or 1433 when `ismssql` is `"true"` | Server port, used for every target. |
| `query-limit` | integer | 0 | Most rows read per query. 0 reads the whole table. |
| `max-rows` | integer | 0 | When above 0 and a table holds more rows than this, the cycle deletes a row instead of rolling for an action. 0 means no limit. |
| `delete-probability` | integer | 20 | Percent chance of a delete. |
| `insert-probability` | integer | 30 | Percent chance of an insert. |
| `query-probability` | integer | 50 | Has no effect of its own: when both this and `delete-probability` are set, the query chance takes `delete-probability`'s value; otherwise it stays 50. |
| `delay-jitter` | integer 0-50 | 0 | Varies `DelayAfter` randomly by up to ± this percentage. Other values become 0. |

### DatabaseTargets

```text
{
  "Version": "1.0",
  "Data": {
    "<dbKey>": {
      "Username": "<account>",
      "Password": "<base64 of the password>",
      "Databases": [
        {
          "Name": "<database>",
          "Tables": [
            {
              "Name": "<table>",
              "Columns": [ { "Name": "<column>", "<generator>": "<value>" } ]
            }
          ]
        }
      ]
    }
  }
}
```

`Password` is the account password encoded in Base64 (for example `cGFzc3dvcmQ=` for `password`). `Version` is not used.

Every table needs an integer `id` primary key that fills itself (`AUTO_INCREMENT` in MySQL, `IDENTITY` in SQL Server); delete uses it, and so do SQL Server queries when `query-limit` is set. Do not list `id` under `Columns`. List every column the handler should fill; each column gets its value from the first of these keys it has:

| Key | Value | Generated value |
|---|---|---|
| `Range` | `"min,max"` | A whole number from min up to max - 1, written as a number (for INT columns). |
| `ContentHint` | a category name | A random entry of that category from the client's `config/database-content.csv`: `car`, `city`, `name`, `phone`, `plate`, `ssn`, `street`, `title`, `uuid`, `vin`. An unknown category inserts `<category>_noValueAvailable`. |
| `Choice` | `"a,b,c"` | One of the comma-separated strings. |
| none | | The text `noValueSpecified`. |

Text values are inserted in single quotes without escaping, so a value containing an apostrophe (for example `O'Brien`) makes that insert fail.

## Example

```json
{
  "TimeLineHandlers": [
    {
      "HandlerType": "Database",
      "HandlerArgs": {
        "ismssql": "false",
        "port": 3306,
        "query-limit": 30,
        "max-rows": 1000,
        "insert-probability": 30,
        "delay-jitter": 25,
        "DatabaseTargets": {
          "Version": "1.0",
          "Data": {
            "hr": {
              "Username": "ghosts",
              "Password": "PHBhc3N3b3JkPg==",
              "Databases": [
                {
                  "Name": "AcmeInc",
                  "Tables": [
                    {
                      "Name": "Employees",
                      "Columns": [
                        {"Name": "Name", "ContentHint": "name"},
                        {"Name": "Title", "ContentHint": "title"},
                        {"Name": "Phone", "ContentHint": "phone"},
                        {"Name": "City", "ContentHint": "city"},
                        {"Name": "Rating", "Range": "0,10"},
                        {"Name": "RemoteWork", "Choice": "yes,no,pending"}
                      ]
                    }
                  ]
                }
              ]
            }
          }
        }
      },
      "Initial": "",
      "UtcTimeOn": "00:00:00",
      "UtcTimeOff": "24:00:00",
      "Loop": true,
      "TimeLineEvents": [
        {
          "Command": "random",
          "CommandArgs": [
            "192.0.2.40|hr"
          ],
          "DelayBefore": 0,
          "DelayAfter": 20000
        }
      ]
    }
  ]
}
```

A matching MySQL table:

```sql
CREATE TABLE Employees (
  id INT AUTO_INCREMENT PRIMARY KEY,
  Name VARCHAR(255), Title VARCHAR(255), Phone VARCHAR(255), City VARCHAR(255),
  Rating INT, RemoteWork VARCHAR(255)
);
```

## Notes

- `DelayBefore` and `DelayAfter` are milliseconds: a number, or `{"random": true, "min": ..., "max": ...}`. A string such as `"5000"` counts as 0. `delay-jitter` does not apply to `DelayBefore`.
- Probabilities are not range-checked; a value that is not a whole number is logged and leaves the default. Delete is rolled first, so with the defaults about 21% of cycles delete, 31% insert and the rest query.
- SQL Server connections trust the server certificate without checking it.
- Every cycle opens new connections; a connection or SQL error is logged and the cycle is reported as `noaction`.
