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

Rules categorize rows deterministically, ahead of the classifier. They are stored in `rules.yml` next to `config.yml`.
Each rule has a `when` condition and a list of `then` actions. The file is managed by the app's rules editor and is not
meant to be edited by hand: there is no hand-editing support, and the app only re-reads it at the start of each
categorization run. For reference, a rule looks like this:

```yaml
rules:
- name: QuikTrip gas
  when:
    type: all
    conditions:
    - type: description
      pattern: QT|casey            # case-insensitive regex
    - type: not
      condition:
        type: description
        pattern: QT GRILL
  then:
  - type: set_account
    account: Expenses:Auto:Gas
```

- Rules run top to bottom. A matching rule applies its actions and, unless it says `stop: false`, ends evaluation. Rules
  with `stop: false` can clean up a description for the rules after them.
- Conditions: `description` (regex), amount (`amount_lt`, `amount_lte`, `amount_gt`, `amount_gte`, `amount_eq`, `amount_between`), `bank` (names from `config.yml`),
  combined with `all`, `any`, `not`.
- Amounts are normalized by the bank's `sign_convention`: positive is money spent, negative is money received.
- Actions: `set_account`, `set_description`, `set_memo`, `add_tag` (written to the transaction notes as `#[tag]`), `ignore`
  (leaves the row out of the saved CSV; it is dimmed in the grid).
- If no rule sets an account, the classifier fills in as usual. The grid tooltip on the confidence column names the rule.
- `rules.yml` is re-read when a CSV is loaded. If it is broken, the last good rules stay in use and the problems are shown when
  you open a CSV.

##### Rules editor

The **Rules** tool in the sidebar edits `rules.yml` without hand-writing YAML:

- The list shows rules in priority order (top runs first). Use Up/Down to reorder, and Add, Duplicate and Delete to manage them.
  Disabled rules are dimmed. Problems (bad regex, unknown bank, missing action) show inline and block saving.
- The form edits one rule: name, note, enabled, stop, the `then` actions, and the `when` condition. The condition is a tree of
  rows (field, operator, value) inside an implicit "all of these"; use `+ All`, `+ Any` and `+ Not` to nest groups. Rows flag
  their own problems (bad regex, bad number, unknown bank).
- **Test** tries a description, amount and bank against the rules as currently edited and shows which rules fired, which were
  skipped and why, and the final result.
- **Preview CSV** runs the rules over a bank CSV and shows how many rows each rule caught, and which, which helps spot rules that
  never fire or fire too often.
- In the Categorization grid, right-click a row and choose *Create rule from this row...* to start a rule prefilled with its
  description and account.
- Saving rewrites `rules.yml`, so hand-written YAML comments are lost. Use a rule's Note for remarks instead. If the file
  changes on disk while you have unsaved edits you are asked whether to reload.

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
