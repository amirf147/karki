# Drill Sergeant Activity Tracker - Architectural Blueprint

This document provides a deep, single-source-of-truth architectural analysis of the **Drill Sergeant Activity Tracker** system, covering current production components, 3-Agent Triad interactions, data flows, and the upcoming **Autonomous Multi-Agent Knowledge Store & Event-Driven Handoff Expansion**.

---

## VIEW 1: Structural & Dependency View (Current Production Architecture)

**Goal:** Map physical coupling, service boundaries, cloud resources, and namespace hierarchies.

**Analytical Summary:**
- **Serverless Host (`func-drillsergeant-7626`)**: Built on .NET 10 Isolated Worker on an Azure App Service Plan (`plan-drillsergeant`, F1 Free Tier, Linux container).
  - **Ingestion**: `TelegramWebhookFunction.cs` receives webhooks over HTTP, enqueues base64 JSON payloads to `telegram-messages` queue in `stdrillsergeant7626`, and immediately returns HTTP `200 OK`.
  - **Orchestration & Command Routing**: `AgentWorkerFunction.cs` dequeues messages and delegates to `AgentOrchestrator.cs`. Commands are parsed via robust token matching.
  - **The 3-Agent Triad Services**:
    - **Agent 1 (The Drill Sergeant / Act)**: Generates high-intensity motivational briefs using `drill_prompt.md`.
    - **Agent 2 (The Scout / Sense)**: `RssScoutService.cs` (`IScoutService`) live-fetches and parses RSS market intel feeds.
    - **Agent 3 (The Tactical Wedge Strategist / Plan)**: `TacticalWedgeService.cs` dynamically ingests intel + candidate profile (fetched from blob storage), executing `wedge_prompt.md` to output 4-section Surgical MVP Plans.
  - **Knowledge & Persistence**: `StorageKnowledgeService.cs` (`IStorageKnowledgeService`) uses `BlobServiceClient` to fetch candidate profiles from the `candidate-profile` container and persist agent transcript state to the `user-state` container.
- **Cloud MCP TTS Server (`app-drillsergeant-tts-7626`)**: Containerized C# ASP.NET Core minimal API for generating Text-to-Speech via Google Gemini or Azure Cognitive Services.

**Diagram:**
```mermaid
graph TD
    User["Telegram App User"] -->|"HTTP POST /telegram/webhook"| Webhook["TelegramWebhookFunction (HTTP Trigger)"]
    Webhook -->|"Enqueue Payload"| Queue["Azure Storage Queue (telegram-messages)"]
    Queue -->|"Queue Trigger Wake-Up"| Worker["AgentWorkerFunction"]
    
    Worker -->|"ProcessUserRequestAsync()"| Orchestrator["AgentOrchestrator"]
    Orchestrator -->|"DefaultAzureCredential"| KeyVault["Azure Key Vault"]
    
    subgraph "Knowledge & Persistence"
        Orchestrator -->|"Fetch/Save State"| StorageSvc["StorageKnowledgeService"]
        StorageSvc -->|"BlobServiceClient"| BlobStorage["Azure Blob Storage (user-state, candidate-profile)"]
    end
    
    subgraph "The 3-Agent Triad Services"
        Orchestrator -->|"1. Act"| Agent1["Agent 1: Drill Sergeant"]
        Orchestrator -->|"2. Sense"| Agent2["Agent 2: RssScoutService"]
        Orchestrator -->|"3. Plan"| Agent3["Agent 3: TacticalWedgeService"]
    end
    
    Agent3 -->|"Read Intel"| Agent2
    Agent3 -->|"Read Profile"| StorageSvc
    
    Agent1 -->|"ChatClient"| AzureOpenAI["Azure OpenAI (gpt-4.1-nano)"]
    Agent3 -->|"ChatClient"| AzureOpenAI
    
    Orchestrator -->|"HTTP POST /mcp/execute"| CloudMCP["Cloud MCP Server (TTS)"]
    CloudMCP -->|"Upload .wav"| BlobStorage
    
    Orchestrator -->|"SendAudioMessageAsync(SAS_URL)"| TelegramService["TelegramService"]
    TelegramService -->|"ffmpeg (.wav -> .ogg)"| FFmpeg["In-Container ffmpeg"]
    TelegramService -->|"sendVoice"| TelegramAPI["Telegram Bot API"]
```

---

## VIEW 2: The State & Lifecycle View (User Transcript Memory)

**Goal:** Track the behavioral lifecycle of the system's ephemeral memory, specifically how agent transcripts are preserved across serverless cold starts.

**Analytical Summary:**
- **Initialization**: A user issues a generic message. Agent 1 generates a transcript.
- **State Mutation (Save)**: `AgentOrchestrator` invokes `IStorageKnowledgeService.SaveLastScriptAsync`, uploading the transcript text to Azure Blob Storage under `user-state/{chatId}-last-script.txt`.
- **Idle/Cold Start**: The Azure Function worker spins down (F1 Free tier behavior). All in-memory static variables are wiped.
- **State Recovery (Load)**: The user issues `/speak`. A new worker spins up, dequeues the command, and `IStorageKnowledgeService.GetLastScriptAsync` fetches the transcript from blob storage, seamlessly recovering context.
- **Fallback**: If the blob is missing (e.g., first-time user), it returns a failure message: "No script found in memory."

**Diagram:**
```mermaid
stateDiagram-v2
    [*] --> Idle: Awaiting Webhook
    
    Idle --> GeneratingScript: User sends text
    GeneratingScript --> SavingToBlob: Agent 1 completes prompt
    SavingToBlob --> Idle: Saved to user-state/{chatId}-last-script.txt
    
    Idle --> ColdStartWipe: Serverless timeout (Memory lost)
    ColdStartWipe --> Idle: Worker sleeps
    
    Idle --> FetchingScript: User sends /speak
    FetchingScript --> ScriptFound: Blob exists
    FetchingScript --> ScriptNotFound: Blob missing
    
    ScriptNotFound --> Idle: Return error message
    ScriptFound --> SynthesizingAudio: Call MCP TTS Server
    SynthesizingAudio --> Idle: Audio dispatched to Telegram
```

---

## VIEW 3: The Execution & Sequence View (Wedge Strategy Generation)

**Goal:** Illustrate the runtime execution of the `/wedge` command (The "Happy Path"), detailing the asynchronous boundaries and storage injection.

**Analytical Summary:**
- The request hits the HTTP trigger and is immediately queued and acknowledged (Async boundary).
- The `AgentWorkerFunction` dequeues and routes to `AgentOrchestrator`.
- The orchestrator fetches live RSS intel (Agent 2).
- The orchestrator fetches the candidate profile from blob storage.
- Agent 3 (`TacticalWedgeService`) merges intel, profile, and `wedge_prompt.md` to prompt Azure OpenAI.
- The 4-section Surgical MVP Plan is returned and logged in the billing ledger.

**Diagram:**
```mermaid
sequenceDiagram
    autonumber
    actor User as Telegram User
    participant Webhook as TelegramWebhookFunction
    participant Queue as Storage Queue
    participant Worker as AgentWorkerFunction
    participant Orchestrator as AgentOrchestrator
    participant Storage as StorageKnowledgeService
    participant Scout as RssScoutService (Agent 2)
    participant Wedge as TacticalWedgeService (Agent 3)
    participant AzureOpenAI as Azure OpenAI
    participant Telegram as TelegramService
    
    User->>Webhook: HTTP POST /telegram/webhook ("/wedge")
    Webhook->>Queue: Enqueue Payload
    Webhook-->>User: HTTP 200 OK (Immediate response)
    
    Queue->>Worker: Trigger on new message item
    Worker->>Orchestrator: ProcessUserRequestAsync("/wedge", chatId)
    
    Orchestrator->>Scout: FetchLatestIntelAsync(maxItems: 3)
    Scout-->>Orchestrator: Return RAW_MARKET_INTEL
    
    Orchestrator->>Storage: GetCandidateProfileAsync(chatId)
    Storage->>Storage: Fetch candidate-profile/{chatId}-resume.md
    Storage-->>Orchestrator: Return Candidate Profile Markdown
    
    Orchestrator->>Wedge: GenerateStrategyAsync(rawIntel, candidateProfile)
    Wedge->>AzureOpenAI: CompleteChatAsync(wedge_prompt + profile + intel)
    AzureOpenAI-->>Wedge: Return 4-Section Surgical MVP Plan
    Wedge-->>Orchestrator: Return StrategyText & Tokens
    
    Orchestrator->>Telegram: SendTextMessageAsync(StrategyText + CostReceipt)
    Telegram-->>User: Deliver 🎯 TACTICAL WEDGE STRATEGY
```

---

## ❓ Architectural Status & Roadmap Checklist

- ✅ **Completed**: Serverless Webhook Ingestion with Queue Decoupling (`telegram-messages`).
- ✅ **Completed**: Dual-Engine MCP TTS Server (`app-drillsergeant-tts-7626`) with SAS Security & Edge FFmpeg Transcoding.
- ✅ **Completed**: Unit Economics Ledger & Billing Observatory (`/costs`).
- ✅ **Completed**: Agent 2 (`RssScoutService`) live RSS market intel parser (`/scout`).
- ✅ **Completed**: Agent 3 (`TacticalWedgeService`) Surgical MVP Strategy Planner (`/plan` / `/wedge`).
- ✅ **Completed**: Robust command parsing (`mainCmd` extraction stripping `@botname` suffixes).
- ✅ **Completed**: **Phase 1 Storage MVP** - Azure Blob Storage `StorageKnowledgeService` decoupling user transcript state from ephemeral memory, resolving serverless cold-start bugs. Candidate profiles injected from blob storage.
- ⏳ **Phase 2 Next Milestone**: Add `TimerTrigger` CRON schedules for autonomous midnight scouting and 7:00 AM morning voice note briefings.
