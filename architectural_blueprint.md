# Drill Sergeant Activity Tracker - Architectural Blueprint

This document provides a deep, single-source-of-truth architectural analysis of the **Drill Sergeant Activity Tracker** system, covering current production components, 3-Agent Triad interactions, data flows, and the upcoming **Autonomous Multi-Agent Knowledge Store & Event-Driven Handoff Expansion**.

---

## VIEW 1: Structural & Dependency View (Current Production Architecture)

**Goal:** Map physical coupling, service boundaries, cloud resources, and namespace hierarchies.

**Analytical Summary:**
- **Serverless Host (`func-drillsergeant-7626`)**: Built on .NET 10 Isolated Worker on an Azure App Service Plan (`plan-drillsergeant`, F1 Free Tier, Linux container).
  - **Ingestion**: `TelegramWebhookFunction.cs` receives webhooks over HTTP, enqueues base64 JSON payloads to `telegram-messages` queue in `stdrillsergeant7626`, and immediately returns HTTP `200 OK`.
  - **Orchestration & Command Routing**: `AgentWorkerFunction.cs` dequeues messages and delegates to `AgentOrchestrator.cs`. Commands are parsed via robust token matching (`mainCmd` extraction stripping `@botname` suffixes).
  - **The 3-Agent Triad Services**:
    - **Agent 1 (The Drill Sergeant / Act)**: `AgentOrchestrator` prompts Azure OpenAI (`gpt-4.1-nano`) using `drill_prompt.md` to generate high-intensity motivational briefs.
    - **Agent 2 (The Scout / Sense)**: `RssScoutService.cs` (`IScoutService`) live-fetches and parses RSS market intel feeds (`https://weworkremotely.com/categories/remote-programming-jobs.rss`) using native `XDocument` and `HttpClient`.
    - **Agent 3 (The Tactical Wedge Strategist / Plan)**: `TacticalWedgeService.cs` (`IWedgeStrategistService`) dynamically ingests `RAW_MARKET_INTEL` from `IScoutService` + candidate profile, executing `wedge_prompt.md` to output 4-section Surgical MVP Plans.
  - **LLM Client**: Azure OpenAI SDK (`ChatClient`) targeting `gpt-4.1-nano` (`drill-sergeant-resource`), authenticated securely via `DefaultAzureCredential` / Key Vault (`kv-drillsergeant-7626`).
  - **Delivery**: `TelegramService.cs` downloads generated `.wav` files via temporary SAS token from `stdrillsergeant7626` blob storage, transcodes `.wav` to `.ogg` OPUS format via an in-container `ffmpeg` subprocess, and dispatches native voice notes to Telegram (`sendVoice`).
- **Cloud MCP TTS Server (`app-drillsergeant-tts-7626`)**: Containerized C# ASP.NET Core minimal API hosted on Azure App Services exposing `POST /mcp/execute` with `X-API-Key` authentication.
  - **Dual TTS Engines**: Delegates to **Google Gemini API** (`gemini-2.5-flash-preview-tts` Sadachbia voice, supporting inline emotional cues like `[shouting]`, `[pause]`) or **Azure Cognitive Services Speech** (`en-US-AvaMultilingualNeural`).

**Diagram:**
```mermaid
graph TD
    User["Telegram App User"] -->|"HTTP POST /telegram/webhook"| Webhook["TelegramWebhookFunction (HTTP Trigger)"]
    Webhook -->|"Enqueue Base64 JSON Payload"| Queue["Azure Storage Queue (telegram-messages)"]
    Queue -->|"Queue Trigger Wake-Up"| Worker["AgentWorkerFunction"]
    
    Worker -->|"ProcessUserRequestAsync()"| Orchestrator["AgentOrchestrator"]
    Orchestrator -->|"DefaultAzureCredential"| KeyVault["Azure Key Vault (kv-drillsergeant-7626)"]
    
    subgraph "The 3-Agent Triad Services"
        Orchestrator -->|"1. Act: General Chat / /speak"| Agent1["Agent 1: Drill Sergeant (drill_prompt.md)"]
        Orchestrator -->|"2. Sense: /scout Command"| Agent2["Agent 2: RssScoutService (IScoutService)"]
        Orchestrator -->|"3. Plan: /plan or /wedge Command"| Agent3["Agent 3: TacticalWedgeService (wedge_prompt.md)"]
    end
    
    Agent2 -->|"HTTP GET (RSS Feed)"| ExternalRSS["WeWorkRemotely RSS Feed"]
    Agent3 -->|"Live Ingestion of RSS Intel"| Agent2
    
    Agent1 -->|"ChatClient.CompleteChatAsync()"| AzureOpenAI["Azure OpenAI (gpt-4.1-nano)"]
    Agent3 -->|"ChatClient.CompleteChatAsync()"| AzureOpenAI
    
    Orchestrator -->|"HTTP POST /mcp/execute (X-API-Key)"| CloudMCP["Cloud MCP Server (app-drillsergeant-tts-7626)"]
    CloudMCP -->|"HTTP POST"| GeminiTTS["Google Gemini API (gemini-2.5-flash-preview-tts)"]
    CloudMCP -->|"Speech SDK (TCP)"| AzureTTS["Azure Speech API (en-US-AvaMultilingualNeural)"]
    CloudMCP -->|"Upload .wav"| BlobStorage["Azure Blob Storage (stdrillsergeant7626)"]
    
    Orchestrator -->|"Generate 10-Min SAS Token"| BlobStorage
    Orchestrator -->|"SendAudioMessageAsync(SAS_URL)"| TelegramService["TelegramService (ITelegramService)"]
    TelegramService -->|"Subprocess ffmpeg (.wav -> .ogg OPUS)"| FFmpeg["In-Container ffmpeg"]
    TelegramService -->|"HTTP POST /bot{token}/sendVoice"| TelegramAPI["Telegram Bot API"]
    TelegramAPI -->|"Native Voice Note / Text Reply"| User
```

---

## VIEW 2: Data Flow & Live Command Routing View

**Goal:** Track exact execution pathways for each Telegram command (`/scout`, `/plan`, `/wedge`, `/speak`, `/costs`, `/status`, and general text messages).

**Data Flow Summary:**
1. **`/scout`**: `AgentOrchestrator` calls `_scoutService.FetchLatestIntelAsync(maxItems: 3)` -> Formats `RAW_MARKET_INTEL` -> Calls LLM to summarize into 2 punchy sentences -> Logs transaction cost to ledger -> Dispatches text report + raw RSS items to Telegram.
2. **`/plan` or `/wedge`**: `AgentOrchestrator` calls `_scoutService.FetchLatestIntelAsync(maxItems: 3)` -> Passes raw RSS intel + candidate profile to `TacticalWedgeService` -> `TacticalWedgeService` loads system prompt from `wedge_prompt.md` -> Azure OpenAI generates 4-section plan -> Returns structured Markdown strategy + transaction receipt to Telegram.
3. **`/speak`**: Takes last generated script in memory -> Calls Cloud MCP TTS Server -> Receives `.wav` -> Uploads to Blob Storage with transient 10-min SAS token -> Downloads and transcodes via `ffmpeg` to `.ogg` -> Sends native voice note via `sendVoice`.
4. **General Text**: Invokes Agent 1 (Drill Sergeant) using `drill_prompt.md` -> Saves generated transcript to memory for `/speak` -> Returns text response + cost receipt.

**Diagram:**
```mermaid
sequenceDiagram
    autonumber
    actor User as Telegram User
    participant Webhook as TelegramWebhookFunction
    participant Queue as Storage Queue (telegram-messages)
    participant Worker as AgentWorkerFunction
    participant Orchestrator as AgentOrchestrator
    participant Scout as RssScoutService (Agent 2)
    participant Wedge as TacticalWedgeService (Agent 3)
    participant AzureOpenAI as Azure OpenAI (gpt-4.1-nano)
    participant Telegram as TelegramService
    
    User->>Webhook: HTTP POST /telegram/webhook ("/wedge" or "/plan")
    Webhook->>Queue: Enqueue Base64 JSON Payload
    Webhook-->>User: HTTP 200 OK (Immediate response)
    
    Queue->>Worker: Trigger on new message item
    Worker->>Orchestrator: ProcessUserRequestAsync("/wedge", chatId)
    
    Note over Orchestrator: Command Router: mainCmd == "/wedge"
    Orchestrator->>Scout: FetchLatestIntelAsync(maxItems: 3)
    Scout->>Scout: HTTP GET RSS Feed & Parse XDocument
    Scout-->>Orchestrator: Return RAW_MARKET_INTEL
    
    Orchestrator->>Wedge: GenerateStrategyAsync(rawIntel, candidateProfile)
    Note over Wedge: Reads prompts/wedge_prompt.md
    Wedge->>AzureOpenAI: CompleteChatAsync(wedge_prompt + profile + intel)
    AzureOpenAI-->>Wedge: Return 4-Section Surgical MVP Plan
    Wedge-->>Orchestrator: Return (StrategyText, InputTokens, OutputTokens)
    
    Orchestrator->>Telegram: SendTextMessageAsync(chatId, StrategyText + CostReceipt)
    Telegram-->>User: Deliver 🎯 TACTICAL WEDGE STRATEGY
```

---

## VIEW 3: Target Architecture - Autonomous Knowledge Store & Inter-Agent Handoff

**Goal:** Delineate the future expansion options for persistent memory, event-driven agent handoffs, automated scheduling, and communication boundaries.

### 1. Persistence & Shared Knowledge Store Options

| Feature | Option A: Azure Blob/Table Storage (Recommended / Zero-Cost) | Option B: Azure Cosmos DB + AI Search (Vector Store) |
| :--- | :--- | :--- |
| **Cost Profile** | $0.00 / month (Included in Azure Storage Free Tier) | ~$25–$50 / month static provisioned cost |
| **Data Models** | JSON blobs & Key-Value tables (`market-intel`, `wedge-plans`, `candidate-profile`, `daily-ledger`) | NoSQL JSON Documents + Vector Embeddings (`text-embedding-3-small`) |
| **Use Case** | Fast snapshot storage, daily state handover, historical ledger querying | Semantic search across 1000s of job postings to match candidate skill embeddings |
| **Recommendation** | **Phase 1 Target**: Native Azure Table & Blob Storage fits existing zero-cost infrastructure perfectly. | **Phase 2 Expansion**: Upgrade when market intel volume exceeds 10,000 items. |

---

### 2. Inter-Agent Communication & Handoff Models

#### A. Current Synchronous In-Process Routing (MVP State)
- `AgentOrchestrator` handles all routing directly in-memory upon Telegram HTTP webhooks.
- *Pros*: Zero latency overhead, simple debugging.
- *Cons*: User must manually request `/scout` or `/wedge`; no autonomous background execution.

#### B. Target Event-Driven Asynchronous Handoff (Production Expansion Target)
- **Scout Ingestion Cron (`TimerTrigger`)**: Runs automatically at midnight (e.g. `0 0 0 * * *`). Scrapes market RSS, writes `RAW_MARKET_INTEL` snapshot to Blob Storage (`market-intel/YYYY-MM-DD.json`), and publishes a `ScoutIntelFoundEvent` to Azure Storage Queue (`scout-events`).
- **Wedge Strategist Worker (`QueueTrigger`)**: Wakes up when `ScoutIntelFoundEvent` arrives. Reads candidate profile + intel from Blob Storage, executes `wedge_prompt.md`, saves generated strategy to `wedge-plans/YYYY-MM-DD.json`, and publishes `WedgeStrategyCreatedEvent`.
- **Drill Sergeant Briefing Cron (`TimerTrigger`)**: Runs automatically every morning at 7:00 AM (e.g. `0 0 7 * * *`). Reads latest `WedgePlan` + candidate daily tasks from storage, compiles morning audio transcript, calls MCP TTS server (`app-drillsergeant-tts-7626`), and dispatches native voice note to user's Telegram.

```mermaid
graph TD
    subgraph "1. Midnight Scanning (Agent 2)"
        Timer1["TimerTrigger (0 0 0 * * *)"] --> ScoutSvc["RssScoutService"]
        ScoutSvc -->|"HTTP GET"| RSS["Job Boards / Tech RSS"]
        ScoutSvc -->|"Save Market Snapshot"| KnowledgeStore[("Azure Knowledge Store<br/>(Blob / Table Storage)<br/>• market-intel/<br/>• wedge-plans/<br/>• candidate-profile/<br/>• user-state/")]
        ScoutSvc -->|"Publish Event"| ScoutQueue["Storage Queue (scout-events)"]
    end
    
    subgraph "2. Strategic Planning (Agent 3)"
        ScoutQueue -->|"Queue Trigger"| WedgeWorker["WedgeStrategistWorker"]
        WedgeWorker -->|"Read Intel & Profile"| KnowledgeStore
        WedgeWorker -->|"Call Azure OpenAI (wedge_prompt)"| AzureOpenAI["Azure OpenAI (gpt-4.1-nano)"]
        WedgeWorker -->|"Save 4-Section Strategy"| KnowledgeStore
        WedgeWorker -->|"Publish Event"| PlanQueue["Storage Queue (plan-events)"]
    end
    
    subgraph "3. Daily Morning Briefing (Agent 1)"
        Timer2["TimerTrigger (0 0 7 * * *)"] --> DrillWorker["DrillSergeantBriefingWorker"]
        DrillWorker -->|"Read Latest Plan & Tasks"| KnowledgeStore
        DrillWorker -->|"Generate Audio Brief"| CloudMCP["Cloud MCP TTS Server"]
        CloudMCP -->|"Transcode & Dispatch"| Telegram["Telegram App (Native Voice Note)"]
    end
```

---

### 3. User Communication Boundaries

- **Single Commander Model (Recommended)**: 
  - **Drill Sergeant (Agent 1)** remains the single primary interface to the user. Agents 2 and 3 operate as background intelligence officers.
  - The daily morning audio brief synthesizes the Scout findings and Wedge strategy into a cohesive, high-intensity vocal brief.
  - Manual commands (`/scout`, `/wedge`, `/costs`) remain available as on-demand diagnostic commands.

---

## ❓ Architectural Status & Roadmap Checklist

- ✅ **Completed**: Serverless Webhook Ingestion with Queue Decoupling (`telegram-messages`).
- ✅ **Completed**: Dual-Engine MCP TTS Server (`app-drillsergeant-tts-7626`) with SAS Security & Edge FFmpeg Transcoding.
- ✅ **Completed**: Unit Economics Ledger & Billing Observatory (`/costs`).
- ✅ **Completed**: Agent 2 (`RssScoutService`) live RSS market intel parser (`/scout`).
- ✅ **Completed**: Agent 3 (`TacticalWedgeService`) Surgical MVP Strategy Planner (`/plan` / `/wedge`).
- ✅ **Completed**: Robust command parsing (`mainCmd` extraction stripping `@botname` suffixes).
- ⏳ **Phase 1 Next Milestone**: Implement Azure Blob/Table Storage `KnowledgeBaseService` to persist `RAW_MARKET_INTEL` and `WEDGE_PLAN` snapshots across sessions.
- ⏳ **Phase 2 Next Milestone**: Add `TimerTrigger` CRON schedules for autonomous midnight scouting and 7:00 AM morning voice note briefings.
