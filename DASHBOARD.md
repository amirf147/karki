# Drill Sergeant Dashboard Architecture

This document explains the architecture and mechanics of the local Python observability dashboard for the Drill Sergeant Activity Tracker.

## 1. Telemetry Pipeline
The local dashboard backend (`dashboard_server.py`) operates as a lightweight Python daemon that aggregates telemetry from Azure without requiring heavy Azure SDK dependencies.
- **Data Collection:** It executes standard Azure CLI commands (`az monitor app-insights query`, `az webapp show`, `az appservice plan show`, `az storage queue show`) via `subprocess`.
- **KQL Queries:** It fetches live logs directly from Application Insights (`appi-drillsergeant-7626`) using Kusto Query Language (KQL). The unified query uses `union isfuzzy=true` across `traces`, `requests`, `exceptions`, `AzureDiagnostics`, `StorageBlobLogs`, `StorageQueueLogs`, and `AzureActivity` to surface both application and infrastructure-level telemetry in a single stream.
- **Thread-Safe Caching:** A background loop continuously polls Azure every 10 seconds. The results are stored in an in-memory `TELEMETRY_CACHE` dictionary protected by a `threading.Lock()`. This prevents UI endpoints from blocking on slow CLI commands and ensures instantaneous UI renders.
- **Resource Normalization:** `_normalize_infra_resource()` maps `ResourceId` fragments in infrastructure logs (e.g., `VAULTS/`, `STORAGEACCOUNTS/.../QUEUESERVICES`) back to the correct dashboard card names, enabling cross-filtering between infrastructure events and the UI health cards.

## 2. Data Model & API Endpoints
The backend exposes three lightweight REST endpoints to the HTML frontend:

- **`/api/health`**: Runs `az webapp show` for Function App and TTS App, `az appservice plan show` for `plan-drillsergeant`, and `az storage queue show` for `telegram-messages`. Returns an array of resource statuses — `Online`, `Warning (amber)`, or `Offline` — for each resource card.
- **`/api/logs`**: Executes the unified `union isfuzzy=true` KQL query to fetch the last 150 log events. Logs include coloured inline type badges (`{AZUREDIAG}`, `{STORAGEQUEUELOG}`, `{AZUREACTIVITY}`) to distinguish infrastructure log sources. The `cloud_RoleName` and `ResourceId` are normalized to a `resource` field, allowing the frontend UI to interactively filter logs by clicking on a specific resource health card. Logs are returned in chronological order (oldest first) so the frontend auto-scroll logic pushes the newest logs to the absolute bottom of the terminal window.
- **`/api/economics`**: Downloads the `ledger.json` blob from Azure Storage to render the 24-hour infrastructure spend and service cost breakdown.

## 3. Resource Health Cards

The dashboard displays the following resource health cards, each with an icon badge and status pill:

| Card | Resource | Icon | Health Source |
|:---|:---|:---|:---|
| `func-drillsergeant-7626` | Azure Function App | ⚡ | `az webapp show` |
| `app-drillsergeant-tts-7626` | TTS Web App | 🔊 | `az webapp show` |
| `plan-drillsergeant` | App Service Plan (B1) | 🏗 | `az appservice plan show` |
| `telegram-messages` | Storage Queue | 📨 | `az storage queue show` |
| `stdrillsergeant7626` | Storage Account | 💾 | Static (always shown) |
| `kv-drillsergeant-7626` | Key Vault | 🔐 | Static (always shown) |

Clicking any card filters the live terminal stream to show only logs from that resource (including infrastructure log aliases such as `AuditEvent` entries from Key Vault).

## 4. Log Filtering Architecture

The frontend `RESOURCE_ALIASES` JavaScript map enables **multi-alias matching**: a single card click matches all known log source names associated with that resource:

```javascript
const RESOURCE_ALIASES = {
    "kv-drillsergeant-7626": ["kv-drillsergeant-7626", "VAULTS/KV-DRILLSERGEANT-7626", "AuditEvent"],
    "stdrillsergeant7626":   ["stdrillsergeant7626", "STORAGEACCOUNTS/STDRILLSERGEANT7626"],
    "telegram-messages":     ["telegram-messages", "STORAGEACCOUNTS/.../QUEUESERVICES"],
    // ... etc.
};
```

`logMatchesResourceFilter()` uses substring matching (not exact equality) to handle partial `ResourceId` paths returned by Azure infrastructure logs.

## 5. Observability Workspace

All telemetry streams into a single **user-owned Log Analytics Workspace** (`law-drillsergeant-7626`) in `drill-sergeant-rg`. App Insights (`appi-drillsergeant-7626`) was relinked to this workspace on July 27, 2026 to replace the Azure-managed workspace that carried a System Deny Assignment blocking infrastructure diagnostic settings.

The KQL query in `dashboard_server.py` is designed with `isfuzzy=true` to degrade gracefully — it returns application logs immediately, and infrastructure log tables (`AzureDiagnostics`, `StorageBlobLogs`, `StorageQueueLogs`) populate automatically as diagnostic settings propagate (5–10 minutes after enabling).

## 6. Network Setup & Vanity Domain
To provide a professional demo experience, the dashboard supports a custom local vanity domain (`https://drillsergeant.internal`).
- **Port Binding:** The Python server binds to port `443` using an `ssl.SSLContext` wrapping a self-signed certificate (`cert.pem` / `key.pem`) generated via `mkcert`. Falls back to `8080` and `5000` if port 443 is unavailable.
- **Local DNS Mapping:** A dedicated PowerShell script (`setup_local_domain.ps1`) automatically elevates to Administrator (prompting UAC if necessary) to inject `127.0.0.1 drillsergeant.internal` into the Windows `hosts` file.
- **Cross-Browser TLS Trust:** `mkcert -install` registers the local root CA into both the Windows System Certificate Store (used by Chrome/Edge) and the Firefox NSS database (used by Gecko browsers), ensuring a clean padlock without security warnings.
