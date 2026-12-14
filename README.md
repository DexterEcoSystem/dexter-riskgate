# Dexter RiskGate

**A Dexter Eco System project.** Dexter RiskGate is a Windows sandbox for testing what happens when an AI trading agent proposes an order. A local risk engine checks the proposal and records why it passed or was blocked.

[Watch the demo](#watch-the-demo) | [Try the Windows demo](#build-and-launch-on-windows) · [Pick a starter task](docs/starter-issues/README.md) · [Contribute](CONTRIBUTING.md)

The Hermes agent, market data and execution are simulated. The risk engine and decision journal are implemented. You don't need an exchange account, API keys or real funds. The demo does not connect to Binance Demo or any live exchange.

```text
Hermes Simulator -> local RiskGate connector -> risk policy -> replay exchange
                                            -> decision journal
```

## Watch the demo

- [English demo (2:14)](https://youtu.be/4MYhoQ8I068)
- [Russian demo (2:33)](https://youtu.be/W8Zo73sD3sc)

Follow a simulated Hermes agent as it reads a BTCUSDT market snapshot and proposes an order. RiskGate holds the order for operator approval and records the reason in the decision journal. No real trades are placed.

## Build and launch on Windows

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [PowerShell 7.4 or newer](https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-windows). Use a supported Windows desktop version. Git is optional if you download and extract the ZIP.
2. Open PowerShell 7 in the repository root (the folder with this README). Use a writable folder. Run:

   ```powershell
   pwsh -NoProfile -File .\Build-DexterRiskGate.ps1
   pwsh -NoProfile -File .\Launch-DexterRiskGate.ps1
   ```

3. The WPF dashboard should show **SIMULATION** and **Connector online**. The launcher starts the connector on `http://127.0.0.1:5077`. Desktop version: **0.1.12**. Connector version: **0.1.10**.

The first start generates a local operator token and copies the example risk policy. These files and the journal stay in `data/` and are excluded from Git. No elevation or API key is required. To start only the connector, run `pwsh -NoProfile -File .\Start-DexterRiskGate.ps1`. See [setup and troubleshooting](docs/SETUP.md) for shutdown, port conflicts, and rebuilding.

## Try the simulators

1. Open **Connectors**, then **Open market simulator**.
2. Select **BTCUSDT** and the **fresh** snapshot, then click **Use in Hermes**. This selects replay data; it does not submit a proposal.
3. Click **Open agent simulator** in **Connectors**. Click **Market** to read the data, then **+ Order**. Keep the default long entry (quantity `0.005`, entry `60000`, stop `59800`).
4. Click **Send to RiskGate**. The default policy returns **Operator approval required**, so no execution receipt is issued. Find the reason in **Recent decisions** in the dashboard.
5. Open **Risk Settings** to inspect the policy. The demo policy enables manual approval and accepts BTCUSDT entry proposals only. The market viewer has eight synthetic contracts.

“Confirmed density” comes from the bundled replay snapshot, not a Binance field or real-time data. The separate real Hermes and Binance Demo options shown in the UI are not connected.

## Run the tests

Install [Python 3](https://www.python.org/downloads/) if you want to run the automated checks. No extra Python packages are needed. After building:

```powershell
pwsh -NoProfile -File .\Test-DexterRiskGate.ps1
```

The tests start isolated connector processes using temporary data and separate loopback ports. They cover risk rules, replay consistency, approvals, the decision journal, duplicate requests, and restarts.

## Get involved

Try the demo and tell us where the setup or risk decision was unclear. If you want to make a change, pick one of the [starter tasks](docs/starter-issues/README.md): verify the first run on a clean Windows setup, add a synthetic replay fixture, or improve how the journal explains a stale snapshot. The [contribution guide](CONTRIBUTING.md) explains how to test and submit your change. No trading experience is required.

## Source layout

- `src/`: ASP.NET Core connector, bundled synthetic replay, web dashboard.
- `desktop/`: WPF dashboard, risk settings, and both simulators.
- `shared/`: policy schema and validation.
- `config/`: clean demo policy template.
- `tests/`: integration tests.
- `hermes/dexter-riskgate/`: optional replay test helper and example skill. Not needed for the WPF demo.

## Safety and scope

Keep the connector local; do not expose it through port forwarding, a reverse proxy, or a tunnel. Ordinary proposal and read endpoints are not an authenticated remote interface. The local operator token is not a security boundary from other processes running as the same Windows user. Do not share the token with real agents or upload runtime files. Simulation behavior does not establish live-trading safety.

## License

Dexter RiskGate is released under the [MIT License](LICENSE).
