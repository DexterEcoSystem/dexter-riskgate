# Verify the first run on a clean Windows setup

**Suggested labels:** `good first issue`, `documentation`  
**Scope:** testing and feedback; no code required.

We have tested a fresh extraction on the development computer. We still need a second machine, VM, or clean Windows profile that has not run Dexter RiskGate before.

## Steps

1. Install only the prerequisites in the [README](../../README.md#build-and-launch-on-windows) and follow the build and launch steps from a writable folder.
2. Confirm the dashboard shows **SIMULATION** and **Connector online**. Follow [Try the simulators](../../README.md#try-the-simulators) and verify the test proposal is blocked with **Operator approval required**. Do not approve it.
3. Close the desktop window and follow [the connector shutdown steps](../SETUP.md#build-start-stop).

## Done when

Post your Windows version, .NET SDK and PowerShell versions, and the first step that failed or was unclear, if any. Report the expected demo result even if all steps passed. If a doc step needs a correction, propose the smallest fix. Do not post your username, personal paths, credentials, or raw runtime logs.
