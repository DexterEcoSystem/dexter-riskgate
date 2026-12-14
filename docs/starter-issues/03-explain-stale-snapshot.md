# Explain a stale snapshot more clearly in the WPF journal

**Suggested labels:** `good first issue`, `WPF`  
**Scope:** display only; no change to risk decisions.

The operator can already see why an entry was blocked. Make the selected decision for a stale replay snapshot actionable by showing the observed age, allowed age and what the operator can do next.

## Where to start

Use `desktop/MainWindow.xaml.cs` and the existing check trace displayed under **Selected order details**. In a disposable local copy, use the stale replay fixture and a test policy that allows the freshness check to run; the stock policy can stop the proposal earlier for operator approval. Keep the default policy in `config/` unchanged. The automated test suite is also a source of synthetic examples.

## Done when

- A stale snapshot displays a message such as “Snapshot was 15 s old (limit: 3 s). Select a fresh snapshot and try again.” Format the message from the actual check values, not constants.
- Decisions without age values still display a sensible reason. Approval and liquidity-wall messages are unchanged.
- No API contract, decision code, approval rule or persisted audit field is changed.
- The WPF project builds and the existing tests pass. Include a redacted screenshot or a short before/after description.
