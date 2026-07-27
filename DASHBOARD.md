# Drill Sergeant Dashboard Architecture

This document explains the architecture and mechanics of the local Python observability dashboard for the Drill Sergeant Activity Tracker.

## 1. Telemetry Pipeline
The local dashboard backend (`dashboard_server.py`) operates as a lightweight Python daemon that aggregates telemetry from Azure without requiring heavy Azure SDK dependencies. 
- **Data Collection:** It executes standard Azure CLI commands (`az monitor app-insights query`, `az webapp show`) via `subprocess`.
- **KQL Queries:** It fetches live logs directly from the connected Application Insights instance using Kusto Query Language (KQL), extracting traces, requests, and exceptions.
- **Thread-Safe Caching:** A background loop continuously polls Azure every 10 seconds. The results are stored in an in-memory `TELEMETRY_CACHE` dictionary protected by a `threading.Lock()`. This prevents UI endpoints from blocking on slow CLI commands and ensures instantaneous UI renders.

## 2. Data Model & API Endpoints
The backend exposes three lightweight REST endpoints to the HTML frontend:

- **`/api/health`**: Runs `az webapp show` to check the scaling state (e.g., `QuotaExceeded`, `Running`) of the Function App and TTS App Service. It returns an array of resource statuses indicating whether they are "Online / Provisioned" or "Asleep / Scaled Zero".
- **`/api/logs`**: Executes a KQL query to fetch the last 150 log events. The `cloud_RoleName` is explicitly mapped to a `resource` field, allowing the frontend UI to interactively filter logs by clicking on a specific Resource Health card. Logs are returned in chronological order (oldest first in the array) so the frontend auto-scroll logic pushes the newest logs to the absolute bottom of the terminal window.
- **`/api/economics`**: Downloads the `ledger.json` blob from Azure Storage to render the 24-hour infrastructure spend and service cost breakdown.

## 3. Network Setup & Vanity Domain
To provide a professional demo experience, the dashboard supports a custom local vanity domain (`http://drillsergeant.internal`).
- **Port Binding Fallback:** The Python server attempts to bind to port `80` (the standard HTTP port) on `0.0.0.0` to avoid needing a port number in the URL. If port 80 is in use, it gracefully falls back to `8080`, and finally to `5000`.
- **Local DNS Mapping:** A dedicated PowerShell script (`setup_local_domain.ps1`) automatically elevates to Administrator (prompting UAC if necessary) to inject `127.0.0.1 drillsergeant.internal` into the `C:\Windows\System32\drivers\etc\hosts` file, seamlessly routing the vanity domain to the local daemon.
