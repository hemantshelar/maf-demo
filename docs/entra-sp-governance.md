# Entra SP Governance

Audit Microsoft Entra ID service principals using deterministic Microsoft Graph queries, exposed via **CLI** and a **natural-language Chat** host (Microsoft Agent Framework).

## Prerequisites

1. App registration **APP_REG_MAF_DEMO** in your tenant.
2. Application permissions (admin consent required):
   - `Application.Read.All`
   - `Directory.Read.All`
3. A client secret on the app registration.
4. For Chat: Azure OpenAI resource + deployment.

## Configuration (Graph + Chat)

### Visual Studio User Secrets (recommended)

1. In Solution Explorer, right-click **EntraSpGovernance.Chat** or **EntraSpGovernance.Cli** → **Manage User Secrets**.
2. Paste the structure from [`src/EntraSpGovernance/user-secrets.template.json`](../src/EntraSpGovernance/user-secrets.template.json) and fill in your values.
3. Both **Cli** and **Chat** csproj files declare the same `<UserSecretsId>` (built-in .NET user secrets). Visual Studio reads this automatically — no hardcoded id in code.

The app prints the resolved path at startup (`User Secrets file: ...`), derived from the host assembly's `UserSecretsId` attribute generated at build time.

**Do not** commit User Secrets to git. The repo-root `secrets.json` is no longer read by the application.

### Fallback load order

1. **User Secrets** (from the running host project)
2. `localsettings.json` (repo root, optional)
3. Environment variables (`APP_REG_MAF_DEMO__TenantId`, etc.)

```json
{
  "APP_REG_MAF_DEMO": {
    "TenantId": "...",
    "ClientId": "fb3aebe7-c914-4c79-8da9-7ab77d84584c",
    "ClientSecret": "<secret Value from Entra portal>"
  },
  "Chat": {
    "Provider": "DockerModelRunner",
    "Endpoint": "http://localhost:12434/engines/v1",
    "Model": "docker.io/ai/qwen3-coder:latest",
    "ApiKey": "not-needed"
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

### Docker Model Runner (local — default)

1. In **Docker Desktop → Settings → AI**, enable **Model Runner** and **host-side TCP support** (port `12434`).
2. Ensure your model is listed under **Models** (e.g. `docker.io/ai/qwen3-coder:latest`).
3. Configure in `appsettings.json`, `secrets.json`, or environment variables:

```json
{
  "Chat": {
    "Provider": "DockerModelRunner",
    "Endpoint": "http://localhost:12434/engines/v1",
    "Model": "docker.io/ai/qwen3-coder:latest",
    "ApiKey": "not-needed"
  }
}
```

Models from Docker Desktop (use the **Name** column exactly):

| Model | Notes |
|-------|--------|
| `docker.io/ai/qwen3-coder:latest` | Default; best for tool-heavy chat |
| `ai/deepseek-r1-distill-llama:latest` | Smaller alternative |
| `ai/gemma3-qat:4B-Q4_K_M` | 4B, faster |
| `ai/qwen3:0.5B Q4_K_M` | Smallest; may struggle with many tools |

```powershell
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Chat
```

Verify the API: `curl http://localhost:12434/engines/v1/models`

### Azure OpenAI (optional)

Set `Chat:Provider` to `AzureOpenAI` and provide endpoint, model deployment name, and API key (in `secrets.json` or env `AZURE_OPENAI_*`).

### Example prompts

| Prompt | Tool |
|--------|------|
| List the first 5 SPs whose password expires tomorrow | `get_secrets_expiring_within_days(days=1, limit=5)` |
| Count of SPs whose all secrets are expired | `count_service_principals_all_secrets_expired` |
| Show enterprise apps for apps tagged Production | `get_service_principals_by_manifest_tag` |
| How many app registrations are there? | `count_app_registrations` |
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
