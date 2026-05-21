# Entra SP Governance

Audit Microsoft Entra ID service principals using deterministic Microsoft Graph queries, exposed via **CLI** and a **natural-language Chat** host (Microsoft Agent Framework).

## Prerequisites

1. App registration **APP_REG_MAF_DEMO** in your tenant.
2. Application permissions (admin consent required):
   - `Application.Read.All`
   - `Directory.Read.All`
3. A client secret on the app registration.
4. For Chat: Azure OpenAI resource + deployment.

## Configuration (Graph)

Load order for **APP_REG_MAF_DEMO** credentials (first match wins):

1. `secrets.json` (repo root — copy from `secrets.json.example`)
2. `localsettings.json` (if `secrets.json` is missing)
3. Environment variables: `APP_REG_MAF_DEMO__TenantId`, `ClientId`, `ClientSecret`

```json
{
  "APP_REG_MAF_DEMO": {
    "TenantId": "...",
    "ClientId": "...",
    "ClientSecret": "..."
  }
}
```

## Build

```powershell
cd maf-demo
dotnet build EntraSpGovernance.sln
```

## CLI

```powershell
# Full audit
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --output ./reports

# Single checks
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check expired-secrets
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check zero-secrets
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check certificates
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check tag --tag Production
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check orphan-sp
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check expiring --days 1
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check all-secrets-expired

# CSV summary + non-zero exit on findings
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --csv --fail-on-findings
```

Reports are written to `./reports/` as JSON (and optional CSV for full audit).

## Chat

Set Azure OpenAI in environment or `src/EntraSpGovernance/EntraSpGovernance.Chat/appsettings.json`:

```powershell
$env:AZURE_OPENAI_ENDPOINT = "https://..."
$env:AZURE_OPENAI_DEPLOYMENT = "gpt-4o-mini"
$env:AZURE_OPENAI_API_KEY = "..."

dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Chat
```

### Example prompts

| Prompt | Tool |
|--------|------|
| List the first 5 SPs whose password expires tomorrow | `get_secrets_expiring_within_days(days=1, limit=5)` |
| Count of SPs whose all secrets are expired | `count_service_principals_all_secrets_expired` |
| Show enterprise apps for apps tagged Production | `get_service_principals_by_manifest_tag` |
| List orphan service principals | `get_orphan_service_principals` |
| Run a full governance audit and summarize | `run_full_audit` then `export_audit_summary` |

The assistant must use tools for factual answers and refuses write operations.

## Terminology

**Orphan service principal** = app registration exists, but no enterprise application (`servicePrincipal`) for the same `appId`.

Manifest **tags** are read from `application.tags` (App registration manifest), not ARM tags.

## Solution layout

```
src/EntraSpGovernance/
  EntraSpGovernance.Core/     Graph service, audits, agents
  EntraSpGovernance.Cli/      Command-line audits
  EntraSpGovernance.Chat/     Interactive REPL
  EntraSpGovernance.Core.Tests/
```
