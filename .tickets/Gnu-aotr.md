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
# Rules editor UI (form-based)

Form-based editor for the rules defined by the rules engine ticket (`when`/`then` model). Depends on the data model, `IRulesService`, rules.yml storage and the YAML serializer from that ticket. The visual condition tree is a follow-up ticket; this one edits conditions via a simpler control (see below).

## Core capabilities
- List rules in priority order (DataGrid): enabled toggle, name, one-line summary of `when`, summary of `then`, `stop` indicator, note.
- Reorder (drag or move up/down). Order = priority, so this is the most important interaction.
- Add, edit, duplicate, delete rule.
- Edit form: name, note, enabled, stop; `then` as a reorderable list of actions with a small form per action type (account picker reusing the one from the Categorization screen, text boxes for description/memo, tag entry, ignore toggle).
- Conditions (v1): edit `when` as YAML text in a small code box with live validation, plus a read-only rendered summary. Common case (description regex + amount + bank) also gets simple fields that write the implicit-`all` shorthand. Nested all/any/not is handled in the follow-up ticket.
- Inline validation: bad regex, unknown bank, missing action, etc., using the same messages `IRulesService` produces.
- Save writes rules.yml through a MediatR command (`SaveRules` + handler in one file, like `SavePrices`). Atomic write (temp file + rename). Never touches config.yml.
- External edits: `IRulesService` already watches the file. If it changes while the editor has unsaved edits, prompt reload/keep.

## Test-a-rule helpers (this is what makes it worth building)
- Test panel: enter description + amount (+ bank), see the evaluation trace: which rules fired, which were skipped and why, and the final result (account, description, memo, tags, ignore).
- Preview against a CSV: choose a bank CSV and show per-rule hit counts and the rows each rule catches. Helps spot shadowed or too-greedy rules.
- "Create rule from row": from the Categorization screen, right-click a row to start a new rule prefilled with that row's description and chosen account.

## UX
- Feature folder `Rules/RulesScreen.axaml` + `RulesScreenViewModel.cs`, opened from the Home screen like the other tools; register the view in Program.cs.
- Notes shown as a secondary line/tooltip. Remind the user that hand-written YAML comments in rules.yml do not survive a UI save, and `note` does.
- Disabled rules are dimmed, not hidden.

## Tests
- ViewModel tests (Fixture pattern): add/edit/delete/reorder produce the expected rule list; validation errors block save; save sends `SaveRules`.
- `SaveRules` handler test against a temp dir: round-trips every field and action, atomic write, preserves order.
- Headless UI test with screenshot: grid, edit form, validation state (inspect screenshots per CLAUDE.md).
