---
id: Gnu-aotr
status: closed
deps: [Gnu-2nfl]
links: []
created: 2026-12-25T04:35:29Z
type: feature
priority: 3
assignee: Matt Burke
---
# Rules editor: simple table

A Rules screen that edits `rules.yml` as a table, one row per rule, edited in place.

- Columns: name, description (regex), min, max, bank (pick from config.yml banks, blank = any), account (typeahead), new description.
- Toolbar: Add, Delete, Up/Down (priority order, first match wins), Reload (discard edits), Save.
- Live validation per row (⚠ with tooltip, selected row's problems in the footer): bad number or regex, unknown bank, unknown account, missing name/account/condition, duplicate name. Saving is blocked while anything is wrong.
- A broken rules.yml shows a banner and the last good rules.
- No YAML text editing, no condition trees, no test/preview panels. The file is app-owned.
