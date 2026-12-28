<p align="center">
  <img src="scripts/icon.svg" alt="GnuCashUtils icon" width="160">
</p>

# GnuCashUtils

My personal collection of utilties for working with GnuCash. Written in C# and Avalonia.

## Prereqisites

- You are using GnuCash with the sqlite file format
- Install the [dotnet 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)

## Getting Started

1. Clone this repository
2. Copy the `GnuCashUtils/config.yml.example` file to `~/.config/GnuCashUtils/config.yml` and adjust it to your needs
3. `cd GnuCashUtils`
4. `dotnet run`

If all goes well, this should open the GUI and let you use the tools.

### Config directory

`config.yml`, `rules.yml`, `templates/` and `logs/` all live in one directory: `~/.config/GnuCashUtils` (or
`$XDG_CONFIG_HOME/GnuCashUtils`). Set `GNUCASHUTILS_CONFIG_DIR` to use a different one. The `database` setting in
`config.yml` may be absolute or relative to the config file.

`config.yml` is checked at startup, and the app (GUI or CLI) refuses to start, listing every problem, if the database is
missing or a bank entry is unusable (bad `match` regex, `headers` without `{date}`, `{description}` and `{amount}`,
duplicate names, no account). A missing or placeholder Tiingo key doesn't stop the app; it just disables Fetch Quotes
(and tells you why).

`config.yml` is read once when the app starts, so restart after editing it. (`rules.yml` is edited from inside the app.)

### Developing

The `GnuCashUtils (dev config)` launch profile (used by `dotnet run` and Rider) sets `GNUCASHUTILS_CONFIG_DIR=dev/home`,
resolved against the repo root. `dev/home/` is gitignored, so seed it once by hand:

1. Copy `dev/sample/config.yml` and `dev/sample/rules.yml` into `dev/home/`
2. Put a scrubbed GnuCash sqlite book at `dev/home/book.gnucash`

Logs, edited rules and the dev database then stay in `dev/home/`, away from your real setup.
Use `dotnet run --launch-profile "GnuCashUtils (dev config)"` from the `GnuCashUtils` folder if you have more than one profile.

## Tools

### Backup

Copies the sqlite file to a timestamped backup file in the same directory its stored in. You can then choose to open that file in GnuCashUtils
to test.

### Bulk Edit Account

View transactions in a source account and select which ones you would like to move to a different account.

For example, I once
decided I wanted to split `Expenses:Dining` into `Expenses:Dining:Quick Service` and `Expenses:Dining:Table Service`. I chose
`Expenses:Dining` as the source account and selected all the fast food joints, then picked `Expenses:Dining:Quick Service`
as the destination account.

This command only modifies the split that is selected as the source.

### Categorization

GnuCash does not tokenize descriptions well, and its bayesian categorizer thinks every variant of `AMAZON.COM/XKJG#129iX` has
never been seen before. This results in me having to manually apply the expense account every time.

This tool also does a Bayesian categorization of the description, but does a better job tokenizing and
removing noise.

Configure the CSV reading in the `config.yml` file. Right click on a row to set the account, or typeahead in the account column.

It saves a CSV file in a format compatible with easily importing to GnuCash with your categorizations applied.

#### Rules

Rules categorize rows deterministically, ahead of the classifier. They live in `rules.yml` next to `config.yml`, are
managed by the app, and are not meant to be edited by hand. The file is re-read each time a CSV is loaded.

A rule has a name, some conditions, and the account to file matching rows under. Every condition you set must hold, and the
first matching rule wins:

| Field | Meaning |
|---|---|
| `description` | case-insensitive regex, not anchored (`QT` matches `THE QT STORE`) |
| `min_amount`, `max_amount` | inclusive bounds. Positive is money spent and negative is money received, whichever way the bank's CSV reports it |
| `bank` | a bank name from `config.yml` |
| `account` | the full account name the row is filed under |
| `new_description` | optional replacement for the row's description |

If `rules.yml` is broken the last good rules stay in use and the problem is shown when you load a CSV.

Edit them on the **Rules** screen: a read-only table on top lists each rule in plain English, and clicking a row edits it in the form below. Up/Down changes the priority, Save writes
`rules.yml`, and anything wrong with a row (bad regex or number, unknown bank or account, no condition) is flagged on the row
and blocks saving until it is fixed.

### Tagger

Allows you to add tags to transactions. These are stored in the `notes` field of the transaction. Search for transactions by
date and description and edit the applied tags.

You can then run transaction reports by using the transaction filter feature inside GnuCash. 

The tags support names or names and values:

- `#[name]`
- `#[name=value]`

For example `#[business]` or `#[vacation=disney world]`. Spaces are allowed in the name or value.

You can filter in GnuCash by tags: `#[vacation` to find all vacation transactions regardless of which trip it was,
or `#[vacation=disney world]` to find all vacation transactions to Disney World.

Each transaction can have multiple tags.

## Contributing

Please open an issue before sending a PR. 

## LLM-based Disclosure

I've been using this project to experiment with LLM tools for development. It is **not** "vibe coded".
Each line of production code has been written or reviwed by me and I vouch for it. If the tool doesnt generate the code
the way I woudld have done it, I refactor, rewrite, or reprompt it. I'd say those parts were AI-typed rather than AI-written.

I expect the same from contributors.
