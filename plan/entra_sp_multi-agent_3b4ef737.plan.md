---
name: Entra SP Multi-Agent
overview: A .NET solution using Microsoft Agent Framework plus Microsoft Graph that runs deterministic Entra audits (expired secrets, manifest tags, credentials, orphans) behind specialist agents, exposed via CLI and natural-language chat.
todos:
  - id: phase1-graph
    content: Create EntraSpGovernance.Core with EntraGraphService and five deterministic audit classes (expired/zero secrets, certs, manifest tags, orphans)
    status: pending
  - id: phase1-cli
    content: Add EntraSpGovernance.Cli with audit commands and JSON/CSV report output
    status: pending
  - id: phase2-agents
    content: Add Microsoft Agent Framework orchestrator + specialist agents wrapping audit tools
    status: pending
  - id: phase2-chat
    content: Add EntraSpGovernance.Chat REPL for natural-language audits
    status: pending
  - id: docs-config
    content: Document Graph permissions, .env setup, LLM tools catalog, and example prompts in docs/entra-sp-governance.md
    status: pending
isProject: false
---

# Entra ID service principal governance — multi-agent plan

## Goal

Build a practical **.NET** solution that helps you **organize and audit** Microsoft Entra ID **service principals** using a **multi-agent workflow** (Microsoft Agent Framework), with:

- **CLI** — scripted audits, CSV/JSON reports, CI-friendly
- **Chat** — natural language (“list prod SPs with expired secrets”)

**Tag filtering** uses **`tags` on the App Registration manifest** — the string array you edit in Entra under **App registrations → Manifest** (e.g. `"tags": ["Production", "Platform:Billing"]`). In Microsoft Graph this is the **`application.tags`** property ([manifest reference](https://learn.microsoft.com/en-us/entra/identity-platform/reference-microsoft-graph-app-manifest#tags-attribute)). Those values are also copied to the linked **service principal** (`servicePrincipal.tags`), but the **source of truth for governance is the app registration**; audits filter `applications` by tag, then resolve the enterprise app (SP) via `appId`.

**Not in scope for “tags”:** Azure Resource Manager resource tags, Custom Security Attributes, or extension attributes — unless you add them later as separate audits.

---

## Recommended stack

| Layer | Choice | Why |
|-------|--------|-----|
| Orchestration | **Microsoft Agent Framework** (.NET) | Microsoft’s current multi-agent platform (successor to SK + AutoGen) |
| AI primitives | **`IChatClient`** + **`AIAgent`** (`Microsoft.Extensions.AI` + `Microsoft.Agents.AI`) | Same pattern as typical MAF tutorials (e.g. [.NET Blog — Building Blocks for AI Part 3](https://devblogs.microsoft.com/dotnet/microsoft-agent-framework-building-blocks-for-ai-part-3/)): wrap a chat client as an agent, attach tools, run multi-turn chat |
| Data | **Microsoft Graph SDK** (`Microsoft.Graph`) | Authoritative Entra read APIs |
| Auth | **Azure.Identity** (`ClientSecretCredential`) via app registration **APP_REG_MAF_DEMO** (client ID + secret) | Local: `secrets.json` → `localsettings.json` → environment variables |
| Models | Azure OpenAI via `IChatClient` (e.g. `AzureOpenAIClient.GetChatClient(...).AsIChatClient()`) | Powers chat routing and summarization only |
| Reports | Console + `System.Text.Json` / CSV | No database required for MVP |

### Alignment with `IChatClient` / `AIAgent` (Phase 2)

Phase 2 **will** use the standard Agent Framework shape:

```csharp
// 1) IChatClient from Azure OpenAI / OpenAI
IChatClient chatClient = azureClient.GetChatClient(deployment).AsIChatClient();

// 2) AIAgent with instructions + tools (Graph audit functions)
AIAgent credentialAgent = chatClient.AsAIAgent(
    instructions: "You audit Entra service principal credentials...",
    tools: [AIFunctionFactory.Create(expiredSecretsTool), ...],
    name: "CredentialAuditAgent");

// 3) Orchestrator agent delegates to specialists (handoff or workflow graph)
AIAgent orchestrator = chatClient.AsAIAgent(
    instructions: "Route Entra governance questions to the right audit...",
    tools: [/* invoke specialist agents or shared EntraGraphService tools */],
    name: "OrchestratorAgent");
```

References: [`ChatClientAgent`](https://learn.microsoft.com/en-us/dotnet/api/microsoft.agents.ai.chatclientagent?view=agent-framework-dotnet-latest) (implements `AIAgent`, holds `IChatClient`), [`CreateAIAgent` / `AsAIAgent`](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.ai.chatclientextensions.createaiagent?view=agent-framework-dotnet-latest), [`IChatClient`](https://learn.microsoft.com/en-us/dotnet/ai/ichatclient).

**Phase 1 (CLI) does not use `IChatClient` or `AIAgent`** — only Graph + C# audits. AI is added in Phase 2 for the chat host and orchestration.

*Note: We could not verify the exact content of [YouTube QlEeIrt00zw](https://www.youtube.com/watch?v=QlEeIrt00zw) from metadata alone; if that video is the MAF “building blocks” walkthrough, this plan matches that style.*

**Important design choice:** Graph queries and business rules stay in **deterministic C# services** (testable, auditable). Agents **route intent, combine results, and explain** — they do not invent credential dates or tags.

---

## Entra concepts (for your audits)

```mermaid
flowchart LR
  appReg[Application app registration]
  sp[ServicePrincipal enterprise app]
  appReg -->|same appId| sp
  appReg --> tags[application.tags manifest]
  sp --> pwd[passwordCredentials]
  sp --> cert[keyCredentials]
```

| Your audit | Graph approach |
|------------|----------------|
| Expired secrets | `servicePrincipal.passwordCredentials` where `endDateTime` &lt; `DateTimeOffset.UtcNow` (also check linked `application` — [known sync lag](https://learn.microsoft.com/en-us/answers/questions/730637/microsoft-graph-doesnt-show-latest-service-princip)) |
| Zero active secrets | No `passwordCredentials` with `endDateTime` &gt; now (and optionally no valid `keyCredentials`) |
| Has certificate | `keyCredentials` not empty on SP |
| Filter by manifest tag | `GET /applications?$filter=tags/any(t: t eq 'Production')` then join SPs via `appId` |
| **Orphan service principal** (your definition) | **App registration** (`application`) exists in tenant but **enterprise application** (`servicePrincipal`) is **missing** — app was never instantiated / no SP for that `appId` |
| SP without app registration (optional, separate audit) | Enterprise app exists but backing `application` object is missing — different hygiene issue; not called “orphan” in this solution |

**Permissions (application):** at minimum `Application.Read.All`, `Directory.Read.All` (read-only audits). Use a dedicated **audit service principal** or pipeline managed identity — not personal user creds in production.

**Terminology (locked for this project):**

| Term in chat / reports | Entra object that exists | Entra object that is missing |
|------------------------|--------------------------|------------------------------|
| **Orphan service principal** | App registration (`application`) | Enterprise application (`servicePrincipal`) for same `appId` |

---

## Multi-agent architecture

```mermaid
flowchart TB
  user[User CLI or Chat]
  orch[OrchestratorAgent]
  user --> orch
  orch --> cred[CredentialAuditAgent]
  orch --> tag[ManifestTagAgent]
  orch --> orphan[OrphanReconciliationAgent]
  orch --> report[ReportComposerAgent]
  cred --> graph[EntraGraphService]
  tag --> graph
  orphan --> graph
  graph --> entra[Microsoft Graph API]
  cred --> report
  tag --> report
  orphan --> report
```

### Agent roles

1. **OrchestratorAgent** — Parses user request (chat) or audit profile (CLI), invokes one or more specialists, merges output.
2. **CredentialAuditAgent** — Tools: `GetExpiredSecrets`, `GetZeroActiveSecrets`, `GetServicePrincipalsWithCertificates`.
3. **ManifestTagAgent** — Tools: `GetServicePrincipalsByApplicationTag` (filters `application.tags`, returns matching SPs + app metadata).
4. **OrphanReconciliationAgent** — Tools: `get_orphan_service_principals` (app registration without enterprise app), optional `get_service_principals_without_app_registration` (inverse case).
5. **ReportComposerAgent** — Summarizes findings, suggests remediation (rotate secret, remove orphan, tag cleanup) — **read-only** in v1.

Each “tool” is a **C# method** on `EntraGraphService` registered as an **`AIFunction`** — not free-form Graph calls from the LLM. Use the catalog below to add, remove, or rename tools before implementation.

---

## LLM tools catalog (refine requirements here)

All tools are **read-only**. Parameters are passed by the model; validation happens in C# (reject invalid dates, cap `limit` e.g. max 500).

### Credential and certificate tools

| Tool name | Description | Parameters | Returns | Agent | Phase |
|-----------|-------------|------------|---------|-------|-------|
| `get_expired_secrets` | SPs with at least one **client secret** past `endDateTime` | `limit` (optional), `includeAlreadyExpiredDays` (optional) | List: SP id, displayName, appId, secret displayName, endDateTime | CredentialAudit | 1 |
| `get_secrets_expiring_within_days` | SPs with a secret expiring in the next N days (e.g. tomorrow) | `days` (required, e.g. 1), `limit` (optional) | Same shape + `daysUntilExpiry` | CredentialAudit | 1 |
| `count_service_principals_all_secrets_expired` | Count (and optional list) of SPs where **every** password credential is expired — no active secret | `includeList` (bool), `limit` (optional) | `{ count, items[] }` | CredentialAudit | 1 |
| `get_zero_active_secrets` | SPs with **no** valid client secrets (empty or all expired); may still have certs | `limit` (optional) | List of SPs + credential summary | CredentialAudit | 1 |
| `get_service_principals_with_certificates` | SPs with at least one entry in `keyCredentials` | `limit` (optional), `includeExpiredCerts` (optional) | List + cert thumbprint/expiry if present | CredentialAudit | 1 |
| `get_service_principal_credential_detail` | Drill-down for one SP (secrets + certs on SP and app registration) | `servicePrincipalId` or `appId` (one required) | Full credential breakdown | CredentialAudit | 1 |

### Manifest tag tools (App Registration `tags`)

| Tool name | Description | Parameters | Returns | Agent | Phase |
|-----------|-------------|------------|---------|-------|-------|
| `get_service_principals_by_manifest_tag` | Apps whose manifest `tags` contain value; returns linked enterprise apps | `tag` (required), `limit` (optional) | appName, appId, tags[], spId, spDisplayName | ManifestTag | 1 |
| `get_service_principals_by_manifest_tags_any` | Match if **any** of several tags present | `tags` (string array), `limit` (optional) | Same as above | ManifestTag | 2 |
| `list_distinct_manifest_tags` | Distinct `application.tags` values in tenant (for discovery) | `prefix` (optional), `limit` (optional) | Sorted tag strings + usage count | ManifestTag | 2 |

### Reconciliation tools (app registration vs enterprise app)

| Tool name | Description | Parameters | Returns | Agent | Phase |
|-----------|-------------|------------|---------|-------|-------|
| `get_orphan_service_principals` | **Orphan SP (your definition):** app registration exists but **no** enterprise application (`servicePrincipal`) for that `appId` in the tenant | `limit` (optional) | application id, appId, displayName, manifest `tags` | OrphanReconciliation | 1 |
| `get_service_principals_without_app_registration` | **Inverse (optional):** enterprise app (SP) exists but **no** matching app registration — not labeled “orphan” here | `limit` (optional) | SP id, displayName, appId | OrphanReconciliation | 2 |

### Search and reporting tools

| Tool name | Description | Parameters | Returns | Agent | Phase |
|-----------|-------------|------------|---------|-------|-------|
| `search_service_principals` | Search by displayName prefix or exact appId | `displayNameStartsWith` or `appId`, `limit` (optional) | Matching SP summaries | Orchestrator | 1 |
| `run_full_audit` | Runs all Phase 1 checks and returns combined report | `tagFilter` (optional) | Structured report JSON sections | Orchestrator | 1 |
| `export_audit_summary` | Human-readable markdown summary of last tool result | `format` (`markdown` \| `csv`) | Text blob for display/download | ReportComposer | 2 |

### Tools the LLM will **not** have (v1)

- Create/rotate/delete secrets or certificates
- Create/update/delete app registrations or SPs
- Assign app roles or API permissions
- Arbitrary Microsoft Graph OData queries (prevents prompt injection → broad data exfil)

**Refinement checklist for you:**

- [ ] Add/remove tools from the table above
- [ ] Set default `limit` (e.g. 5 for “first N”, 100 for audits)
- [ ] Define “active secret” rule (expiry &gt; now only vs. also exclude secrets without `endDateTime`)
- [ ] Include **application** credentials in expiry checks (recommended due to Graph sync)
- [x] **Orphan** = app registration without enterprise app (not SP-without-app)

---

## Example chat prompts (and which tools they map to)

Use these to test the chat host and refine tool parameters. The orchestrator should map each prompt to one or more tools above — never answer counts from memory.

### Expiry and credential health

| Prompt | Expected tool(s) | Notes |
|--------|------------------|-------|
| List the first 5 service principals whose password is going to expire tomorrow | `get_secrets_expiring_within_days(days=1, limit=5)` | “Tomorrow” = within 1 day from UTC now |
| Give me the count of service principals whose **all** secrets are expired | `count_service_principals_all_secrets_expired(includeList=false)` | Distinct from “any expired secret” |
| Show all service principals with expired client secrets | `get_expired_secrets()` | Any secret past endDateTime |
| Which service principals have zero active secrets? | `get_zero_active_secrets()` | No valid password credentials |
| List SPs that have certificates configured | `get_service_principals_with_certificates()` | `keyCredentials` not empty |
| When does the secret for appId `abc-123` expire? | `get_service_principal_credential_detail(appId=...)` | Single-app drill-down |
| Secrets expiring in the next 30 days — top 20 | `get_secrets_expiring_within_days(days=30, limit=20)` | |
| Full credential risk report | `run_full_audit()` or multiple credential tools | Composer summarizes |

### Manifest tags (app registration)

| Prompt | Expected tool(s) | Notes |
|--------|------------------|-------|
| Show enterprise apps for app registrations tagged Production | `get_service_principals_by_manifest_tag(tag=Production)` | Filters `application.tags` |
| List service principals linked to apps with tag Legacy | `get_service_principals_by_manifest_tag(tag=Legacy)` | |
| What manifest tags exist in our tenant? | `list_distinct_manifest_tags()` | Phase 2 |
| Apps tagged Production or Staging — show SPs | `get_service_principals_by_manifest_tags_any(tags=[Production, Staging])` | Phase 2 |
| Production-tagged apps with no active secrets | `get_service_principals_by_manifest_tag` + `get_zero_active_secrets` (orchestrator chains two tools) | Multi-step |

### Orphans and hygiene

| Prompt | Expected tool(s) | Notes |
|--------|------------------|-------|
| List orphan service principals — app registration but no enterprise app | `get_orphan_service_principals()` | Your orphan definition |
| App registrations missing an enterprise application | `get_orphan_service_principals()` | Same tool |
| Enterprise apps with no app registration (inverse) | `get_service_principals_without_app_registration()` | Optional Phase 2 — different issue |
| Orphan apps tagged Legacy | `get_orphan_service_principals` + filter by manifest tag in composer, or add `tag` param to tool | Refinement option |

### Combined / executive

| Prompt | Expected tool(s) | Notes |
|--------|------------------|-------|
| Run a full governance audit and summarize | `run_full_audit()` → `export_audit_summary(format=markdown)` | |
| How many SPs have expired secrets and certificates? | `get_expired_secrets` + `get_service_principals_with_certificates` (count in composer) | Two tool calls |
| Compare count of expired vs expiring in 7 days | `get_expired_secrets` + `get_secrets_expiring_within_days(days=7)` | |

### Prompts that should be **refused** or clarified (v1)

| Prompt | Behavior |
|--------|----------|
| Delete all expired secrets | Refuse — read-only; suggest manual Entra portal / separate automation |
| Run `GET /servicePrincipals?$filter=...` | Refuse — no arbitrary Graph |
| Tag all Legacy apps as Production | Refuse — no writes |

---

## Suggested repo layout (new project in hello-playwright or sibling repo)

```
src/EntraSpGovernance/
  EntraSpGovernance.Cli/           # dotnet run audit --profile full
  EntraSpGovernance.Chat/          # interactive REPL
  EntraSpGovernance.Core/
    Graph/EntraGraphService.cs       # pagination, throttling, joins
    Models/ServicePrincipalAuditDto.cs
    Audits/
      ExpiredSecretsAudit.cs
      ZeroActiveSecretsAudit.cs
      CertificateAudit.cs
      ManifestTagAudit.cs
      OrphanAppWithoutSpAudit.cs
    Agents/
      OrchestratorAgent.cs
      CredentialAuditAgent.cs
      ManifestTagAgent.cs
      OrphanReconciliationAgent.cs
      ReportComposerAgent.cs
  EntraSpGovernance.Core.Tests/    # unit tests with mocked Graph
```

Add to solution: [`HelloPlaywright.slnx`](c:\Users\User\code\mygithub\hello-playwright\HelloPlaywright.slnx) or separate `EntraSpGovernance.sln` if you prefer isolation.

---

## Core implementation details

### `EntraGraphService` (deterministic)

- List all service principals with `$select=id,appId,displayName,passwordCredentials,keyCredentials,tags` and **page** via `@odata.nextLink`.
- Batch-resolve applications: `GET /applications?$filter=appId in ('...')` (chunk appIds per Graph limits).
- Centralize **retry** on 429/throttling (honor `Retry-After`).
- Normalize credentials: treat missing `endDateTime` as “unknown”; flag expired if `endDateTime < UtcNow`.

### Manifest tag audit (App Registration `tags`)

Query path:

1. Filter **applications** (app registration) where manifest `tags` contains the value — OData: `tags/any(t: t eq 'Production')` ([`$filter` on application.tags](https://learn.microsoft.com/en-us/graph/api/resources/application?view=graph-rest-1.0)).
2. For each matching `application.appId`, find the tenant **service principal** (enterprise application) with the same `appId`.
3. Return combined row: SP display name, SP id, app registration name, full `tags` array.

```csharp
var apps = await graph.Applications.GetAsync(req => {
  req.QueryParameters.Filter = "tags/any(t: t eq 'Production')";
  req.QueryParameters.Select = new[] { "id", "appId", "displayName", "tags" };
});
// Join to servicePrincipals by appId
```

Support CLI: `--check manifest-tag --tag Production` and chat: “Show enterprise apps for app registrations tagged Production”.

### Orphan service principal audit (your definition)

**Orphan** = app registration present, enterprise application missing.

1. Page through all `applications` (`$select=id,appId,displayName,tags`).
2. For each `appId`, check for `servicePrincipal` where `servicePrincipal.appId eq '{appId}'` (or batch lookup / in-memory join after loading all SPs).
3. If **no SP** exists ⇒ **orphan** — report app registration details (user may say “orphan service principal” even though the missing object is the enterprise app).

Optional inverse audit (Phase 2): SPs whose `application` object is missing — `get_service_principals_without_app_registration`.

### CLI (automation)

```powershell
# Full audit pack
dotnet run --project src/EntraSpGovernance.Cli -- audit --output ./reports

# Single checks
dotnet run -- ... --check expired-secrets
dotnet run -- ... --check zero-secrets
dotnet run -- ... --check certificates
dotnet run -- ... --check tag --tag Production
dotnet run -- ... --check orphan-sp   # app registrations without enterprise application
```

Output: `reports/audit-{timestamp}.json` + optional `*.csv` for Excel.

### Chat (exploration)

```powershell
dotnet run --project src/EntraSpGovernance.Chat
> List the first 5 service principals whose password expires tomorrow
> Give me the count of service principals whose all secrets are expired
```

See **Example chat prompts** section above for the full prompt library. Orchestrator maps utterances to tools via Agent Framework; **always** runs the same underlying `EntraGraphService` methods as CLI.

---

## Configuration (APP_REG_MAF_DEMO + Azure OpenAI)

### Microsoft Graph — app registration **APP_REG_MAF_DEMO**

Use **client credentials** (application permissions) with client ID and client secret from this app registration.

**Local config load order** (first existing source wins — do not merge files):

1. `secrets.json`
2. `localsettings.json` (only if `secrets.json` is missing)
3. Environment variables (only if neither JSON file exists)

```json
{
  "APP_REG_MAF_DEMO": {
    "TenantId": "<directory-tenant-id>",
    "ClientId": "<client-id>",
    "ClientSecret": "<client-secret>"
  }
}
```

Environment variable equivalent:

```env
APP_REG_MAF_DEMO__TenantId=...
APP_REG_MAF_DEMO__ClientId=...
APP_REG_MAF_DEMO__ClientSecret=...
```

Commit `secrets.json.example`; gitignore `secrets.json` and `localsettings.json`.

### Azure OpenAI (chat only)

```env
AZURE_OPENAI_ENDPOINT=...
AZURE_OPENAI_DEPLOYMENT=gpt-4o-mini

# Optional defaults
ENTRA_AUDIT_TAG_PREFIX=env:
ENTRA_GRAPH_PAGE_SIZE=999
```

---

## Phased delivery

### Phase 1 — Graph foundation (no AI)
- `EntraGraphService` + five audit classes
- CLI with JSON/CSV output
- Unit tests with recorded Graph responses or mock `GraphServiceClient`

### Phase 2 — Multi-agent layer
- Microsoft Agent Framework orchestrator + specialist agents wrapping Phase 1 tools
- Chat host project

### Phase 3 — Hardening
- Caching / delta queries for large tenants
- Scheduled run (Azure Container Apps Job or GitHub Action with federated creds)
- Optional: export to Excel, email report, integrate with Defender/Entra recommendations

---

## Risks and mitigations

| Risk | Mitigation |
|------|------------|
| Large tenants (10k+ SPs) | Pagination, parallel app lookups in batches, optional `$filter` on `servicePrincipalType` |
| Graph throttling | Retry policy, cache app list per run |
| passwordCredentials sync lag | Compare SP + application credentials; document in report |
| LLM hallucination | Agents only call registered tools; numbers come from Graph DTOs |
| Over-permissioned app | Read-only app roles; separate audit identity |

---

## What this is not (v1)

- No automatic secret rotation or SP deletion (report-only)
- No write to `application.tags` (read-only governance)
- Not a replacement for **Entra ID Governance** / **Workload ID** premium features — complements them with custom rules and chat

---

## Verification

1. Configure **APP_REG_MAF_DEMO** in `secrets.json` (or fallback files); grant Graph read permissions + admin consent; verify `ClientSecretCredential` token acquisition.
2. CLI: `expired-secrets` returns known test SPs from your tenant.
3. CLI: `--tag YourManifestTag` matches apps in portal manifest.
4. Chat: same queries return consistent counts as CLI.
5. Run in pipeline with federated workload identity for weekly governance report.

---

## Next step after plan approval

Implement **Phase 1** in a new `EntraSpGovernance` solution (or your preferred repo name), then layer **Microsoft Agent Framework** for chat in Phase 2.
