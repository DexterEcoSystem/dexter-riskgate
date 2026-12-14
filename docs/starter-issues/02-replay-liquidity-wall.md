# Add a synthetic liquidity-wall replay for a new symbol

**Suggested labels:** `good first issue`, `simulation`  
**Scope:** synthetic data and replay tests only.

The bundled symbols already have wall-removed scenarios. Add a matched pair for one new symbol, **SOLUSDT**, so a contributor can compare a fresh snapshot with a visible bid-side liquidity wall to a fresh snapshot after the wall disappears.

## Where to start

Use `src/replay.json`, `src/MarketReplay.cs`, and `tests/market_replay.py`. Follow the existing snapshot patterns. Add only the market metadata needed by the simulator for the new symbol. Prices and quantities must be invented, not copied from a live order book.

## Done when

- The replay list and Market Simulator display the new symbol.
- The two snapshots have distinct IDs, similar prices, and comparable ages within the freshness limit. Both are marked synthetic.
- Only the intact snapshot has a bid with the wall flag. Add one automated assertion for the pair and update the expected market/snapshot counts rather than dropping those assertions.
- Reading the new snapshots does not create an entry in the decision journal. The test suite passes.
- The default order allowlist, entry approval and execution rules are unchanged. No trading API or credentials are added.
