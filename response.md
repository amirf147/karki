Viewed SYSTEM_ARCHITECTURE.md:1-84
Viewed architectural_blueprint.md:1-140
Viewed architectural_blueprint.md:141-226
Edited architectural_blueprint.md
Edited SYSTEM_ARCHITECTURE.md

### 1. How `/plan` / `/wedge` Works Currently

**Yes! The strategy output is generated dynamically using live data from Agent 2 (The Scout).**

When `/plan` or `/wedge` is received in Telegram:
1. `AgentOrchestrator` invokes `_scoutService.FetchLatestIntelAsync(maxItems: 3)`.
2. `RssScoutService` (Agent 2) issues an HTTP GET request to WeWorkRemotely RSS (`https://weworkremotely.com/categories/remote-programming-jobs.rss`), parsing XML via `XDocument` into a `RAW_MARKET_INTEL` text payload.
3. `AgentOrchestrator` passes this live RSS intel along with the candidate profile to `TacticalWedgeService` (Agent 3).
4. `TacticalWedgeService` loads `prompts/wedge_prompt.md` and prompts Azure OpenAI (`gpt-4.1-nano`) to generate the 4-section Surgical MVP Plan (Bottleneck Analysis, Code Blueprint, CTO Pitch, Resume Refactoring Directives).

---

### 2. Updated Architecture Documents

Both architecture documents have been updated in the repository:
- 📄 [SYSTEM_ARCHITECTURE.md](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/SYSTEM_ARCHITECTURE.md)
- 📐 [architectural_blueprint.md](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md)

---

### 3. Current 3-Agent Triad Topology & Data Flow

```mermaid
graph TD
    User["Telegram User"] -->|"HTTP POST /telegram/webhook"| Webhook["TelegramWebhookFunction"]
    Webhook -->|"Enqueue Payload"| Queue["Azure Storage Queue (telegram-messages)"]
    Queue -->|"Queue Trigger"| Worker["AgentWorkerFunction"]
    Worker -->|"ProcessUserRequestAsync()"| Router{"AgentOrchestrator Router"}

    Router -->|"/scout"| Scout["Agent 2: RssScoutService"]
    Scout -->|"Fetch RSS Feed"| RSS["WeWorkRemotely RSS"]
    Scout -->|"LLM 2-Sentence Summary"| AzureOpenAI["Azure OpenAI (gpt-4.1-nano)"]
    AzureOpenAI -->|"Text Reply"| User

    Router -->|"/plan or /wedge"| Wedge["Agent 3: TacticalWedgeService"]
    Wedge -->|"Fetch Live RSS Intel"| Scout
    Wedge -->|"Generate 4-Section Strategy"| AzureOpenAI
    AzureOpenAI -->|"Markdown Plan"| User

    Router -->|"/speak"| MCP["MCP TTS Server (app-drillsergeant-tts-7626)"]
    MCP -->|"Upload .wav + SAS Token"| BlobStorage["Azure Blob Storage"]
    BlobStorage -->|"ffmpeg (.wav -> .ogg OPUS)"| TelegramService["TelegramService"]
    TelegramService -->|"sendVoice"| User

    Router -->|"General Message"| Drill["Agent 1: Drill Sergeant"]
    Drill -->|"Motivation Script"| AzureOpenAI
    AzureOpenAI -->|"Text + /speak prompt"| User
```

---

### 4. Brainstorming Future Expansion: Persistence, Event-Driven Handoff & Scheduling

Currently, the agents communicate **synchronously in-memory** during on-demand Telegram requests. To evolve into a fully autonomous pipeline, we can implement the following architectural layers:

#### A. Persistence & Shared Knowledge Base Options

| Feature | Option 1: Azure Blob & Table Storage (Recommended Phase 1 - $0 Static Cost) | Option 2: Azure Cosmos DB + Vector AI Search (Phase 2 Expansion) |
| :--- | :--- | :--- |
| **Cost Profile** | $0.00 / month (Included in Azure Storage Free Tier) | ~$25–$50 / month static provisioned fee |
| **Containers / Schema** | `market-intel/` (daily RSS snapshots)<br/>`wedge-plans/` (generated strategies)<br/>`candidate-profile/` (resume & skills)<br/>`user-state/` (daily task completion history) | NoSQL JSON Documents + Vector Embeddings (`text-embedding-3-small`) |
| **Use Case** | Fast snapshot storage, daily state handover, historical ledger querying | Semantic search across 10,000+ job postings to match candidate skill embeddings |
| **Verdict** | **Phase 1 Target**: Fits existing serverless infrastructure perfectly without added monthly fees. | **Phase 2 Expansion**: Upgrade when market intel volume exceeds 10,000 items. |

---

#### B. Event-Driven Autonomous Handoff Protocol

Instead of waiting for manual `/scout` or `/wedge` commands, agents hand off work autonomously via background triggers and storage queues:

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

1. **Midnight Scanning (Agent 2 - Scout)**:
   - Azure Function `TimerTrigger` wakes at `0 0 0 * * *` (midnight).
   - Scrapes job/market RSS feeds, saves raw snapshot to `market-intel/YYYY-MM-DD.json` in Knowledge Store, and publishes a `ScoutIntelFoundEvent` to Azure Queue `scout-events`.
2. **Autonomous Planning (Agent 3 - Tactical Wedge Strategist)**:
   - `AgentWorkerFunction` wakes on `ScoutIntelFoundEvent`.
   - Reads candidate profile & raw intel from Knowledge Store, calls Azure OpenAI with `wedge_prompt.md`, saves generated plan to `wedge-plans/YYYY-MM-DD.json`, and emits `WedgePlanReadyEvent`.
3. **Daily Morning Briefing (Agent 1 - Drill Sergeant)**:
   - Azure Function `TimerTrigger` wakes at `0 0 7 * * *` (7:00 AM).
   - Reads latest `WedgePlan` and daily tasks from Knowledge Store, compiles morning audio transcript, calls Cloud MCP TTS Server (`app-drillsergeant-tts-7626`), transcodes via `ffmpeg`, and sends a native voice note to your Telegram.

---

#### C. User Communication Boundaries
- **Single Commander Model (Recommended)**: Drill Sergeant (Agent 1) acts as the primary voice and conversational face to the user. Agents 2 and 3 operate as background intelligence officers feeding data into the Knowledge Store.
- **On-Demand Inspection**: Diagnostic slash commands (`/scout`, `/wedge`, `/costs`, `/status`) remain available whenever you want to inspect raw intel or generate custom plans on demand.