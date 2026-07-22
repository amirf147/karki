# Drill Sergeant Activity Tracker - Architectural Blueprint

This document provides a deep, single-source-of-truth architectural analysis of the **Drill Sergeant Activity Tracker** system, covering current production components, service boundaries, data flows, and the upcoming **Scout Agent MVP Integration**.

---

## VIEW 1: Structural & Dependency View (Current Production Architecture)

**Goal:** Map physical coupling, service boundaries, cloud resources, and namespace hierarchies.

**Analytical Summary:**
- **Serverless Host (`func-drillsergeant-7626`)**: Built on .NET 10 Isolated Worker on an Azure App Service Plan (`plan-drillsergeant`, F1 Free Tier, Linux container).
  - **Ingestion**: `TelegramWebhookFunction.cs` receives webhooks over HTTP, enqueues base64 JSON payloads to `telegram-messages` queue in `stdrillsergeant7626`, and immediately returns HTTP `200 OK`.
  - **Orchestration**: `AgentWorkerFunction.cs` dequeues messages and delegates execution to `AgentOrchestrator.cs`.
  - **LLM Client**: Azure OpenAI SDK (`ChatClient`) targeting `gpt-4.1-nano` (`drill-sergeant-resource`), authenticated securely via `DefaultAzureCredential` / Key Vault (`kv-drillsergeant-7626`).
  - **Delivery**: `TelegramService.cs` downloads generated `.wav` files via temporary SAS token from `stdrillsergeant7626` blob storage, transcodes `.wav` to `.ogg` OPUS format via an in-container `ffmpeg` subprocess, and dispatches native voice notes to Telegram (`sendVoice`).
- **Cloud MCP TTS Server (`app-drillsergeant-tts-7626`)**: Containerized C# ASP.NET Core minimal API hosted on Azure App Services exposing `POST /mcp/execute` with `X-API-Key` authentication.
  - **Dual TTS Engines**: Delegates to **Google Gemini API** (`gemini-2.5-flash-preview-tts` Sadachbia voice, supporting inline emotional cues like `[shouting]`, `[pause]`) or **Azure Cognitive Services Speech** (`en-US-AvaMultilingualNeural`).

**Diagram:**
```mermaid
graph TD
    User["Telegram App User"] -->|"HTTP POST /telegram/webhook"| Webhook["TelegramWebhookFunction (HTTP Trigger)"]
    Webhook -->|"Enqueue JSON Payload"| Queue["Azure Storage Queue (telegram-messages)"]
    Queue -->|"Queue Trigger Wake-Up"| Worker["AgentWorkerFunction"]
    
    Worker -->|"ProcessUserRequestAsync()"| Orchestrator["AgentOrchestrator"]
    Orchestrator -->|"DefaultAzureCredential"| KeyVault["Azure Key Vault (kv-drillsergeant-7626)"]
    Orchestrator -->|"ChatClient.CompleteChatAsync()"| AzureOpenAI["Azure OpenAI Service (gpt-4.1-nano)"]
    Orchestrator -->|"HTTP POST /mcp/execute (X-API-Key)"| CloudMCP["Cloud MCP Server (app-drillsergeant-tts-7626)"]
    
    CloudMCP -->|"HTTP POST"| GeminiTTS["Google Gemini API (gemini-2.5-flash-preview-tts)"]
    CloudMCP -->|"Speech SDK (TCP)"| AzureTTS["Azure Speech API (en-US-AvaMultilingualNeural)"]
    CloudMCP -->|"Upload .wav"| BlobStorage["Azure Blob Storage (stdrillsergeant7626)"]
    
    Orchestrator -->|"Generate 10-Min SAS Token"| BlobStorage
    Orchestrator -->|"SendAudioMessageAsync(SAS_URL)"| TelegramService["TelegramService (ITelegramService)"]
    TelegramService -->|"Subprocess ffmpeg (.wav to .ogg OPUS)"| FFmpeg["In-Container ffmpeg"]
    TelegramService -->|"HTTP POST /bot{token}/sendVoice"| TelegramAPI["Telegram Bot API"]
    TelegramAPI -->|"Native Voice Note"| User
```

---

## VIEW 2: State & Lifecycle View

**Goal:** Track the behavioral lifecycle of the system's core operational agents and trigger routing.

**Analytical Summary:**
The lifecycle of `AgentWorkerFunction` is event-driven and decoupled from HTTP timeouts. Incoming webhooks yield an immediate `200 OK` after queue submission. The worker function wakes up upon queue ingestion, parses the JSON payload, checks for status commands (`/status`, `hello`) or billing queries (`/costs`), and routes operational requests to `AgentOrchestrator.cs`. During scheduled handoffs or briefing triggers, scout intel payload data is injected prior to LLM synthesis. The generated transcript is passed over MCP to synthesize audio, saved to Blob Storage under a signed SAS URL, transcoded to OGG OPUS via local `ffmpeg`, and dispatched via Telegram before terminating.

**Diagram:**
```mermaid
stateDiagram-v2
    [*] --> WebhookIngestion : "Telegram Webhook Received"
    
    state "Webhook Ingestion" as WebhookIngestion
    state "Queue Processing" as QueueProcessing
    state "Routing & Intercept" as Routing
    state "Error Handling" as ErrorHandling
    
    state "Scheduled Handoff Flow" as ProcessScheduledHandoff {
        [*] --> ScoutIntelFetch : "Trigger Scout MVP (RssScoutService)"
        state "Scout Intel Fetch" as ScoutIntelFetch
        state "Drill Sergeant Phase" as DrillSergeantPhase
        state "Output Merge" as OutputMerge
        
        ScoutIntelFetch --> DrillSergeantPhase : "Inject RAW_MARKET_INTEL into Prompt"
        DrillSergeantPhase --> OutputMerge
    }
    
    state "User Request Flow" as ProcessUserRequest {
        [*] --> StatusCheckIntercept
        state "Status Check / Costs Intercept" as StatusCheckIntercept
        state "User Drill Sergeant Phase" as UserDrillSergeantPhase
        
        StatusCheckIntercept --> UserDrillSergeantPhase : "Standard Prompt"
        StatusCheckIntercept --> FastTextReply : "Matched /status or /costs"
    }
    
    state "TTS Generation (via Cloud MCP)" as TTSGeneration
    state "Blob Storage & SAS Token Signing" as BlobStorageSigning
    state "FFmpeg Edge Transcoding (.wav -> .ogg)" as FFmpegTranscode
    state "Notification Dispatch" as NotificationDispatch
    state "Termination" as Termination

    WebhookIngestion --> QueueProcessing : "Push to telegram-messages Queue"
    QueueProcessing --> Routing : "Dequeue Payload"
    QueueProcessing --> ErrorHandling : "Invalid Payload"

    Routing --> ProcessScheduledHandoff : "TriggerType == scheduled_handoff"
    Routing --> ProcessUserRequest : "TriggerType == user_request"

    ProcessScheduledHandoff --> TTSGeneration : "Combined Transcript"
    UserDrillSergeantPhase --> TTSGeneration : "Drill Sergeant Transcript"

    TTSGeneration --> BlobStorageSigning : "MCP Returns .wav Payload"
    BlobStorageSigning --> FFmpegTranscode : "Download .wav via 10-Min SAS URL"
    FFmpegTranscode --> NotificationDispatch : "Transcoded .ogg Voice Payload"
    
    FastTextReply --> NotificationDispatch : "Immediate Text Reply (Bypasses LLM/TTS)"

    NotificationDispatch --> Termination : "Telegram sendVoice Delivered"
    ErrorHandling --> [*] : "Logged & Discarded"
    Termination --> [*] : "Worker Idle / Await Next Item"
```

---

## VIEW 3: Execution & Sequence View (Hot Path Execution)

**Goal:** Illustrate runtime execution from Telegram message webhook ingestion to native voice note delivery.

**Analytical Summary:**
The sequence involves an asynchronous, two-stage process. Stage 1 catches the inbound message in `TelegramWebhookFunction.cs`, pushes it to `telegram-messages`, and returns HTTP `200 OK` to Telegram within milliseconds. Stage 2 triggers `AgentWorkerFunction.cs` off the queue. The orchestrator prompts Azure OpenAI (`gpt-4.1-nano`), receives the drill sergeant script, posts to the cloud MCP server (`app-drillsergeant-tts-7626`), uploads the `.wav` to private Blob Storage (`stdrillsergeant7626`), generates a transient 10-minute SAS Token URL, and passes it to `TelegramService.cs`. The service downloads the `.wav`, executes `ffmpeg -c:a libopus` to create a `.ogg` file in `/tmp/`, and dispatches it via `api.telegram.org/bot{token}/sendVoice`.

**Diagram:**
```mermaid
sequenceDiagram
    autonumber
    actor User as Telegram User
    participant Webhook as TelegramWebhookFunction
    participant Queue as Storage Queue (telegram-messages)
    participant Worker as AgentWorkerFunction
    participant Orchestrator as AgentOrchestrator
    participant AzureOpenAI as Azure OpenAI (gpt-4.1-nano)
    participant CloudMCP as MCP TTS Server (App Service)
    participant BlobStorage as Azure Blob Storage
    participant TelegramService as TelegramService (ffmpeg)
    participant TelegramAPI as Telegram Bot API
    
    User->>Webhook: HTTP POST /telegram/webhook (chat_id, text)
    Webhook->>Queue: Enqueue Base64 JSON
    Webhook-->>User: HTTP 200 OK (Immediate response)
    
    Queue->>Worker: Trigger on new item
    Worker->>Orchestrator: ProcessUserRequestAsync(text, chatId)
    
    Orchestrator->>AzureOpenAI: ChatClient.CompleteChatAsync(drill_prompt + user_text)
    AzureOpenAI-->>Orchestrator: Return Generated Transcript
    
    Orchestrator->>CloudMCP: POST /mcp/execute (X-API-Key, transcript)
    Note over CloudMCP: Synthesizes Speech via Gemini or Azure Speech SDK
    CloudMCP-->>Orchestrator: Return .wav audio bytes / URI
    
    Orchestrator->>BlobStorage: Upload .wav (PublicAccessType.None)
    BlobStorage-->>Orchestrator: Return Blob Client
    Orchestrator->>Orchestrator: Sign 10-Min SAS Token URL (BlobSasPermissions.Read)
    
    Orchestrator->>TelegramService: SendAudioMessageAsync(transcript, SAS_URL)
    TelegramService->>TelegramService: Download .wav from SAS URL to /tmp/
    TelegramService->>TelegramService: Exec subprocess: ffmpeg -i input.wav -c:a libopus output.ogg
    TelegramService->>TelegramAPI: POST api.telegram.org/bot{token}/sendVoice (output.ogg)
    TelegramAPI-->>User: Deliver Native Voice Note
```

---

## VIEW 4: Proposed Scout Agent MVP Integration (Agent 2 - The Horizon Scanner)

**Goal:** Provide the simplest, minimum viable product (MVP) design for Agent 2 (The Scout) without introducing complex web scrapers, browser automation, or costly third-party API dependencies.

### 💡 MVP Design Strategy: The RSS Market Radar (`RssScoutService`)

Rather than crawling unstructured websites or managing flaky HTML scrapers, the Scout MVP will use a lightweight, zero-dependency C# RSS/Atom feed reader (`RssScoutService` implementing `IScoutService`).

#### 1. Target Data Source
- **Target**: Easily queryable, public RSS feed (e.g. HackerNews RSS feed `https://news.ycombinator.com/rss`, YC Startup Jobs RSS, or Google News search RSS query for local Finnish tech/software job openings: `https://news.google.com/rss/search?q=Finland+software+jobs`).
- **Rationale**: Standardized XML format, fast response times (<200ms), zero API keys required, zero scraping breakdown risks.

#### 2. Component Implementation
- **Class**: `RssScoutService : IScoutService` inside `DrillSergeantFunctions/Services/`.
- **Interface**:
  ```csharp
  public interface IScoutService
  {
      Task<string> FetchLatestIntelAsync(int maxItems = 3);
  }
  ```
- **Execution Flow**:
  1. `RssScoutService` sends a simple `HttpClient` request to the target RSS URL.
  2. Parses top 3–5 `<item>` elements using standard `System.Xml.Linq` (`XDocument`).
  3. Formats an concise `RAW_MARKET_INTEL` text snippet:
     ```text
     [SCOUT INTEL BRIEF]
     - Item 1: "Title" | Link: url
     - Item 2: "Title" | Link: url
     - Item 3: "Title" | Link: url
     ```

#### 3. Integration into Orchestrator
- Registered in `Program.cs` via DI: `builder.Services.AddSingleton<IScoutService, RssScoutService>();`.
- In `AgentOrchestrator.cs` (during morning briefing or scheduled execution):
  ```csharp
  string scoutIntel = await _scoutService.FetchLatestIntelAsync(maxItems: 3);
  string combinedPrompt = $"{drillPrompt}\n\n[MARKET INTEL DATA INGESTED BY SCOUT AGENT]:\n{scoutIntel}";
  ```
- **Infrastructure Impact**: **Zero extra Azure services**, **zero additional cost**, fits directly into the existing Function App binary.

---

### Architectural Evolution Diagram (Post-Scout MVP)

```mermaid
graph TD
    subgraph "Serverless Host: func-drillsergeant-7626"
        Worker["AgentWorkerFunction"] --> Orchestrator["AgentOrchestrator"]
        Orchestrator --> Scout["RssScoutService (IScoutService) [NEW MVP]"]
        Scout -->|"HTTP GET (Public RSS)"| ExternalRSS["External RSS Feed (Job Board / HackerNews / News)"]
        Scout -->>|"Return RAW_MARKET_INTEL"| Orchestrator
        Orchestrator -->|"Merged Prompt (Drill Prompt + Scout Intel)"| AzureOpenAI["Azure OpenAI (gpt-4.1-nano)"]
    end
    
    Orchestrator -->|"Synthesize Audio"| CloudMCP["app-drillsergeant-tts-7626"]
    Orchestrator -->|"Dispatch Native Voice"| Telegram["Telegram Bot API"]
```

---

## ❓ Architectural Status & Resolution Checklist

- ✅ **Resolved**: `csharp-tts-tool` local ngrok tunnel replaced by cloud-hosted Azure App Service (`app-drillsergeant-tts-7626`).
- ✅ **Resolved**: Production `ITelegramService` resolved by `TelegramService.cs` (with FFmpeg transcoding and SAS Token security).
- ✅ **Resolved**: Dynamic `CreateIfNotExistsAsync` storage assertions refactored off hot paths to prevent chatty billing spikes.
- ⏳ **Next Step**: Implement `RssScoutService` MVP in `DrillSergeantFunctions/Services/RssScoutService.cs` and wire into `AgentOrchestrator.cs`.
