# maf-demo — Entra SP Governance

.NET solution for auditing Microsoft Entra ID service principals via **Microsoft Graph** (CLI) and **Microsoft Agent Framework** (Chat).

## Quick start

1. Right-click **EntraSpGovernance.Chat** (or **Cli**) → **Manage User Secrets** — paste from `src/EntraSpGovernance/user-secrets.template.json` and set **APP_REG_MAF_DEMO** credentials.
2. Grant `Application.Read.All` and `Directory.Read.All` (admin consent). For Chat check-and-create: also `Application.ReadWrite.All`.
3. Build and run:

```powershell
dotnet build EntraSpGovernance.slnx
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check expired-secrets
```

Chat defaults to **Docker Model Runner** at `http://localhost:12434/engines/v1` (model `docker.io/ai/qwen3-coder:latest`). Enable TCP in Docker Desktop → Settings → AI.

See [docs/entra-sp-governance.md](docs/entra-sp-governance.md) for full documentation.
