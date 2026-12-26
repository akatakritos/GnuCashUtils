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
# Rules editor: split table and form

A Rules screen that edits `rules.yml`: a read-only table on top, the edit form for the selected rule below.

- Table: name, and the rule in plain English ("when description matches QT|casey and amount ≤ 10 then set account to ...").
- Form (selected rule): name, description (regex), min, max, bank (pick from config.yml banks, blank = any), account (typeahead), new description.
- Toolbar: Add, Delete, Up/Down (priority order, first match wins), Reload (discard edits), Save.
- Live validation per row (⚠ with tooltip, selected row's problems in the footer): bad number or regex, unknown bank, unknown account, missing name/account/condition, duplicate name. Saving is blocked while anything is wrong.
- A broken rules.yml shows a banner and the last good rules.
- No YAML text editing, no condition trees, no test/preview panels. The file is app-owned.
