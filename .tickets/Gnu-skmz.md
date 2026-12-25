---
id: Gnu-skmz
status: open
deps: [Gnu-aotr]
links: []
created: 2026-12-25T04:48:49Z
type: feature
priority: 4
assignee: Matt Burke
---
# Rules editor: visual condition tree

Replace the YAML-text condition box in the rules editor with a visual condition tree editor. Depends on the rules editor UI ticket.

- Tree of condition rows: each leaf is field + operator + value (description/amount/bank, operators from the engine's vocabulary); groups are all/any/not with add-condition and add-group buttons, indent to show nesting.
- Collapses back to the implicit-`all` shorthand when the tree is a flat AND, so saved YAML stays as terse as hand-written.
- Per-leaf validation (bad regex, bad number) inline.
- Keep a "view as YAML" toggle for power users.
- Tests: ViewModel tests for building/editing/removing nodes and round-trip to the condition model; headless screenshot of a nested example.

