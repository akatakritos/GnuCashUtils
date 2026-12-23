---
id: Gnu-b2tw
status: in_progress
deps: []
links: []
created: 2026-12-23T01:01:08Z
type: feature
priority: 2
assignee: Matt Burke
tags: [prices, ui]
---
# Price updater screen with stub IStockFetcher

Add a Prices screen that lists held commodities (mutual funds), fetches latest quotes via IStockFetcher (dummy impl for now), and writes them to the GnuCash prices table. Add Avalonia headless UI test project.

## Acceptance Criteria

Prices nav item shows held commodities with last price; Fetch fills new prices from IStockFetcher; Save inserts into prices table, skipping existing same-day prices and refusing when GnuCash lock is held; unit tests + headless UI tests pass


## Notes

**2026-12-23T01:08:53Z**

UI, handlers, unit tests and headless UI test project done with DummyStockFetcher. Remaining: real IStockFetcher (Tiingo), API key in config.yml.

**2026-12-23T03:15:50Z**

Added CLI: 'GnuCashUtils prices update [--dry-run] [--all] [--quiet] [-d path]'. Exit codes 0 ok / 1 error / 2 locked / 3 partial. Refuses to save while DummyStockFetcher is registered unless --allow-dummy.

**2026-12-23T03:38:58Z**

Applied review fixes: reload on DatabaseChanged, shared busy gate, Save composes reload, activation load not cancelled on deactivate, gnclock check inside txn, CLI options per-instance, DataGrid right-align clipping fix.
