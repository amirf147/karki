# 📚 Drill Sergeant Activity Tracker - Master System Wiki

Welcome to the **Drill Sergeant Activity Tracker Master Wiki**. This document is designed to take any developer, architect, or manager from **zero knowledge to complete, intricate mastery** of the system. 

It is structured progressively: starting with simple mental models and high-level concepts, then diving deep into component architecture, class implementations, cloud infrastructure, audio transcoding, state persistence, unit economics, and operational runbooks.

---

## 🎯 Table of Contents

1. [Part 1: The 10,000-Foot View (Mental Model & Concept)](#part-1-the-10000-foot-view-mental-model--concept)
2. [Part 2: Cloud Infrastructure & Serverless Topology](#part-2-cloud-infrastructure--serverless-topology)
3. [Part 3: Decoupled Webhook Ingestion & Queue Architecture](#part-3-decoupled-webhook-ingestion--queue-architecture)
4. [Part 4: Deep Dive into Component Architecture & C# Services](#part-4-deep-dive-into-component-architecture--c-services)
   - [4.1 The Core Command Router (`AgentOrchestrator.cs`)](#41-the-core-command-router-agentorchestratorcs)
   - [4.2 Agent 1: The Drill Sergeant (Act)](#42-agent-1-the-drill-sergeant-act)
   - [4.3 Agent 2: The Scout (Sense)](#43-agent-2-the-scout-sense)
   - [4.4 Agent 3: The Tactical Wedge Strategist (Plan)](#44-agent-3-the-tactical-wedge-strategist-plan)
   - [4.5 Persistence & Knowledge Layer (`StorageKnowledgeService.cs`)](#45-persistence--knowledge-layer-storageknowledgeservicecs)
   - [4.6 Cloud MCP Text-to-Speech Engine (`app-drillsergeant-tts-7626`)](#46-cloud-mcp-text-to-speech-engine-app-drillsergeant-tts-7626)
   - [4.7 Unit Economics & Billing Engine (`BillingService.cs`)](#47-unit-economics--billing-engine-billingservicecs)
5. [Part 5: Complete Visual Life-Cycles & Sequence Diagrams](#part-5-complete-visual-life-cycles--sequence-diagrams)
6. [Part 6: Developer & Operator Manual (How to Build, Deploy & Extend)](#part-6-developer--operator-manual-how-to-build-deploy--extend)

---

## Part 1: The 10,000-Foot View (Mental Model & Concept)

### What is the Drill Sergeant Activity Tracker?
The **Drill Sergeant Activity Tracker** is an autonomous multi-agent assistant operating over Telegram. Designed as a high-performance .NET 10 Isolated Worker application deployed on Azure serverless infrastructure, it serves two main purposes:

1. **Daily High-Intensity Accountability (Agent 1)**: Acting as an intense, military-style Drill Sergeant, it delivers motivational audio briefs, tracking your daily goals and enforcing discipline.
2. **Autonomous Career Placement Engine (Agent 2 & 3)**: It autonomously scrapes remote technical job markets (Sense), analyzes hiring pain points, matches them against your candidate profile, and formulates 3-part CTO-level "Proof of Work" execution strategies (Plan).

### The 3-Agent Triad Concept
The system is built on a **3-Agent Triad** design pattern:

```mermaid
graph LR
    subgraph "The 3-Agent Triad"
        Agent2["Agent 2: The Scout<br/>(Sense / Market Intel)"] -->|"Raw Intel"| Agent3["Agent 3: Tactical Wedge<br/>(Plan / CTO Blueprint)"]
        Agent3 -->|"Strategy Plan"| Agent1["Agent 1: Drill Sergeant<br/>(Act / Vocal Briefing)"]
    end
    Agent1 -->|"Native Voice Note"| TelegramUser["Telegram User"]
```

- **Agent 1 (Act - Drill Sergeant)**: The front-facing vocal commander. Interacts directly with the user via Telegram text and native voice notes.
- **Agent 2 (Sense - RSS Scout)**: Scrapes external technical job feeds (e.g. WeWorkRemotely RSS), extracting market pain points.
- **Agent 3 (Plan - Tactical Wedge Strategist)**: Merges market intel with the candidate's resume/profile to generate high-impact technical "Proof of Work" proposals.

### Key Conceptual Guiding Principles
- **Zero Static Hosting Cost**: Engineered strictly within Azure Free SKUs (F1 App Service Plan, Storage Free Tier, Cognitive Free Tier).
- **Asynchronous Decoupling**: HTTP Webhooks drop messages into storage queues and return HTTP `200 OK` in <50ms. Work is processed in the background.
- **Serverless Cold-Start Resilience**: All user state and candidate profiles are stored in Azure Blob Storage—never in volatile compute memory.

---

## Part 2: Cloud Infrastructure & Serverless Topology

The production host runs in **Azure Sweden Central** inside resource group `drill-sergeant-rg`.

```mermaid
graph TD
    User["Telegram Mobile App"] -->|"1. HTTP Webhook POST /telegram/webhook"| Webhook["func-drillsergeant-7626<br/>(TelegramWebhookFunction)"]
    Timer["MorningBriefingTimerFunction<br/>(0 15 2 * * * UTC / 05:15 EET)"] -->|"Direct call (bypasses queue)"| Orchestrator
    Webhook -->|"2. Enqueue Base64 JSON"| Queue["Azure Storage Queue<br/>(telegram-messages)"]
    Webhook -->|"LogTransactionAsync()"| BillingSvc["BillingService"]
    Queue -->|"3. QueueTrigger Wakeup"| Worker["AgentWorkerFunction"]
    Worker -->|"4. ProcessUserRequestAsync()"| Orchestrator["AgentOrchestrator"]
    Orchestrator -->|"LogTransactionAsync()"| BillingSvc
    BillingSvc -->|"Append LedgerTransaction"| BlobStorage
    
    Orchestrator -->|"Fetch Profile, Intel, Plans, Scripts"| BlobStorage["stdrillsergeant7626<br/>(Azure Blob Storage)<br/>• user-state/<br/>• candidate-profile/<br/>• market-intel/<br/>• wedge-plans/<br/>• audio-briefs/<br/>• billing-ledger/"]
    Orchestrator -->|"DefaultAzureCredential (OpenAI scope)"| AzureEntra["Azure Entra ID (Azure AD)"]
    Orchestrator -->|"CompleteChatAsync()"| AzureOpenAI["drill-sergeant-resource<br/>(Azure OpenAI: gpt-4.1-nano)"]
    
    Orchestrator -->|"5. POST /mcp/execute (X-API-Key)"| CloudMCP["app-drillsergeant-tts-7626<br/>(Cloud MCP Server)"]
    CloudMCP -->|"Sadachbia Voice"| GeminiTTS["Google Gemini API"]
    CloudMCP -->|"AvaMultilingual (Fallback)"| AzureTTS["Azure Cognitive Speech"]
    CloudMCP -->|"Save Audio Blob"| BlobStorage
    
    Orchestrator -->|"6. Generate SAS Token"| BlobStorage
    Orchestrator -->|"7. Download & ffmpeg (.wav -> .ogg)"| TelegramSvc["TelegramService"]
    TelegramSvc -->|"8. sendVoice"| User
    
    subgraph "Observability & Local Dashboard Layer"
        Orchestrator -->|"Telemetry Traces"| AppInsights["appi-drillsergeant-7626<br/>(Application Insights)"]
        CloudMCP -->|"Telemetry Traces"| AppInsights
        AppInsights -->|"Backed by"| LAW["law-drillsergeant-7626<br/>(Log Analytics Workspace)"]
        KVDiag["kv-to-law-audit"] -->|"AzureDiagnostics"| LAW
        BlobDiag["st-blob-to-law"] -->|"StorageBlobLogs"| LAW
        QueueDiag["st-queue-to-law"] -->|"StorageQueueLogs"| LAW
        Dashboard["Local Dashboard<br/>(dashboard_server.py)"] -->|"union isfuzzy=true KQL"| AppInsights
        Dashboard -->|"Read ledger.json"| BlobStorage
        Dashboard -->|"az appservice plan show / storage queue show"| AzureRBAC["Azure Resource Manager"]
    end
```

### Complete Azure Resource Manifest

| Resource Name | Azure Type | SKU / Tier | Function & Role | Cost Dynamics |
| :--- | :--- | :--- | :--- | :--- |
| **`plan-drillsergeant`** | App Service Plan | `B1` (Basic) / `F1` (Free) | Hosts Function App & Web App on Linux containers (B1 during dev/demos with AlwaysOn, F1 for daily cron). | **~$0.018 / hr** (~$13.00/mo) |
| **`func-drillsergeant-7626`** | Azure Function App | Dedicated (B1/F1) | Core .NET 10 serverless host (`dotnet-isolated`). Deployed via `WEBSITE_RUN_FROM_PACKAGE=1`. Runtime pinned to `DOTNET-ISOLATED\|10`. | **App Service Plan** |
| **`app-drillsergeant-tts-7626`** | Azure Web App | Dedicated (B1/F1) | Cloud MCP Text-to-Speech Server API. | **App Service Plan** |
| **`stdrillsergeant7626`** | Storage Account | Standard LRS | Manages `telegram-messages` Queue & 6 Blob containers (`user-state`, `candidate-profile`, `market-intel`, `wedge-plans`, `audio-briefs`, `billing-ledger`). | **Consumption-based** (~$0.01/mo) |
| **`kv-drillsergeant-7626`** | Key Vault | Standard | Cryptographic secret storage accessed via App Settings Key Vault references. | **Micro-transactional** |
| **`drill-sergeant-resource`** | Azure AI Services | `S0` (Standard) | Azure OpenAI hosting deployment `gpt-4.1-nano`. | **$0.00000015 / in token, $0.00000060 / out token** |
| **`drill-sergeant-speech`** | Speech Services | `F0` (Free) | Azure Cognitive Services Speech synthesis (500k chars/mo). | **€0.00 / month** |
| **`law-drillsergeant-7626`** | Log Analytics Workspace | Pay-per-GB | Receives app traces + infra diagnostic logs (Key Vault AuditEvents, StorageBlobLogs, StorageQueueLogs). | **Free Tier (5 GB/mo)** |

---

## Part 3: Decoupled Webhook Ingestion & Queue Architecture

### Why We Use Queue Decoupling
Telegram enforces a strict webhook response timeout (approx. 5 seconds). If a webhook endpoint takes longer to respond, Telegram retries the delivery, causing duplicate execution loops. Because LLM processing and TTS audio synthesis can take 3–8 seconds, calling LLM logic directly inside the webhook HTTP thread causes timeouts and duplicate execution.

Additionally, under the Azure F1 Free Tier, when the system has been idle, an incoming HTTP request triggers a **Compute Cold Start**, which adds 2–4 seconds of initial container startup delay.

### The Solution (`TelegramWebhookFunction` + `AgentWorkerFunction`)

1. **Fast Webhook Ingestion (`TelegramWebhookFunction.cs`)**:
   - Receives HTTP POST from Telegram at `/telegram/webhook`.
   - Parses the JSON payload, extracts `ChatId` and `Text`.
   - Serializes `{ ChatId, Text }`, converts the string to **Base64** (required by Azure Functions QueueTrigger default decoding behavior), and enqueues it to `telegram-messages` queue in `stdrillsergeant7626`.
   - **Immediately returns HTTP `200 OK`** in under 50 milliseconds.

2. **Asynchronous Worker (`AgentWorkerFunction.cs`)**:
   - Awakened automatically by Azure Functions runtime on `[QueueTrigger("telegram-messages")]`.
   - Decodes the Base64 JSON item.
   - Delegates execution to `AgentOrchestrator.ProcessUserRequestAsync(text, chatId)`.
   - If an exception occurs, the error is logged and rethrown so Azure Storage Queue can re-try or dead-letter the failed payload.

---

## Part 4: Deep Dive into Component Architecture & C# Services

### 4.1 The Core Command Router (`AgentOrchestrator.cs`)

`AgentOrchestrator.cs` is the central brain of the host. It parses incoming command text, dispatches requests to specialized agent services, handles token receipts, and orchestrates TTS voice generation.

#### Command Token Extraction
To ensure compatibility with Telegram group bots (where commands often arrive as `/wedge@DrillSergeantBot`), the router uses robust token parsing:
```csharp
string[] tokens = userMessage?.Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
string commandToken = tokens.FirstOrDefault(t => t.StartsWith("/")) ?? tokens.FirstOrDefault() ?? "";
string mainCmd = commandToken.Split('@')[0].ToLower(); // Strips @BotName suffix
```

#### Router Command Matrix

| Command Input | Target Service / Handler | Execution Details | Output Delivered |
| :--- | :--- | :--- | :--- |
| `/scout` or `scout` | `RssScoutService` (Agent 2) | Scrapes 3 RSS items -> OpenAI summarizes into 2 sentences -> Logs token costs. | Markdown summary + raw RSS job listings + cost receipt. |
| `/plan`, `/wedge`, `wedge` | `TacticalWedgeService` (Agent 3) + `StorageKnowledgeService` | Scrapes RSS intel -> Reads `candidate-profile/{chatId}-resume.md` -> Prompts OpenAI using `wedge_prompt.md`. | 3-Part Surgical MVP Strategy + Target Profile + cost receipt. |
| `/morning`, `/briefing`, `/daily` | `AgentOrchestrator.ExecuteMorningBriefingAsync` | Checks `wedge-plans/` blob cache. If missed: runs Scout -> Wedge -> Drill -> TTS -> Voice note delivery. | Morning audio brief + text summary + cost receipt. |
| `/speak`, `/audio`, `/generate`, `/play` | `StorageKnowledgeService` + Cloud MCP TTS Server | Fetches last transcript from `user-state/{chatId}-last-script.txt` -> Calls MCP server (Gemini → Azure fallback) -> Signs blob SAS -> Transcodes `.wav` to `.ogg` via `ffmpeg`. | Native Telegram Voice Note (`sendVoice`) + pipeline logs. |
| `/costs`, `/billing`, `/cost` | `BillingService` | Intercepts request -> Bypasses LLM/TTS -> Reads `billing-ledger/ledger.json` summary. | Real-time 24-hour and total cost breakdown. |
| `/costs_24h`, `/costs_30d`, `/costs_lifetime` | `BillingService` | Intercepts request -> Returns specific window cost breakdown. | Granular period cost breakdown. |
| `/start`, `/help`, `/status`, `hello`, `hi` | Direct Health Response | Bypasses LLM/TTS -> Checks active deployment configurations. | System deployment metadata, active models & chat ID. |
| *General Text* | Agent 1 (Drill Sergeant) | Prompts OpenAI using `drill_prompt.md` -> Saves transcript to `user-state/{chatId}-last-script.txt` via `StorageKnowledgeService`. | Motivational script text + cost receipt + prompt to reply `/speak`. |

---

### 4.2 Agent 1: The Drill Sergeant (Act)

- **Source Code**: Built directly into `AgentOrchestrator.cs` and `prompts/drill_prompt.md`.
- **System Prompt (`drill_prompt.md`)**: Instructs Azure OpenAI to adopt a high-intensity, demanding, military drill sergeant persona. It demands accountability for daily tasks and rejects excuses.
- **Function Tools Defined**:
  - `Gemini-TTS-Engine`: Instructs the agent how to structure voice payloads for Google Gemini's Sadachbia model with inline style notes (e.g. `[shouting]`, `[pause]`).
  - `Azure-TTS-Engine`: Instructs the agent how to format payloads for Azure Speech Services (`en-US-AvaMultilingualNeural`).

---

### 4.3 Agent 2: The Scout (Sense)

- **Source Code**: `DrillSergeantFunctions/Services/RssScoutService.cs` (`IScoutService`).
- **Target Feed**: `https://weworkremotely.com/categories/remote-programming-jobs.rss`.
- **Implementation**:
  - Uses native C# `HttpClient` and `System.Xml.Linq.XDocument` to parse XML RSS structures safely.
  - Extracts the top N listings (title, link, publication date, description).
  - Cleans HTML tags out of descriptions using Regex (`<.*?>`).
  - Returns structured `RAW_MARKET_INTEL` text to the orchestrator.

---

### 4.4 Agent 3: The Tactical Wedge Strategist (Plan)

- **Source Code**: `DrillSergeantFunctions/Services/TacticalWedgeService.cs` (`IWedgeStrategistService`) & `prompts/wedge_prompt.md`.
- **System Prompt (`wedge_prompt.md`) Mandate**:
  - Role: Elite CTO and Systems Architect matching a Candidate Profile against live Market Intel.
  - Prohibition: **STRICTLY PROHIBITED** from generating generic cover letters, basic Python scripts, or boilerplate text.
- **Required Output Blueprint (3-Part Strategy)**:
  1. 🎯 **The Tactical Gap**: 1-2 sentences pinpointing the exact architectural pain point in the target job postings.
  2. 🛠️ **Proof of Work Blueprint**: A 3-step technical execution plan tailored to a Senior C# / Azure Serverless Engineer (e.g. Azure Functions, Event Grid, Table/Blob Storage, Agentic AI).
  3. 💬 **CTO Pitch Angle**: 2 punchy, authoritative sentences the candidate can send directly to engineering leadership.

---

### 4.5 Persistence & Knowledge Layer (`StorageKnowledgeService.cs`)

#### The Problem Solved (Cold Starts)
In serverless hosts (Azure Functions Free Tier), when compute idling occurs, static in-memory fields (like `private static string _lastGeneratedScript`) are wiped out. Calling `/speak` after an idle period used to cause `"No script found in memory"` errors.

#### The Solution Architecture
`StorageKnowledgeService` wraps `Azure.Storage.Blobs.BlobServiceClient` to provide persistent state across compute cold starts.

```csharp
public interface IStorageKnowledgeService
{
    Task SaveLastScriptAsync(long chatId, string script);
    Task<string?> GetLastScriptAsync(long chatId);
    Task<string> GetCandidateProfileAsync(long chatId);
    Task SaveMarketIntelAsync(string dateKey, string intel);
    Task<string?> GetMarketIntelAsync(string dateKey);
    Task SaveWedgePlanAsync(string dateKey, string plan);
    Task<string?> GetWedgePlanAsync(string dateKey);
    Task CleanupOldBlobsAsync(int retentionDays = 30);
}
```

#### Container & Data Schema Map

```mermaid
graph TD
    subgraph "stdrillsergeant7626 (Azure Storage Account)"
        UserState["user-state Container<br/>• {chatId}-last-script.txt"]
        CandidateProfile["candidate-profile Container<br/>• {chatId}-resume.md"]
        MarketIntel["market-intel Container<br/>• {dateKey}.json"]
        WedgePlans["wedge-plans Container<br/>• {dateKey}.json"]
        AudioBriefs["audio-briefs Container<br/>• {guid}.wav"]
        BillingLedger["billing-ledger Container<br/>• ledger.json"]
    end
```
- **`user-state`**: Stores `{chatId}-last-script.txt`. When Agent 1 generates a script, it is written here asynchronously. When `/speak` is called, it is fetched from here.
- **`candidate-profile`**: Stores `{chatId}-resume.md`. Agent 3 fetches this file to inject candidate experience into the Wedge strategy. If missing, it safely falls back to `MockCandidateProfile`.
- **`audio-briefs`**: Holds raw `.wav` files generated by the MCP TTS server.
- **`billing-ledger`**: Stores immutable transaction history in `ledger.json`.

---

### 4.6 Cloud MCP Text-to-Speech Engine (`app-drillsergeant-tts-7626`)

The TTS infrastructure is deployed as an independent containerized C# ASP.NET Core Minimal API hosted on Azure App Services (`app-drillsergeant-tts-7626`).

#### MCP Execution Protocol (`POST /mcp/execute`)
The orchestrator communicates with the MCP server using Model Context Protocol JSON over HTTPS:
```json
{
  "name": "Gemini-TTS-Engine",
  "arguments": {
    "transcript": "Wedge! Focus on execution!",
    "styleNote": "Aggressive pacing, demanding tone."
  }
}
```
Authentication is enforced via an `X-API-Key` header verified against Azure Key Vault.

#### Security & SAS Tokens (`SignBlobUrlIfPrivate`)
Because storage containers explicitly reject anonymous public access (`PublicAccessType.None`), the orchestrator generates short-lived **Shared Access Signature (SAS)** tokens for Telegram:
```csharp
var sasBuilder = new BlobSasBuilder
{
    BlobContainerName = containerName,
    BlobName = blobName,
    Resource = "b",
    StartsOn = DateTimeOffset.UtcNow.AddMinutes(-2),
    ExpiresOn = DateTimeOffset.UtcNow.AddMinutes(10)
};
sasBuilder.SetPermissions(BlobSasPermissions.Read);
```

#### Edge Audio Transcoding (`ffmpeg`)
Telegram's `sendVoice` API strictly requires **OGG OPUS** format. Standard `.wav` files will fail or render as raw downloadable attachments. 
- The Function App Docker container includes pre-installed `ffmpeg` binaries.
- `TelegramService.cs` downloads the generated `.wav` via the SAS URL, executes an `ffmpeg` subprocess to transcode `.wav` to `.ogg` OPUS format, and posts the byte stream to Telegram's `sendVoice` endpoint.

---

### 4.7 Unit Economics & Billing Engine (`BillingService.cs`)

`BillingService.cs` implements a **Hybrid Billing Model** that calculates and tracks both event-driven transactional micro-costs and fixed baseline infrastructure fees (like Azure Container Registry):

$$\text{Total Cost} = \text{Cost}_{\text{ACR (Fixed Baseline)}} + \text{Cost}_{\text{LLM}} + \text{Cost}_{\text{Queue}} + \text{Cost}_{\text{BlobUpload}} + \text{Cost}_{\text{BlobRead}} + \text{Cost}_{\text{KeyVault}} + \text{Cost}_{\text{TTS}}$$

#### Why Baseline Costs (ACR) Were Initially Omitted & How We Solved It
Event-driven loggers only trigger when a user sends a message. Because **Azure Container Registry (ACR Basic SKU: `crdrillsergeant7626`)** incurs a fixed daily recurring fee of ~$0.167/day ($5.00/month) at the subscription level regardless of incoming webhooks, an event-only ledger omitted it. `BillingService.cs` was upgraded to compute elapsed days and automatically inject the ACR Basic SKU daily rate into `/costs` reports.

#### Granular Pricing Dimensions

| Dimension | SKU / Resource Target | Rate Unit Cost | Type |
| :--- | :--- | :--- | :--- |
| **Azure Container Registry** | `crdrillsergeant7626` (Basic SKU) | **$0.167000 / day** (~$5.00/month) | Fixed Baseline |
| **Azure OpenAI Input** | `gpt-4.1-nano` | $0.00000015 per token | Transactional |
| **Azure OpenAI Output** | `gpt-4.1-nano` | $0.00000060 per token | Transactional |
| **Azure Queue Operations** | `telegram-messages` | $0.00000004 per op (Enqueue/Dequeue) | Transactional |
| **Azure Blob Upload** | `audio-briefs`, `user-state` | $0.000005 per upload op | Transactional |
| **Azure Blob SAS Read** | `audio-briefs`, `user-state` | $0.0000004 per read op | Transactional |
| **Azure Key Vault Ops** | `kv-drillsergeant-7626` | $0.0000003 per operation | Transactional |
| **Azure Speech Synthesis** | Azure Cognitive Speech (`F0`) | $0.000016 per character (tracked against 500k free/mo) | Transactional |
| **Gemini TTS Synthesis** | Google Gemini API | $0.00000000 (Free Developer Tier) | Free Tier |
| **Telegram Compute** | Function App (`B1`) | $0.00000000 (Included in App Service Plan allocation — receipts show `B1 Basic tier allocated`) | B1 Basic Tier |

Sending `/costs` directly invokes `_billingService.GetCostSummaryAsync()`, reading `billing-ledger/ledger.json` and combining fixed infrastructure baseline fees with transactional micro-costs to return real-time 24-hour and total cumulative statistics to Telegram.

---

## Part 5: Complete Visual Life-Cycles & Sequence Diagrams

### 1. Full Message & Tactical Wedge Execution Sequence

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
    
    User->>Webhook: HTTP POST /telegram/webhook ("/wedge")
    Webhook->>Queue: Enqueue Base64 JSON Payload
    Webhook-->>User: HTTP 200 OK (Immediate response <50ms)
    
    Queue->>Worker: Trigger on new message item
    Worker->>Orchestrator: ProcessUserRequestAsync("/wedge", chatId)
    
    Note over Orchestrator: Command Router: mainCmd == "/wedge"
    Orchestrator->>Scout: FetchLatestIntelAsync(maxItems: 3)
    Scout->>Scout: HTTP GET RSS Feed & Parse XDocument
    Scout-->>Orchestrator: Return RAW_MARKET_INTEL
    
    Orchestrator->>Storage: GetCandidateProfileAsync(chatId)
    Storage->>Storage: Read candidate-profile/{chatId}-resume.md
    Storage-->>Orchestrator: Return Candidate Profile Text
    
    Note over Orchestrator: Fallback: if missing, use MockCandidateProfile

    Orchestrator->>Wedge: GenerateStrategyAsync(rawIntel, candidateProfile)
    Note over Wedge: Loads prompts/wedge_prompt.md
    Wedge->>AzureOpenAI: CompleteChatAsync(wedge_prompt + profile + intel)
    AzureOpenAI-->>Wedge: Return 3-Part Surgical MVP Plan
    Wedge-->>Orchestrator: Return (StrategyText, InputTokens, OutputTokens)
    
    Orchestrator->>Telegram: SendTextMessageAsync(chatId, StrategyText + CostReceipt)
    Telegram-->>User: Deliver 🎯 TACTICAL WEDGE STRATEGY
```

---

### 2. Ephemeral Memory State Machine & Cold Start Recovery

```mermaid
stateDiagram-v2
    [*] --> Idle: Awaiting Telegram Webhook or Timer
    
    Idle --> GeneratingScript: User sends general text message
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

    Idle --> ColdStartWipe: Serverless idle timeout (Worker suspended)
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

## Part 6: Developer & Operator Manual (How to Build, Deploy & Extend)

### 6.1 Local Development & Prerequisites
- **SDKs Required**: .NET 10 SDK, Azure Functions Core Tools v4, Azure CLI (`az`), PowerShell 7+.
- **Local Settings Setup**:
  Create `DrillSergeantFunctions/local.settings.json`:
  ```json
  {
    "IsEncrypted": false,
    "Values": {
      "AzureWebJobsStorage": "UseDevelopmentStorage=true",
      "FUNCTIONS_WORKER_RUNTIME": "dotnet-isolated",
      "AZURE_OPENAI_ENDPOINT": "https://drill-sergeant-resource.openai.azure.com/",
      "AZURE_OPENAI_DEPLOYMENT": "gpt-4.1-nano",
      "MCP_URL": "https://app-drillsergeant-tts-7626.azurewebsites.net/mcp/execute",
      "MCP_API_KEY": "YOUR_MCP_KEY",
      "TELEGRAM_BOT_TOKEN": "YOUR_TELEGRAM_TOKEN"
    }
  }
  ```

### 6.2 Compilation & Local Execution
```powershell
# Navigate to the Function project directory
cd DrillSergeantFunctions

# Restore dependencies and compile
dotnet build

# Start local Azure Function host
func start
```

---

### 6.3 Deploying to Azure Cloud (`deploy.ps1`)
To compile, package, and deploy the Function App to Azure, execute `deploy.ps1` from the project root:

```powershell
.\deploy.ps1
```

#### What `deploy.ps1` Does:
1. Cleans old `publish` and `publish.zip` artifacts.
2. Compiles `DrillSergeantFunctions` in Release mode (`dotnet publish -c Release`).
3. Compresses the publish directory into `publish.zip`, preserving forward-slash relative paths for Linux hosts (ensuring prompt files in `prompts/` are preserved).
4. Deploys `publish.zip` directly to Azure Function App `func-drillsergeant-7626` using Azure CLI:
   ```powershell
   az functionapp deployment source config-zip --resource-group drill-sergeant-rg --name func-drillsergeant-7626 --src publish.zip
   ```

---

### 6.4 Operational Management Script (`manage-services.ps1`)
To inspect or control cloud computing resources and manage student account budgets, use `manage-services.ps1`:

- **Check Status of All Cloud Resources**:
  ```powershell
  .\manage-services.ps1 status
  ```
- **Start Active Azure Services**:
  ```powershell
  .\manage-services.ps1 start
  ```
- **Stop All Azure Services (Prevent Charges)**:
  ```powershell
  .\manage-services.ps1 stop
  ```

---

### 6.5 How to Extend the Codebase

#### Scenario A: Adding a New Telegram Command (e.g. `/summary`)
1. Open `DrillSergeantFunctions/AgentOrchestrator.cs`.
2. Locate the command router block inside `ProcessUserRequestAsync`.
3. Add a new conditional handler for `/summary`:
   ```csharp
   if (mainCmd == "/summary")
   {
       // 1. Fetch data or call service
       // 2. Call OpenAI or format text
       // 3. Log transaction cost via _billingService
       // 4. Send response via _telegramService.SendTextMessageAsync(chatId, response);
       return;
   }
   ```

#### Scenario B: Adding a New Agent (e.g. Agent 4: Resume Enhancer)
1. Define the service interface in `DrillSergeantFunctions/Services/IResumeEnhancerService.cs`.
2. Implement the class in `DrillSergeantFunctions/Services/ResumeEnhancerService.cs`.
3. Register the service as a Singleton in `DrillSergeantFunctions/Program.cs`:
   ```csharp
   builder.Services.AddSingleton<IResumeEnhancerService, ResumeEnhancerService>();
   ```
4. Inject `IResumeEnhancerService` into `AgentOrchestrator.cs` constructor and invoke it within your target command handler.

#### Scenario C: Modifying System Prompts
1. To modify Agent 1's tone, edit `DrillSergeantFunctions/prompts/drill_prompt.md`.
2. To modify Agent 3's strategy template, edit `DrillSergeantFunctions/prompts/wedge_prompt.md`.
3. Re-deploy via `.\deploy.ps1`. The zip packager will automatically include the updated markdown prompts.

---

## 🏁 Summary Checklist & Future Feature Roadmap

- ✅ **Ingestion**: Decoupled HTTP Webhooks push Base64 payloads to Storage Queues for fast `200 OK` returns.
- ✅ **Execution**: Queue Trigger invokes `AgentOrchestrator` to route commands to Agent 1, 2, or 3.
- ✅ **Persistence**: `StorageKnowledgeService` reads/writes state to `user-state`, `candidate-profile`, `market-intel`, and `wedge-plans` blob containers, eliminating serverless cold-start data wipes.
- ✅ **Voice Pipeline**: MCP TTS Server synthesizes audio -> Private SAS tokens secure access -> Docker container `ffmpeg` transcodes `.wav` to native Telegram `.ogg` OPUS notes.
- ✅ **Economics**: `BillingService` tracks real-time micro-costs and fixed ACR baseline fees to `billing-ledger/ledger.json`, accessible anytime via `/costs`.
- ✅ **Autonomous Morning Briefing**: `MorningBriefingTimerFunction` (`[TimerTrigger("0 15 2 * * *")]`) automatically executes the Scout -> Wedge -> Drill Sergeant Briefing pipeline every morning at 02:15 UTC (05:15 EET), delivering text + native voice notes to Telegram. On-demand `/morning` command available anytime.
- ✅ **Full-Stack Observability Dashboard (v2)**: User-owned Log Analytics Workspace (`law-drillsergeant-7626`) provisioned in `drill-sergeant-rg`. App Insights relinked to `law-drillsergeant-7626`. Infrastructure Diagnostic Settings created for Key Vault (`AzureDiagnostics`), Storage Blobs (`StorageBlobLogs`), Storage Queue (`StorageQueueLogs`). Dashboard upgraded with ASP & Queue health cards, multi-alias log filtering, infra log type badges, and `union isfuzzy=true` KQL query unifying all log sources.
- ✅ **.NET 10 Runtime Alignment**: Azure Function App runtime pinned to `DOTNET-ISOLATED|10`. `WEBSITE_RUN_FROM_PACKAGE=1` added to prevent `wwwroot` DLL file locks during zip deployments. `provision-azure.ps1` updated to provision new instances with `.NET 10` and `WEBSITE_RUN_FROM_PACKAGE=1` by default.

### 🌟 Future Nice-To-Have Features Roadmap
1. **Telegram Voice Input (Speech-to-Text / Whisper Integration)**:
   - **Concept**: Allow users to send native Telegram voice messages to the bot instead of typing text.
   - **Architecture**: `TelegramWebhookFunction` detects `voice` payloads -> downloads `.ogg` file -> delegates to Azure OpenAI Audio / Whisper API (`POST /v1/audio/transcriptions`) -> converts speech to text -> routes decoded text to `AgentOrchestrator`.
2. **Cosmos DB Vector Embeddings (Phase 3 Market Intel Search)**:
   - Upgrade from Blob snapshots to Cosmos DB + Azure AI Search when market intel volume exceeds 10,000 listings.
