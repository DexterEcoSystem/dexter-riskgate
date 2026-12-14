# Contributing to Dexter RiskGate

Dexter RiskGate is a Dexter Eco System project for testing how a risk manager handles AI agent proposals. You can help without trading experience or a brokerage account. A clear setup report or a better explanation in the decision journal is as useful as a code change.

## Pick a first contribution

See [three starter tasks](docs/starter-issues/README.md). Start with the clean Windows walkthrough if you have not run the demo before. If a matching GitHub issue is open, leave a short comment saying what you plan to check or change. Use Issues for reproducible problems and scoped changes, and Discussions for questions and ideas if Discussions has been enabled.

## Build and check your work

1. Follow the [Windows setup and simulator walkthrough](README.md#build-and-launch-on-windows).
2. Work in a separate branch or fork and keep your change focused. Mention the task in your pull request.
3. For code or replay changes, run the build and test commands below. Tests use Python 3 and isolated loopback services; they do not require exchange access.

   ```powershell
   pwsh -NoProfile -File .\Build-DexterRiskGate.ps1
   pwsh -NoProfile -File .\Test-DexterRiskGate.ps1
   ```

4. For WPF changes, also reproduce the affected UI flow and tell reviewers what you saw. For a docs-only change, check relative links and follow the changed steps where possible. If you cannot run a check, say so.
5. In your pull request, explain what changed, why, and what you verified. Redact user names, local paths, and secrets in screenshots or logs.

## Stay in the simulation

Use synthetic snapshots only. Do not add real exchange credentials, live order routing, or shortcuts around manual approval. Keep runtime files such as `data/`, `Logs/`, and `publish/` out of commits. Do not attach operator keys, unredacted logs, or private account data to issues.

Treat other contributors with respect. Give people enough context to reproduce what you saw and keep feedback focused on the work.
