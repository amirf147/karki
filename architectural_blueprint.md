# Drill Sergeant Activity Tracker - Architectural Blueprint

This document provides a deep, single-source-of-truth architectural analysis of the **Drill Sergeant Activity Tracker** system, covering current production components, 3-Agent Triad interactions, data flows, and the upcoming **Autonomous Multi-Agent Knowledge Store & Event-Driven Handoff Expansion**.

---

## VIEW 1: Structural & Dependency View (Current Production Architecture)

**Goal:** Map physical coupling, service boundaries, cloud resources, and namespace hierarchies.

**Analytical Summary:**
- **Serverless Host (`func-drillsergeant-7626`)**: Built on .NET 10 Isolated Worker on an Azure App Service Plan (`plan-drillsergeant`, B1 Basic Tier for active dev/demos with AlwaysOn, configurable to F1 Free Tier for single-daily scheduled cron operation, Linux container). Runtime pinned to `DOTNET-ISOLATED|10`. Deployed via `WEBSITE_RUN_FROM_PACKAGE=1` to prevent `wwwroot` DLL file locks during zip deployment.
  - **Ingestion**: `TelegramWebhookFunction.cs` receives webhooks over HTTP, enqueues base64 JSON payloads to `telegram-messages` queue in `stdrillsergeant7626`, and immediately returns HTTP `200 OK`.
  - **Orchestration & Command Routing**: `AgentWorkerFunction.cs` dequeues messages and delegates to `AgentOrchestrator.cs`. Commands are parsed via robust token matching (`mainCmd` extraction stripping `@botname` suffixes).
  - **The 3-Agent Triad Services**:
    - **Agent 1 (The Drill Sergeant / Act)**: `AgentOrchestrator` prompts Azure OpenAI (`gpt-4.1-nano`) using `drill_prompt.md` to generate high-intensity motivational briefs.
    - **Agent 2 (The Scout / Sense)**: `RssScoutService.cs` (`IScoutService`) live-fetches and parses RSS market intel feeds (`https://weworkremotely.com/categories/remote-programming-jobs.rss`) using native `XDocument` and `HttpClient`.
    - **Agent 3 (The Tactical Wedge Strategist / Plan)**: `TacticalWedgeService.cs` (`IWedgeStrategistService`) dynamically ingests `RAW_MARKET_INTEL` from `IScoutService` + candidate profile from blob storage (`candidate-profile/{chatId}-resume.md`), executing `wedge_prompt.md` to output a **3-part** Surgical MVP Plan (Tactical Gap, Proof of Work Blueprint, CTO Pitch Angle).
  - **Knowledge & Persistence Layer**: `StorageKnowledgeService.cs` (`IStorageKnowledgeService`) uses `BlobServiceClient` to persist ephemeral agent state (`user-state/`, `candidate-profile/`, `market-intel/`, `wedge-plans/`, `audio-briefs/`, `billing-ledger/`) — 6 blob containers in total.
  - **Billing Ledger**: `BillingService.cs` (`IBillingService`) — injected into both `TelegramWebhookFunction` and `AgentOrchestrator`. Appends `LedgerTransaction` records to `billing-ledger/ledger.json` via `BlobContainerClient`.
  - **Morning Briefing Timer**: `MorningBriefingTimerFunction.cs` — Azure Function with `[TimerTrigger("0 15 2 * * *")]` (02:15 UTC / 05:15 EET). Calls `ExecuteMorningBriefingAsync()` directly on `AgentOrchestrator` — bypasses webhook→queue pipeline entirely.
  - **LLM Client**: Azure OpenAI SDK (`ChatClient`) targeting `gpt-4.1-nano` (`drill-sergeant-resource`), authenticated via `DefaultAzureCredential` using `https://ai.azure.com/.default` scope. Key Vault (`kv-drillsergeant-7626`) provides `TELEGRAM_BOT_TOKEN` and `MCP_API_KEY` as App Settings references, resolved at the Azure App Service platform level (not by application code).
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
    Orchestrator -->|"DefaultAzureCredential (Azure OpenAI scope)"| AzureEntra["Azure Entra ID (Azure AD)"]
    
    subgraph "Knowledge & Persistence Layer"
        Orchestrator -->|"Save/Get Script, Intel, Plan, Profile"| StorageSvc["StorageKnowledgeService (IStorageKnowledgeService)"]
        StorageSvc -->|"BlobServiceClient"| BlobStorage["Azure Blob Storage (stdrillsergeant7626)<br/>• user-state/<br/>• candidate-profile/<br/>• market-intel/<br/>• wedge-plans/<br/>• audio-briefs/<br/>• billing-ledger/"]
        BillingSvc["BillingService (IBillingService)"] -->|"Append LedgerTransaction"| BlobStorage
    end
    
    subgraph "The 3-Agent Triad Services"
        Orchestrator -->|"1. Act: General Chat / /speak"| Agent1["Agent 1: Drill Sergeant (drill_prompt.md)"]
        Orchestrator -->|"2. Sense: /scout Command"| Agent2["Agent 2: RssScoutService (IScoutService)"]
        Orchestrator -->|"3. Plan: /plan or /wedge Command"| Agent3["Agent 3: TacticalWedgeService (wedge_prompt.md)"]
    end
    
    Agent2 -->|"HTTP GET (RSS Feed)"| ExternalRSS["WeWorkRemotely RSS Feed"]
    Agent3 -->|"Live Ingestion of RSS Intel"| Agent2
    Agent3 -->|"Read Candidate Profile"| StorageSvc
    
    Agent1 -->|"ChatClient.CompleteChatAsync()"| AzureOpenAI["Azure OpenAI (gpt-4.1-nano)"]
    Agent3 -->|"ChatClient.CompleteChatAsync()"| AzureOpenAI
    
    Orchestrator -->|"HTTP POST /mcp/execute (X-API-Key)"| CloudMCP["Cloud MCP Server (app-drillsergeant-tts-7626)"]
    CloudMCP -->|"HTTP POST"| GeminiTTS["Google Gemini API (gemini-2.5-flash-preview-tts)"]
    CloudMCP -->|"Speech SDK (TCP)"| AzureTTS["Azure Speech API (en-US-AvaMultilingualNeural)"]
    CloudMCP -->|"Upload .wav"| BlobStorage
    
    Webhook -->|"LogTransactionAsync()"| BillingSvc
    Orchestrator -->|"LogTransactionAsync()"| BillingSvc
    Timer["MorningBriefingTimerFunction\n(0 15 2 * * *)"] -->|"Direct call (bypasses queue)"| Orchestrator

    subgraph "Observability & Telemetry Layer"
        Orchestrator -->|"Telemetry Traces & Logs"| AppInsights["Application Insights (appi-drillsergeant-7626)"]
        CloudMCP -->|"Telemetry Traces & Logs"| AppInsights
        AppInsights -->|"Backed by"| LAW["Log Analytics Workspace\n(law-drillsergeant-7626)"]
        KVDiag["kv-to-law-audit\n(AzureDiagnostics)"] -->|"AuditEvent logs"| LAW
        BlobDiag["st-blob-to-law\n(StorageBlobLogs)"] -->|"Blob R/W/D logs"| LAW
        QueueDiag["st-queue-to-law\n(StorageQueueLogs)"] -->|"Queue R/W/D logs"| LAW
        DashboardServer["Local Dashboard Server (dashboard_server.py)"] -->|"union isfuzzy=true KQL"| AppInsights
        DashboardServer -->|"Read billing-ledger/ledger.json"| BlobStorage
        DashboardServer -->|"az appservice plan show / az storage queue show"| AzureRBAC["Azure Resource Manager"]
        DashboardUI["Local Web UI (dashboard/index.html)"] -->|"Polling /api/health, /api/logs, /api/economics"| DashboardServer
    end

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
1. **`/scout`**: Logs billing transactions -> Calls `_scoutService.FetchLatestIntelAsync(maxItems: 3)` -> LLM summarizes into 2 sentences -> Dispatches text report + raw RSS items to Telegram.
2. **`/plan` or `/wedge`**: Logs billing transactions -> Fetches RSS intel + candidate profile (with `MockCandidateProfile` fallback) -> `TacticalWedgeService` loads `wedge_prompt.md` -> Azure OpenAI generates **3-part** Surgical MVP Plan -> Logs OpenAI cost -> Returns Markdown strategy + receipt to Telegram.
3. **`/speak` or `/play`**: Loads `user-state/{chatId}-last-script.txt` -> Calls Cloud MCP TTS Server (Gemini → Azure fallback) -> Signs blob URL with 10-min SAS -> Downloads & transcodes `.wav` → `.ogg` OPUS via `ffmpeg` in `TelegramService` -> `sendVoice`.
4. **`/morning`, `/briefing`, `/daily`**: Calls `ExecuteMorningBriefingAsync()` (same as timer). Checks `wedge-plans/` blob cache. If cached: skips pipeline. If IN_PROGRESS: polls 5s. Otherwise: Scout → Wedge → Drill → TTS → Voice Note delivery.
5. **`/costs`**: `GetCostSummaryAsync()` -> Computes breakdown from `billing-ledger/ledger.json` -> Dispatches summary. Sub-commands: `/costs_24h`, `/costs_30d`, `/costs_lifetime`.
6. **`/start`, `/help`, `/status`, `hello`, `hi`**: Bypasses LLM/TTS -> Returns system metadata (LLM deployment, MCP URL, chat ID, status). All receipts show `B1 Basic tier allocated`.
7. **General Text**: Agent 1 (Drill Sergeant) -> `drill_prompt.md` -> Saves transcript to `user-state/` blob -> Returns text + cost receipt.

**Diagram:**
```mermaid
sequenceDiagram
    autonumber
    actor User as Telegram User
    participant Webhook as TelegramWebhookFunction
    participant Queue as Storage Queue (telegram-messages)
    participant Worker as AgentWorkerFunction
    participant Orchestrator as AgentOrchestrator
    participant Storage as StorageKnowledgeService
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
    
    Orchestrator->>Storage: GetCandidateProfileAsync(chatId)
    Storage->>Storage: Read candidate-profile/{chatId}-resume.md
    Storage-->>Orchestrator: Return Candidate Profile Text
    
    Note over Orchestrator: Fallback: if profile == "Candidate Profile not yet uploaded" use MockCandidateProfile

    Orchestrator->>Wedge: GenerateStrategyAsync(rawIntel, candidateProfile)
    Note over Wedge: Reads prompts/wedge_prompt.md
    Wedge->>AzureOpenAI: CompleteChatAsync(wedge_prompt + profile + intel)
    AzureOpenAI-->>Wedge: Return 3-Part Surgical MVP Plan
    Wedge-->>Orchestrator: Return (StrategyText, InputTokens, OutputTokens)

    Orchestrator->>Orchestrator: LogTransactionAsync("OpenAI LLM Completion", cost)

    Orchestrator->>Telegram: SendTextMessageAsync(chatId, StrategyText + CostReceipt)
    Telegram-->>User: Deliver 🎯 TACTICAL WEDGE STRATEGY
```

---

## VIEW 3: The State & Lifecycle View (User Transcript Memory & Cold-Start Recovery)

**Goal:** Track the behavioral lifecycle of the system's persistent memory, specifically how agent transcripts and candidate state survive across Azure Function cold starts.

**Analytical Summary:**
- **Initialization & Chat Handling**: A user sends a general message to Telegram. Agent 1 generates a motivation transcript.
- **State Mutation (Save)**: `AgentOrchestrator` invokes `IStorageKnowledgeService.SaveLastScriptAsync`, writing the transcript asynchronously to Azure Blob Storage under `user-state/{chatId}-last-script.txt`.
- **Compute Idle / Cold Start**: After processing (on B1 with AlwaysOn, cold starts are eliminated; on F1 fallback, ephemeral compute memory is wiped).
- **State Recovery (Load)**: Minutes or days later, the user sends `/speak`. The incoming webhook wakes a new worker instance. `AgentOrchestrator` calls `IStorageKnowledgeService.GetLastScriptAsync(chatId)`. The service reads `user-state/{chatId}-last-script.txt` from Blob Storage, successfully restoring state despite total compute memory reset.
- **Fallback**: If no blob exists for `{chatId}`, the system gracefully returns `"No script found in memory. Send a message first!"`.

**Diagram:**
```mermaid
stateDiagram-v2
    [*] --> Idle: Awaiting Telegram Webhook or Timer

    Idle --> GeneratingScript: User sends text message
    GeneratingScript --> SavingToBlob: Agent 1 completes prompt
    SavingToBlob --> Idle: Saved to user-state/{chatId}-last-script.txt

    Idle --> MorningBriefing: /morning command OR TimerTrigger (0 15 2 * * *)
    MorningBriefing --> CheckBlobCache: ExecuteMorningBriefingAsync()
    CheckBlobCache --> ReturnCachedBrief: wedge-plans/YYYY-MM-DD.json exists
    CheckBlobCache --> WaitInProgress: IN_PROGRESS sentinel found (poll 5s)
    CheckBlobCache --> RunFullPipeline: No cache found
    WaitInProgress --> CheckBlobCache: Retry after 5s
    RunFullPipeline --> SavingToBlob: Scout -> Wedge -> Drill pipeline complete
    ReturnCachedBrief --> FetchingScript: Load cached script

    Idle --> ColdStartWipe: Serverless idle timeout (F1 only; B1 AlwaysOn prevents)
    ColdStartWipe --> Idle: Static memory cleared, Blob state safe

    Idle --> FetchingScript: User sends /speak or /play command
    FetchingScript --> ScriptFound: Blob user-state/{chatId}-last-script.txt exists
    FetchingScript --> ScriptNotFound: Blob missing or GetLastScriptAsync returns null

    ScriptNotFound --> Idle: Return "No script found in memory"
    ScriptFound --> SynthesizingAudio: Call MCP TTS Server
    SynthesizingAudio --> SynthesizingAudio_Fallback: Gemini returns 429/RESOURCE_EXHAUSTED/error
    SynthesizingAudio_Fallback --> SynthesizingAudio_AzureTTS: Retry with Azure Cognitive Speech
    SynthesizingAudio_AzureTTS --> TtsErrorSentinel: Both providers fail
    TtsErrorSentinel --> Idle: Return dummy_error_path.wav sentinel
    SynthesizingAudio --> SigningSasToken: MCP uploads .wav, orchestrator signs SAS URL
    SynthesizingAudio_AzureTTS --> SigningSasToken: Azure TTS success
    SigningSasToken --> TranscodingFFmpeg: Download & ffmpeg (.wav -> .ogg OPUS) in TelegramService
    TranscodingFFmpeg --> TranscodeError: ffmpeg subprocess fails
    TranscodeError --> Dispatched: Fall back to original .wav file
    TranscodingFFmpeg --> Dispatched: sendVoice to Telegram
    Dispatched --> SendTextFallback: sendVoice fails, Markdown parse error
    SendTextFallback --> Idle: Retry as plain text via sendMessage
    Dispatched --> Idle: Ready for next trigger
```

---

## VIEW 4: Future / Planned Architecture — Event-Driven Autonomous Handoff

> [!NOTE]
> The diagram below depicts a **future planned event-driven architecture** (separate `scout-events` and `plan-events` queues, `WedgeStrategistWorker`, `DrillSergeantBriefingWorker`). The **current production implementation** is a synchronous, in-process, blob-cached pipeline inside `ExecuteMorningBriefingAsync()` — see SYSTEM_ARCHITECTURE.md Section 3 for the actual implementation.

**Goal:** Delineate future expansion options for persistent memory, event-driven agent handoffs, and dedicated worker scheduling.

### 1. Persistence & Shared Knowledge Store Options

| Feature | Option A: Azure Blob/Table Storage (Recommended / Zero-Cost) | Option B: Azure Cosmos DB + AI Search (Vector Store) |
| :--- | :--- | :--- |
| **Cost Profile** | $0.00 / month (Included in Azure Storage Free Tier) | ~$25–$50 / month static provisioned cost |
| **Data Models** | JSON blobs & Key-Value tables (`market-intel/`, `wedge-plans/`, `candidate-profile/`, `user-state/`, `billing-ledger/`) | NoSQL JSON Documents + Vector Embeddings (`text-embedding-3-small`) |
| **Use Case** | Fast snapshot storage, daily state handover, historical ledger querying, profile loading | Semantic search across 1000s of job postings to match candidate skill embeddings |
| **Recommendation** | **Phase 1 Complete (Active)**: Native Azure Blob Storage (`StorageKnowledgeService`) fits existing zero-cost infrastructure perfectly. | **Phase 2 Expansion**: Upgrade when market intel volume exceeds 10,000 items. |

---

### 2. Inter-Agent Communication & Handoff Models

#### A. Current Synchronous In-Process Routing (MVP State)
- `AgentOrchestrator` handles all routing directly in-memory upon Telegram HTTP webhooks.
- *Pros*: Zero latency overhead, simple debugging.
- *Cons*: User must manually request `/scout` or `/wedge`; no autonomous background execution.

#### B. Target Event-Driven Asynchronous Handoff (Future / Not Yet Implemented)
- **Scout Ingestion Cron (`TimerTrigger`)**: Runs automatically at midnight (e.g. `0 0 0 * * *`). Scrapes market RSS, writes `RAW_MARKET_INTEL` snapshot to Blob Storage (`market-intel/YYYY-MM-DD.json`), and publishes a `ScoutIntelFoundEvent` to Azure Storage Queue (`scout-events`).
- **Wedge Strategist Worker (`QueueTrigger`)**: Wakes up when `ScoutIntelFoundEvent` arrives. Reads candidate profile + intel from Blob Storage, executes `wedge_prompt.md`, saves generated strategy to `wedge-plans/YYYY-MM-DD.json`, and publishes `WedgeStrategyCreatedEvent`.
- **Drill Sergeant Briefing Cron (`TimerTrigger`)**: Runs automatically every morning at 7:00 AM (e.g. `0 0 7 * * *`). Reads latest `WedgePlan` + candidate daily tasks from storage, compiles morning audio transcript, calls MCP TTS server (`app-drillsergeant-tts-7626`), and dispatches native voice note to user's Telegram.

**Current Production Alternative:** All of the above is currently implemented as a single synchronous in-process call chain inside `ExecuteMorningBriefingAsync()`, triggered either via `MorningBriefingTimerFunction` (`0 15 2 * * *`) or the `/morning` Telegram command.

```mermaid
graph TD
    subgraph "1. Midnight Scanning (Agent 2)"
        Timer1["TimerTrigger (0 0 0 * * *) — FUTURE PLANNED"] --> ScoutSvc["RssScoutService"]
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
        Timer2["TimerTrigger (0 0 7 * * *) — FUTURE PLANNED"] --> DrillWorker["DrillSergeantBriefingWorker"]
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
  - Manual commands (`/scout`, `/wedge`, `/costs`, `/status`) remain available as on-demand diagnostic commands.

---

## ❓ Architectural Status & Roadmap Checklist

- ✅ **Completed**: Serverless Webhook Ingestion with Queue Decoupling (`telegram-messages`).
- ✅ **Completed**: Dual-Engine MCP TTS Server (`app-drillsergeant-tts-7626`) with SAS Security & Edge FFmpeg Transcoding.
- ✅ **Completed**: Unit Economics Ledger & Billing Observatory (`/costs`).
- ✅ **Completed**: Agent 2 (`RssScoutService`) live RSS market intel parser (`/scout`).
- ✅ **Completed**: Agent 3 (`TacticalWedgeService`) Surgical MVP Strategy Planner (`/plan` / `/wedge`).
- ✅ **Completed**: Robust command parsing (`mainCmd` extraction stripping `@botname` suffixes).
- ✅ **Completed**: **Phase 1 Storage MVP** - Implemented `IStorageKnowledgeService` & `StorageKnowledgeService` using Azure Blob Storage. Ephemeral user transcript state saved to `user-state/{chatId}-last-script.txt`, candidate profiles loaded from `candidate-profile/{chatId}-resume.md`, resolving serverless cold-start data wipes.
- ✅ **Completed**: **Phase 2 Autonomous Morning Briefing** - Added `MorningBriefingTimerFunction` (`[TimerTrigger("0 15 2 * * *")]`) firing at **02:15 UTC (05:15 EET)**. `/morning`, `/briefing`, `/daily` on-demand command routing also available. Scout → Wedge → Drill Sergeant pipeline executes in-process with blob-based caching (`market-intel/`, `wedge-plans/`). Delivers text + native voice notes to Telegram.
- ✅ **Completed**: **Full-Stack Observability Dashboard (v2)** - User-owned Log Analytics Workspace (`law-drillsergeant-7626`) provisioned in `drill-sergeant-rg`. App Insights relinked to `law-drillsergeant-7626`. Infrastructure Diagnostic Settings created for Key Vault (`AzureDiagnostics`), Storage Blobs (`StorageBlobLogs`), Storage Queue (`StorageQueueLogs`). Dashboard upgraded with ASP & Queue health cards, multi-alias log filtering, infra log type badges, and `union isfuzzy=true` KQL query unifying all log sources.
- ✅ **Completed**: **.NET 10 Runtime Alignment** - Azure Function App runtime pinned to `DOTNET-ISOLATED|10`. `WEBSITE_RUN_FROM_PACKAGE=1` added to prevent `wwwroot` DLL file locks during zip deployments. `provision-azure.ps1` updated to provision new instances with `.NET 10` and `WEBSITE_RUN_FROM_PACKAGE=1` by default.
- 💡 **Nice-To-Have Roadmap**: **Telegram Voice Input (Whisper STT Integration)** - Intercepting native voice notes sent to Telegram bot and transcribing audio to text via Azure OpenAI Audio API.
