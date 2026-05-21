# maf-demo — Entra SP Governance

.NET solution for auditing Microsoft Entra ID service principals via **Microsoft Graph** (CLI) and **Microsoft Agent Framework** (Chat).

## Quick start

1. Copy `secrets.json.example` to `secrets.json` and fill in **APP_REG_MAF_DEMO** credentials.
2. Grant `Application.Read.All` and `Directory.Read.All` (admin consent).
3. Build and run:

```powershell
dotnet build EntraSpGovernance.slnx
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check expired-secrets
```

See [docs/entra-sp-governance.md](docs/entra-sp-governance.md) for full documentation.
