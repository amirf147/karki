# System Architecture: Tactical Agentic Activity Tracker

This document details the end-to-end telemetry, component topology, current operational routing, and autonomous expansion roadmap of the Tactical Agentic Activity Tracker. Built as a .NET 10 Isolated Worker multi-agent system on Azure, it is designed for high-impact edge synthesis and serverless economic efficiency.

---

## 1. Component Topology

The system relies on a decoupled cloud infrastructure pattern, ensuring asynchronous resilience, zero static cost, and minimal response latency.

### The Serverless Host
* **`func-drillsergeant-7626`**: The core orchestrator. A .NET 10 Isolated Worker Azure Function App running on an Azure App Service Plan (`plan-drillsergeant`, B1 Basic plan with AlwaysOn for active dev/demos, F1 Free plan fallback, Linux container). It handles:
  - **Webhook Ingestion**: `TelegramWebhookFunction.cs` — receives Telegram webhooks, logs a billing transaction, enqueues to `telegram-messages`, immediately returns HTTP `200 OK`.
  - **Timer Trigger**: `MorningBriefingTimerFunction.cs` — fires at `0 15 2 * * *` (02:15 UTC / 05:15 EET) and calls `ExecuteMorningBriefingAsync()` directly on `AgentOrchestrator`, bypassing the webhook→queue pipeline.
  - **Queue Trigger Worker**: `AgentWorkerFunction.cs`
  - **Command Router & LLM Orchestrator**: `AgentOrchestrator.cs`
  - **Agent 1 (Act)**: Drill Sergeant motivational script generator (`drill_prompt.md`).
  - **Agent 2 (Sense)**: `RssScoutService.cs` (`IScoutService`) for live market RSS ingestion.
  - **Agent 3 (Plan)**: `TacticalWedgeService.cs` (`IWedgeStrategistService`) for **3-part** Surgical MVP strategy planning (`wedge_prompt.md`): 1. Tactical Gap, 2. Proof of Work Blueprint, 3. CTO Pitch Angle.
  - **Billing Ledger**: `BillingService.cs` (`IBillingService`) — injected into both `TelegramWebhookFunction` and `AgentOrchestrator`. Appends `LedgerTransaction` records to `billing-ledger/ledger.json` in blob storage after every significant operation.
  - **Startup Notification**: `Program.cs` launches a background `Task.Run` after 5s to send a Telegram startup message and log a billing probe — visible as "Hello! Drill Sergeant service setup is complete."

### The Compute Tool
* **`app-drillsergeant-tts-7626`**: Containerized C# ASP.NET Core API hosted on Azure App Services exposing `POST /mcp/execute` with `X-API-Key` authentication. Wraps dual TTS providers via Model Context Protocol:
  - **Google Gemini 2.5 Flash TTS** (`gemini-2.5-flash-preview-tts` Sadachbia voice with inline emotional tags like `[shouting]`, `[pause]`).
  - **Azure Cognitive Speech Services** (`en-US-AvaMultilingualNeural`).
  - The orchestrator implements a 3-tier automatic fallback: Gemini TTS → Azure TTS on quota exhaustion (`TooManyRequests`/429/`RESOURCE_EXHAUSTED`) or HTTP error, with `"dummy_error_path.wav"` as last-resort sentinel.

### The Persistence & Storage Layer
* **`stdrillsergeant7626`**: Azure Storage Account managing:
  - **Queue**: `telegram-messages` (webhook decoupling)
  - **Blobs**: `audio-briefs/`, `billing-ledger/`, `user-state/`, `candidate-profile/`, `market-intel/`, `wedge-plans/`

### The Cryptographic Vault
* **`kv-drillsergeant-7626`**: Azure Key Vault providing `TELEGRAM_BOT_TOKEN` and `MCP_API_KEY` as App Settings Key Vault references (resolved at the App Service platform level, not by application code directly). `DefaultAzureCredential` in `AgentOrchestrator.cs` authenticates against **Azure OpenAI** (not Key Vault) using `https://ai.azure.com/.default` scope.

### The Observability Layer
* **`appi-drillsergeant-7626`**: Application Insights instance, now backed by a **user-owned Log Analytics Workspace** (`law-drillsergeant-7626` in `drill-sergeant-rg`) to avoid Azure managed-resource-group deny locks.
* **`law-drillsergeant-7626`**: User-owned Log Analytics Workspace receiving:
  - Application telemetry: `traces`, `requests`, `exceptions` (via App Insights)
  - **Key Vault audit events** (`AzureDiagnostics`, diagnostic setting: `kv-to-law-audit`)
  - **Storage Blob operations** (`StorageBlobLogs`, diagnostic setting: `st-blob-to-law`)
  - **Storage Queue operations** (`StorageQueueLogs`, diagnostic setting: `st-queue-to-law`)
* **Local Observability Dashboard**: Python daemon (`dashboard_server.py`) + dark-themed web UI (`dashboard/index.html`) running locally. Polls Azure CLI / KQL every 10 seconds. Surfaces resource health cards (Function App, TTS App, ASP `plan-drillsergeant`, Storage Queue), live terminal log stream (with multi-alias filtering and infra log type badges), and unit economics from `billing-ledger/ledger.json`.

---

## 2. Current 3-Agent Triad Execution & Command Flow

```mermaid
graph TD
    TelegramUser["Telegram User"] -->|"HTTP POST /telegram/webhook"| Webhook["TelegramWebhookFunction"]
    Timer["MorningBriefingTimerFunction\n(0 15 2 * * *)"] -->|"Direct call (no queue)"| Orchestrator

    Webhook -->|"Enqueue Payload"| Queue["Azure Storage Queue (telegram-messages)"]
    Webhook -->|"LogTransactionAsync()"| Billing["BillingService → billing-ledger/ledger.json"]
    Queue -->|"Queue Trigger"| Worker["AgentWorkerFunction"]
    Worker -->|"ProcessUserRequestAsync()"| Router{"AgentOrchestrator Router"}

    Router -->|"/scout"| Scout["Agent 2: RssScoutService"]
    Scout -->|"Fetch RSS"| RSS["WeWorkRemotely RSS"]
    Scout -->|"LLM 2-Sentence Summary"| AzureOpenAI["Azure OpenAI (gpt-4.1-nano)"]
    AzureOpenAI -->|"Text Reply"| TelegramUser

    Router -->|"/plan or /wedge"| Wedge["Agent 3: TacticalWedgeService"]
    Wedge -->|"Fetch Live Intel"| Scout
    Wedge -->|"Generate 3-Part Strategy"| AzureOpenAI
    AzureOpenAI -->|"Markdown Plan"| TelegramUser

    Router -->|"/morning (or timer)"| Morning["ExecuteMorningBriefingAsync\n(blob-cached, in-process pipeline)"]
    Morning -->|"Scout → Wedge → Drill pipeline"| AzureOpenAI
    Morning -->|"Save market-intel/ & wedge-plans/"| BlobStorage["Azure Blob Storage (stdrillsergeant7626)"]

    Router -->|"/speak"| MCP["MCP TTS Server (app-drillsergeant-tts-7626)"]
    MCP -->|"Upload .wav + SAS Token"| BlobStorage
    BlobStorage -->|"ffmpeg (.wav -> .ogg OPUS)"| TelegramService["TelegramService"]
    TelegramService -->|"sendVoice"| TelegramUser

    Router -->|"General Message"| Drill["Agent 1: Drill Sergeant"]
    Drill -->|"Motivation Script"| AzureOpenAI
    AzureOpenAI -->|"Text + /speak prompt"| TelegramUser

    Orchestrator -->|"LogTransactionAsync()"| Billing
```

---

## 3. Implemented Morning Briefing Pipeline (Synchronous Blob-Cached)

The autonomous morning briefing is **not** event-driven queue handoff — it is a synchronous, in-process, blob-cached pipeline inside `ExecuteMorningBriefingAsync()` in `AgentOrchestrator.cs`:

1. **Cache Check**: Reads `wedge-plans/YYYY-MM-DD.json` from blob. If found and not `IN_PROGRESS`, skips re-generation.
2. **`IN_PROGRESS` Concurrency Lock**: If another instance is running, polls with 5s delays to avoid duplicate briefings.
3. **Scout → Wedge → Drill Pipeline**: Conditionally runs all three agents in sequence if no cached plan exists.
4. **Vocal Script Generation**: Separate LLM call to generate vocal script from strategy.
5. **Script Persistence**: Saves vocal script to `user-state/{chatId}-last-script.txt`.
6. **TTS Synthesis**: Calls MCP TTS Server (Gemini with Azure fallback).
7. **SAS Signing**: Signs the blob URL with `BlobSasBuilder` for a 10-minute expiry.
8. **Audio Delivery**: Downloads, transcodes `.wav` → `.ogg` via in-container `ffmpeg` subprocess in `TelegramService.cs`, dispatches via `sendVoice`.

**Timer CRON:** `0 15 2 * * *` — fires at **02:15 UTC (05:15 EET)**. *(Previously documented as midnight / 06:00 / 07:00 UTC — those were all incorrect.)*
