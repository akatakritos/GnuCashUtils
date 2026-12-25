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
# Rules engine: when/then model, rules.yml, categorizer wiring

Replace the ad-hoc `rules:` list in config.yml with a general rules engine: each rule is `when` (condition tree) + `then` (ordered action list). Own file, static YAML only (no scripting), wired into the categorizer.

## Today
`ClassificationRule` has: name, description (regex, required), amount_lt/gt/eq, category. `ClassificationRuleMatcher` returns the first match in list order. Applied in `CategorizationScreenViewModel.LoadCsv` with confidence 1.0, ahead of the classifier. Rules live in config.yml, are global (not scoped to a bank), and can only set a category.

## Storage
- Move rules to `rules.yml` next to config.yml (`ConfigService.ResolveConfigDir()`). The app owns this file and may rewrite it, so the future UI never touches config.yml (YamlDotNet's typed serializer drops comments). Use `note` for per-rule remarks, since YAML comments do not survive a UI save.
- New `IRulesService` (`CurrentRules` + `Reload()`). No file watching: the app owns the file, and the categorizer calls `Reload()` at the start of each run. Missing file = no rules. Parse errors must not crash: keep last good rules, log, surface a message.
- No back-compat. Remove `AppConfig.Rules` and the old flat-key `ClassificationRule` shape. As part of implementation, hand-port the two existing rules from `~/.config/GnuCashUtils/config.yml` (gas snack, QuikTrip gas) into `~/.config/GnuCashUtils/rules.yml` in the new format and delete the `rules:` block from config.yml.

## Example rules.yml
The app (the rules editor) owns this file; it is not expected to be hand edited. So the format is plain typed YAML: every condition and action has an explicit `type`, no shorthand forms, and a broken file is one error, not per-rule recovery.
```yaml
rules:
- name: gas snack
  when:
    type: all
    conditions:
    - type: description
      pattern: QT|casey
    - type: amount_lt
      value: 10
  then:
  - type: set_account
    account: Expenses:Dining:Quick Service
- name: clean Amazon
  stop: false
  when: { type: description, pattern: ^AMAZON }
  then:
  - { type: set_description, description: Amazon }
- name: card payment
  note: already entered from the bank-side import
  when: { type: description, pattern: PAYMENT THANK YOU }
  then:
  - { type: ignore }
```

## Rule shape
- `name` (required), `note`, `enabled` (default true), `stop` (default true), `when` (required), `then` (required, at least one action).

## Conditions (`when`)
Leaves (`type: description | amount_lt | amount_lte | amount_gt | amount_gte | amount_eq | amount_between | bank`):
- `description`: `pattern`, a case-insensitive regex.
- One subclass per amount comparison (a union, not one record with nullables): `value`, or `min`/`max` for `amount_between`. Amounts are compared as the signed value *after* `sign_convention` normalization. Verify what ParseCsv hands the matcher today and pin it with a test.
- `bank`: `banks: [names from config.yml banks:]`. No bank condition = all banks.

Combinators: `type: all|any` with `conditions: [...]`, and `type: not` with `condition: {...}`, nesting freely.

## Actions (`then`)
Run in list order against a mutable per-row result. Later actions overwrite earlier ones for single-valued fields; tags accumulate.
- `type: set_account` (`account`), `set_description` (`description`), `set_memo` (`memo`), `add_tag` (`tag`), `ignore`.
- Descriptions/memos reach the Description/Memo(Notes) columns that `WriteCsv` already emits.
- `add_tag`: check how the Tagger feature stores tags and whether they can ride along in the CSV Notes column. If not feasible, drop `add_tag` from this ticket and say why.
- `ignore`: row is left out of the output CSV.

## Evaluation
- Top to bottom, skip disabled rules. A matching rule applies its actions; if `stop` is true (default) evaluation ends, otherwise it continues with the next rule (sees the modified description).
- If no rule set an account, the classifier fills in as today. A rule-set account has confidence 1.0.
- Keep a trace: ordered list of rules that fired and what each changed. The row's "Rule: <name>" label comes from it (join names when several fired). The future test panel reuses it.

## Implementation notes
- `Condition` abstract record with `Leaf`/`All`/`Any`/`Not`; compile once per load into a `Func<RowContext, bool>` (regexes compiled once, not per row). `RuleAction` abstract record with `Apply(RowResult)`.
- Deserialize into plain typed DTOs (`RulesFileDto`) with a `type` discriminator and map them to the model by hand; serialize the same DTOs back. Any problem reading the file is a single error (`RuleParseResult.Problems`), and the last good rules stay in use. No per-rule error recovery.
- Unknown keys, condition types and action types fail the load.

## Validation (returns a list of problems, never throws)
Bad regex, unknown bank, unknown field/operator/action, missing `set_account` when not ignoring, empty `when` or `then`, duplicate names. Category-exists-in-chart check stays in the screen VM (needs the account list).

## Categorizer wiring
- `CategorizationScreenViewModel` takes `IRulesService`; the evaluator gets the row (description, amount) and bank name.
- Apply `set_description`, `set_memo`, tags and `ignore` to the row VM so `WriteCsv` emits them. Ignored rows are visibly marked in the grid and excluded on save.
- Surface rules.yml validation problems through the existing ShowError interaction, like the unknown-account warning does today.

## Tests (xunit + AwesomeAssertions)
- Condition evaluation: each leaf and operator, all/any/not nesting, bank scoping.
- Action application and ordering, overwrite vs accumulate, `stop: false` chaining (normalize then categorize), disabled rules, ignore.
- Port the existing `ClassificationRuleTests` cases to the new model, and add a test that the two ported real-world rules (gas snack under $10, QuikTrip gas) behave as before.
- Loader/service: valid file, malformed yaml keeps last good, missing file, unknown keys reported.
- Validation: each problem type.
- `CategorizationScreenViewModelTests`: rules override classifier, description/memo reach the row, ignored rows excluded from written CSV. Mock MediatR, Fixture pattern.

## Docs
README Rules section (no example file; the rules editor owns the file).

## Out of scope
UI (separate tickets), scripting, classifier changes. Future vocabulary: `split` action, `date`/`weekday` conditions, `replace` (regex find/replace) action, `contains`/`starts_with` operators. Each should be one new class, no format change.
