# System Architecture: Tactical Agentic Activity Tracker

This document details the end-to-end telemetry, component topology, current operational routing, and autonomous expansion roadmap of the Tactical Agentic Activity Tracker. Built as a .NET 10 Isolated Worker multi-agent system on Azure, it is designed for high-impact edge synthesis and serverless economic efficiency.

---

## 1. Component Topology

The system relies on a decoupled cloud infrastructure pattern, ensuring asynchronous resilience, zero static cost, and minimal response latency.

### The Serverless Host
* **`func-drillsergeant-7626`**: The core orchestrator. A .NET 10 Isolated Worker Azure Function App running on an Azure App Service Plan (`plan-drillsergeant`, B1 Basic plan with AlwaysOn for active dev/demos, F1 Free plan fallback, Linux container). It handles:
  - **Webhook Ingestion**: `TelegramWebhookFunction.cs`
  - **Queue Trigger Worker**: `AgentWorkerFunction.cs`
  - **Command Router & LLM Orchestrator**: `AgentOrchestrator.cs`
  - **Agent 1 (Act)**: Drill Sergeant motivational script generator (`drill_prompt.md`).
  - **Agent 2 (Sense)**: `RssScoutService.cs` (`IScoutService`) for live market RSS ingestion.
  - **Agent 3 (Plan)**: `TacticalWedgeService.cs` (`IWedgeStrategistService`) for 4-section Surgical MVP strategy planning (`wedge_prompt.md`).

### The Compute Tool
* **`app-drillsergeant-tts-7626`**: Containerized C# ASP.NET Core API hosted on Azure App Services. Wraps dual TTS providers via Model Context Protocol (`/mcp/execute`):
  - **Google Gemini 2.5 Flash TTS** (`gemini-2.5-flash-preview-tts` Sadachbia voice with inline emotional tags like `[shouting]`, `[pause]`).
  - **Azure Cognitive Speech Services** (`en-US-AvaMultilingualNeural`).

### The Persistence & Storage Layer
* **`stdrillsergeant7626`**: Azure Storage Account managing asynchronous workload queues (`telegram-messages`) and private blob containers (`audio-briefs`, `ledger`) with SAS token signing.

### The Cryptographic Vault
* **`kv-drillsergeant-7626`**: Azure Key Vault providing seamless secret retrieval via Managed Identities (`DefaultAzureCredential`).

---

## 2. Current 3-Agent Triad Execution & Command Flow

```mermaid
graph TD
    TelegramUser["Telegram User"] -->|"HTTP POST /telegram/webhook"| Webhook["TelegramWebhookFunction"]
    Webhook -->|"Enqueue Payload"| Queue["Azure Storage Queue (telegram-messages)"]
    Queue -->|"Queue Trigger"| Worker["AgentWorkerFunction"]
    Worker -->|"ProcessUserRequestAsync()"| Router{"AgentOrchestrator Router"}

    Router -->|"/scout"| Scout["Agent 2: RssScoutService"]
    Scout -->|"Fetch RSS"| RSS["WeWorkRemotely RSS"]
    Scout -->|"LLM 2-Sentence Summary"| AzureOpenAI["Azure OpenAI (gpt-4.1-nano)"]
    AzureOpenAI -->|"Text Reply"| TelegramUser

    Router -->|"/plan or /wedge"| Wedge["Agent 3: TacticalWedgeService"]
    Wedge -->|"Fetch Live Intel"| Scout
    Wedge -->|"Generate 4-Section Strategy"| AzureOpenAI
    AzureOpenAI -->|"Markdown Plan"| TelegramUser

    Router -->|"/speak"| MCP["MCP TTS Server (app-drillsergeant-tts-7626)"]
    MCP -->|"Upload .wav + SAS Token"| BlobStorage["Azure Blob Storage"]
    BlobStorage -->|"ffmpeg (.wav -> .ogg OPUS)"| TelegramService["TelegramService"]
    TelegramService -->|"sendVoice"| TelegramUser

    Router -->|"General Message"| Drill["Agent 1: Drill Sergeant"]
    Drill -->|"Motivation Script"| AzureOpenAI
    AzureOpenAI -->|"Text + /speak prompt"| TelegramUser
```

---

## 3. Autonomous Knowledge Base & Inter-Agent Handoff Expansion

Currently, Agent 3 dynamically fetches Agent 2's RSS feed on-demand. To evolve into a fully autonomous multi-agent system, the architecture is expanding in phases.

1. **Persistent Knowledge Store (Active)**:
   - Azure Blob Storage via `StorageKnowledgeService` is currently active.
   - It persists `candidate-profile/{chatId}-resume.md` to inject specific candidate data into Agent 3's strategy generation.
   - It stores ephemeral system memory in `user-state/{chatId}-last-script.txt` for the TTS `/speak` engine, resolving serverless cold-start data wipes.
2. **Event-Driven Handoff**:
   - Scout runs via `TimerTrigger` at midnight -> Writes `RAW_MARKET_INTEL` snapshot to Knowledge Store -> Publishes `ScoutIntelFoundEvent`.
   - Tactical Wedge Strategist wakes up on `ScoutIntelFoundEvent` -> Reads candidate profile & intel -> Formulates 4-section plan -> Saves to Knowledge Store.
   - Drill Sergeant runs via `TimerTrigger` at 7:00 AM -> Reads latest plan & user tasks -> Synthesizes morning audio brief via Cloud MCP TTS -> Delivers native voice note to Telegram.
