# Entra SP Governance

Audit Microsoft Entra ID service principals using deterministic Microsoft Graph queries, exposed via **CLI** and a **natural-language Chat** host (Microsoft Agent Framework).

## Prerequisites

1. App registration **APP_REG_MAF_DEMO** in your tenant.
2. Application permissions (admin consent required):
   - `Application.Read.All` and `Directory.Read.All` (CLI + read-only Chat)
   - `Application.ReadWrite.All` (Chat workflow: create app registration + enterprise app)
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
  "Governance": {
    "DefaultAppTags": [ "TagsMissing: true" ]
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
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check tag --tag "Environment: DEV"
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check manifest-attribute --attribute-key ApplicationOwner --value hemant.shelar@gmail.com --match exact
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check manifest-attribute --attribute-key ApplicationOwner --value hemant --match startsWith
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check no-manifest-tags
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check orphan-sp
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check expiring --days 1
dotnet run --project src/EntraSpGovernance/EntraSpGovernance.Cli -- audit --check app-expiring --days 5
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

### Agents and workflow

Chat uses a **sequential MAF workflow** (`entra-app-check-and-create`):

1. **EntraAppInspectorAgent** (`entra-app-inspector`) — read-only audits and existence checks.
2. **EntraAppProvisionerAgent** (`entra-app-provisioner`) — create app registration + enterprise app when needed.

Example lifecycle prompt:

> Check if app registration named TEST_APP exists. If not, create it with default tags.

Expected tool flow when `TEST_APP` is missing: `find_app_registration_by_display_name` → `create_app_registration` → `create_enterprise_app_for_registration`. When it already exists, only the find tool runs and create is skipped.

Default manifest tags come from `Governance:DefaultAppTags` (default `TagsMissing: true`).

**Duplicate-create protection:** `AppRegistrationCreateCoordinator` in Core serializes create operations per display name / appId and caches successful results for the Chat process lifetime. If the model invokes `create_app_registration` twice, only one Graph POST runs; the second call returns `SkippedExists` with the same ids. Tool calls are also forced serial (`AllowConcurrentInvocation = false`).

**appId after create:** If Graph POST returns without `appId`, Core re-fetches the application (with a short delay) before failing. `create_enterprise_app_for_registration` accepts `displayName` when `appId` is missing so the client ID can be resolved from Entra instead of throwing.

### Example prompts (Inspector tools)

| Prompt | Tool |
|--------|------|
| List the first 5 SPs whose password expires tomorrow | `get_secrets_expiring_within_days(days=1, limit=5)` |
| App registrations whose client secret expires in 5 days (includes orphan apps like "short") | `get_app_registrations_with_secrets_expiring_within_days(days=5)` |
| Count of SPs whose all secrets are expired | `count_service_principals_all_secrets_expired` |
| Show enterprise apps for apps tagged `Environment: DEV` (full tag string) | `get_service_principals_by_manifest_tag(tag="Environment: DEV")` |
| App registrations whose application owner is exactly hemant.shelar@gmail.com | `get_app_registrations_by_manifest_attribute(attributeKey=ApplicationOwner, value=hemant.shelar@gmail.com, matchMode=exact)` |
| App registrations whose application owner starts with hemant | `get_app_registrations_by_manifest_attribute(attributeKey=ApplicationOwner, value=hemant, matchMode=startsWith)` |
| All DEV environment apps | `get_app_registrations_by_manifest_attribute(attributeKey=Environment, value=DEV, matchMode=exact)` |
| Who is the application owner of APP_REG_MAF_DEMO? | `get_app_registration_manifest_attributes(displayName=APP_REG_MAF_DEMO)` → read `ApplicationOwner` in Attributes |
| What manifest attribute keys exist? | `list_manifest_attribute_keys` |
| What ApplicationOwner values exist? | `list_manifest_attribute_values(attributeKey=ApplicationOwner)` |
| App registrations with no manifest tags (empty `tags: []`) | `get_app_registrations_without_manifest_tags` |
| How many app registrations are there? | `count_app_registrations` |
| List orphan service principals | `get_orphan_service_principals` |
| Run a full governance audit and summarize | `run_full_audit` then `export_audit_summary` |

The assistant must use tools for factual answers. Write operations (create app / enterprise app) run only in the Provisioner step of the workflow.

### Manual verification (TEST_APP)

1. Grant `Application.ReadWrite.All` on **APP_REG_MAF_DEMO** and re-consent.
2. Add `Governance:DefaultAppTags` to User Secrets if you want non-default tags.
3. Run Chat and ask: *Check if TEST_APP exists; if not create with default tags.*
4. Confirm console shows `Invoking find_app_registration_by_display_name` then (if missing) `create_app_registration` and `create_enterprise_app_for_registration`. A duplicate `CreateAppRegistration` log line may appear; only one app registration should exist in Entra.
5. In Entra portal, verify app registration **TEST_APP** has tag `TagsMissing: true` and an enterprise application exists for the same client ID.

## Terminology

**Orphan service principal** = app registration exists, but no enterprise application (`servicePrincipal`) for the same `appId`.

Client secrets created under **App registration → Certificates & secrets** live on the **application** object. `get_secrets_expiring_within_days` only walks **service principals**, so orphan apps (e.g. **short**) are missed. Use `get_app_registrations_with_secrets_expiring_within_days` when the question is about **app registrations**.

Manifest **tags** are read from `application.tags` (App registration manifest), not ARM tags.

### Manifest tag format (attribute filtering)

Each tag is a `Key: value` string (first colon separates key and value). Values may be comma-separated (e.g. multiple owner emails):

```json
"tags": [
  "ApplicationOwner: hemant.shelar@gmail.com,hemant.shelar@datacom.com",
  "ApplicationSupport: support@xyz.com",
  "Environment: DEV",
  "BU: ApplicationSupport"
]
```

| Tool | When to use |
|------|-------------|
| `get_service_principals_by_manifest_tag` | Exact match on the **entire** tag string (e.g. `Environment: DEV`) |
| `get_app_registrations_by_manifest_attribute` | Filter by **key** + **value** with `exact`, `contains`, or `startsWith` |
| `list_manifest_attribute_keys` / `list_manifest_attribute_values` | Discovery (only apps that already have key:value tags) |
| `get_app_registrations_without_manifest_tags` | Apps with empty or missing `application.tags` |

Matching runs in deterministic C# (`ManifestTagParser`) after an optional Graph `startswith` pre-filter on `Key:`. Microsoft Graph cannot parse key:value segments server-side.

## Solution layout

```
src/EntraSpGovernance/
  EntraSpGovernance.Core/     Graph service, audits, agents
  EntraSpGovernance.Cli/      Command-line audits
  EntraSpGovernance.Chat/     Interactive REPL
  EntraSpGovernance.Core.Tests/
```
