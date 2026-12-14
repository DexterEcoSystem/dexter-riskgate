# Setup and troubleshooting

Follow the root README on Windows with PowerShell 7.4 or newer and the .NET 10 **SDK**. Run commands from the repository root. `dotnet --list-sdks` should list a 10.0 SDK. Editing, compiling, and the WPF dashboard do not require Python; only the tests and optional helper do.

## Build, start, stop

- `Build-DexterRiskGate.ps1` publishes the connector to `publish/connector/` and WPF to `publish/desktop/`. Keep those paths: the WPF app locates project settings two levels above its executable.
- `Launch-DexterRiskGate.ps1` starts the connector and opens the WPF app. Use `-CheckOnly` to check a fresh connector launch without opening the desktop UI. Both modes leave the connector running. To check a separate checkout when 5077 is occupied, add `-CheckOnly -Port 55077`; the alternate port is for the headless check, not WPF.
- `Stop-DexterRiskGate.ps1` stops only the connector from this checkout. Close the WPF window independently. Before rebuilding, close WPF and stop the connector so the files are not locked.
- For an API-only check, open `http://127.0.0.1:5077/health`; expect `mode: replay` and `policyAvailable: true`. The optional web dashboard is at `http://127.0.0.1:5077/`.

If port 5077 belongs to something else (including a RiskGate instance from another folder), the launcher reports a conflict instead of using or stopping it. Close that instance only if you know it is safe to do so. The WPF desktop expects port 5077.

If PowerShell blocks a script downloaded in the ZIP, review the extracted scripts, then unblock only those files if you trust the copy: `Get-ChildItem -File *.ps1 | Unblock-File`. Respect organization-managed execution policy. If Windows fails to find `dotnet` or `pwsh` after installation, reopen the terminal. On startup errors, inspect `Logs/`. WPF theme preferences are kept per window under the current user's local app data.

The app preserves the policy and journal between runs. To restore the demo settings, close WPF, stop the connector, back up `data/risk-policy.json`, and replace only that file with `config/risk-policy.example.json`. Leave the journal and operator token in place.

## Publish the source

Upload the **contents of the clean source package**, not the working installation. The package deliberately excludes local journal/history, operator tokens, logs, binaries, and presentation files. Choose a repository name and visibility in GitHub; start private if ownership or licensing still needs review.

From a fresh extraction, create a repository on GitHub without initializing a README, then run these commands (replace the example owner and name):

```powershell
git init -b main
git add .
git status --short
git diff --cached --stat
git commit -m "Initial Dexter RiskGate simulation release"
git remote add origin https://github.com/YOUR-ACCOUNT/YOUR-REPOSITORY.git
git push -u origin main
```

Review the staged files before committing. Never stage real credentials, local runtime state, or private project materials. A public repository is not a substitute for a license; choose one only after confirming rights to the material.

