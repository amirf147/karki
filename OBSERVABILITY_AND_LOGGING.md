# Observability & Logging

This document outlines the methodologies implemented within the Tactical Agentic Activity Tracker to guarantee total system visibility, track precise cloud unit economics, and resolve execution bottlenecks.

---

## 1. The Cost Logging Framework (Hybrid Billing Model)

To prevent unexpected budget exhaustion during automated multi-agent deployments, a custom, high-precision `BillingService` (`IBillingService.cs`) was engineered to capture transactional economics and fixed infrastructure baseline costs in real-time.

### Why Baseline Costs (ACR) Were Initially Omitted & How We Solved It
Initially, the billing system was designed strictly as an **Event-Driven Transactional Ledger** (logging a transaction only when an incoming Telegram request invoked LLM, Queue, or Blob operations). Because Azure Container Registry (**ACR Basic SKU: `crdrillsergeant7626`**) charges a fixed daily flat fee of ~$0.167/day ($5.00/month) directly at the subscription level—independent of incoming HTTP webhooks—an event-only logger omitted it from runtime receipts.

To guarantee complete financial accuracy, `BillingService.cs` was upgraded to a **Hybrid Billing Engine** that models both per-transaction micro-costs and fixed daily baseline fees:

1. **Azure Container Registry (ACR)**: Basic SKU fixed baseline fee ($0.167/day or ~$5.00/month), amortized daily.
2. **Azure OpenAI (LLM)**: Token consumption (input/output) priced at $0.00000015 and $0.00000060 respectively.
3. **Azure Cognitive Speech (TTS)**: Character serialization usage (for tracking against the 500k free monthly characters tier).
4. **Gemini Sadachbia Engine (TTS)**: Request invocations (Free Tier).
5. **Azure Blob Storage**: Blob upload ($0.000005/op) and SAS read operations ($0.0000004/op).
6. **Azure Queue Storage**: `telegram-messages` Enqueue/Dequeue operations ($0.00000004/op).
7. **Azure Key Vault**: Secret resolution & Managed Identity token reads ($0.0000003/op).
8. **Telegram Webhook Compute**: Function App executions (B1 Basic Tier — all receipts correctly display `B1 Basic tier allocated` since July 2026).

### Real-Time Ledger & Hybrid Summary Implementation
Every major orchestrator checkpoint within `AgentOrchestrator.cs` commits a `LedgerTransaction` to an immutable `ledger.json` blob housed within the `billing-ledger` container in `stdrillsergeant7626`. `TelegramWebhookFunction.cs` also logs a transaction on every inbound webhook before enqueuing.

When a user calls `/costs` via Telegram, `_billingService.GetCostSummaryAsync()` evaluates the ledger history, computes the elapsed active time, and injects the ACR Basic SKU fixed baseline cost ($0.167/day) alongside transactional micro-costs into the 24-hour and cumulative financial reports. Cost sub-commands `/costs_24h`, `/costs_30d`, and `/costs_lifetime` provide granular breakdowns.

---

## 2. Hot-Path vs. Cold-Path Architecture

During early multi-agent testing loops, a severe architectural flaw triggered an 89% spike in free-tier storage container operations within a single billing cycle.

### The Flaw: Chatty Infrastructure
The system attempted to guarantee execution safety by invoking `await containerClient.CreateIfNotExistsAsync()` directly inside the active runtime execution path (the "Hot Path"). Every TTS request or logging transaction spawned an unnecessary HTTP validation handshake against Azure Storage to confirm container presence.

### The Resolution
The architecture was refactored to treat resource initialization as a static, explicit deployment step ("Cold Path"). Container assertions were removed from the `BlobStorageService` and `BillingService` hot paths. Infrastructure is now pre-provisioned via `az storage container create` prior to code deployment. This flatlined operational validation metrics to absolute zero.

---

## 3. Agent-First Observability

During the development sprints inside the Antigravity IDE, agentic intelligence required robust telemetry streams to diagnose transient, cloud-native execution failures. The integration of Application Insights and Log Analytics provided the necessary debugging signals.

* **Surfacing 409 Storage Conflicts:** When attempting to upload raw `.wav` blobs for Telegram dispatch, Application Insights flagged HTTP `409 PublicAccessNotPermitted` errors. This allowed the developer and agent to immediately identify that modern Azure storage containers explicitly reject anonymous `PublicAccessType.Blob` uploads. This led directly to the implementation of the `BlobSasBuilder` architecture.
* **Cold Start Delays & Timeouts:** Log Analytics streams revealed that processing LLM loops synchronously within `TelegramWebhookFunction.cs` was dangerously close to hitting the Telegram API's strict webhook timeout thresholds when Azure Functions experienced "Cold Starts" from an idle state. This telemetry data drove the fundamental architectural shift to an asynchronous `telegram-messages` queue trigger decoupled model.

---

## 4. Full-Stack Infrastructure Observability (July 2026 Upgrade)

### Telemetry Workspace Architecture

Application Insights (`appi-drillsergeant-7626`) was relinked to a **user-owned Log Analytics Workspace** (`law-drillsergeant-7626`) directly in `drill-sergeant-rg`. This was necessary because the default auto-generated workspace in the Azure managed resource group (`ai_appi-..._managed`) carries a **System Deny Assignment** (`LinkedAuthorizationFailed`) that blocks external diagnostic settings from attaching.

### Infrastructure Diagnostic Settings

Three Azure Diagnostic Settings route infrastructure-level events into `law-drillsergeant-7626`:

| Diagnostic Setting | Source Resource | Log Table | Log Categories |
|:---|:---|:---|:---|
| `kv-to-law-audit` | `kv-drillsergeant-7626` | `AzureDiagnostics` | `AuditEvent` |
| `st-blob-to-law` | `stdrillsergeant7626/blobServices` | `StorageBlobLogs` | `StorageRead`, `StorageWrite`, `StorageDelete` |
| `st-queue-to-law` | `stdrillsergeant7626/queueServices` | `StorageQueueLogs` | `StorageRead`, `StorageWrite`, `StorageDelete` |

All three settings are provisioned by `enable_infra_diagnostics.sh` (idempotent — safe to re-run).

### Local Observability Dashboard (v2)

The Python daemon `dashboard_server.py` + web UI `dashboard/index.html` were significantly upgraded:

**Backend (`dashboard_server.py`)**:
- **2 new health cards**: `plan-drillsergeant` (queries ASP via `az appservice plan show`) and `telegram-messages` queue (queries `az storage queue show`).
- **Expanded KQL query** using `union isfuzzy=true` across `traces`, `requests`, `exceptions`, `AzureDiagnostics`, `StorageBlobLogs`, `StorageQueueLogs`, and `AzureActivity`. The `isfuzzy=true` flag ensures the query degrades gracefully until diagnostic settings propagate (5–10 minutes after provisioning).
- **`_normalize_infra_resource()`**: Maps `ResourceId` fragments (e.g., `VAULTS/`, `STORAGEACCOUNTS/.../QUEUESERVICES`) to dashboard card names, enabling log-to-card filtering for infrastructure resources.

**Frontend (`dashboard/index.html`)**:
- **Icon badges** per resource type (⚡ Function App, 🏗 App Service Plan, 📨 Storage Queue, 🔐 Key Vault, 💾 Storage Account).
- **`amber` status pill** for warning states (ASP provisioning, transient queue errors).
- **`RESOURCE_ALIASES` map** — clicking any card matches logs by name AND any known alias.
- **`logMatchesResourceFilter()`** — multi-alias substring matching replaces exact equality.
- **Coloured log type badges** — `{AZUREDIAG}`, `{STORAGEQUEUELOG}`, `{AZUREACTIVITY}` inline colour indicators distinguish infrastructure log sources in the terminal stream.
