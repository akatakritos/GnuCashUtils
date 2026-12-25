---
id: Gnu-skmz
status: closed
deps: [Gnu-aotr]
links: []
created: 2026-12-25T04:48:49Z
type: feature
priority: 4
assignee: Matt Burke
---
# Rules editor: visual condition tree

The rules editor edits the `when` condition only as a visual tree (no YAML text box; the file is app-written). Depends on the rules editor UI ticket.

- Tree of condition rows: each leaf is field + operator + value (description/amount/bank, operators from the engine's vocabulary); groups are all/any/not with add-condition and add-group buttons, indent to show nesting.
- The root is an implicit all. One row per leaf (each amount comparison is its own condition type).
- Per-leaf validation (bad regex, bad number) inline.
- Tests: ViewModel tests for building/editing/removing nodes and round-trip to the condition model; headless screenshot of a nested example.

