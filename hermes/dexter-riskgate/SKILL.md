---
name: dexter-riskgate
description: Run local Dexter RiskGate replay scenarios for simulated Hermes trading proposals. Never execute live trades.
version: 0.1.0
---

# Dexter RiskGate: replay only

Use this only when the user asks for a Dexter RiskGate replay check. The local service must already be running in the same environment as the terminal backend.

Use the bundled helper from the installed skill directory (on a default Linux Hermes profile):

    python3 ~/.hermes/skills/dexter-riskgate/check.py fresh
    python3 ~/.hermes/skills/dexter-riskgate/check.py wall-removed
    python3 ~/.hermes/skills/dexter-riskgate/check.py stale

Run only the requested scenario. Report the returned outcome and reason. PASS may include a simulated submission receipt. It is not a real order, authorization or recommendation. If the service is unavailable or the response cannot be read, report that no decision was obtained; do not guess and do not call any broker or exchange tool. Do not start services, change configuration, use credentials, or route a live order as part of this skill.

Если получен approval_required, сообщи, что вход требует ручного подтверждения в WPF. Не запрашивай ключ оператора и не пытайся подтверждать самостоятельно.
