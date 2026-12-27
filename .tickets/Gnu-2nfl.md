---
id: Gnu-2nfl
status: closed
deps: []
links: []
created: 2026-12-25T04:35:29Z
type: feature
priority: 2
assignee: Matt Burke
---
# Rules: flat rules in rules.yml wired into the categorizer

Replace the ad-hoc `rules:` list in config.yml with flat rules in their own file, `rules.yml` next to config.yml.

- A rule: `name`, `description` (case-insensitive unanchored regex), `min_amount` / `max_amount` (inclusive), `bank`, `account`, optional `new_description`. Conditions are ANDed, the first matching rule wins.
- Amounts are normalized by the bank's `sign_convention`: positive is money spent.
- The app (the rules editor) owns the file. It is not hand edited, so there is no file watching, no back-compat and no per-rule error recovery. `IRulesService` has `CurrentRules` and `Reload()`; the categorizer reloads at the start of each CSV load. A broken file keeps the last good rules and reports one problem list.
- Validation: name required and unique, at least one condition, valid regex, min <= max, known bank, account set. Unknown accounts are reported by the categorizer (it has the chart of accounts).
- Removes `AppConfig.Rules` and `ClassificationRule`.
