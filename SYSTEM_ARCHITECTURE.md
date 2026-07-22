# System Architecture: Tactical Agentic Activity Tracker

This document details the end-to-end telemetry and execution flow of the Tactical Agentic Activity Tracker, a modern .NET 10 Isolated Worker multi-agent system built for high-impact edge synthesis and autonomous operation.

---

## 1. Component Topology

The system relies on a strictly decoupled cloud infrastructure pattern, ensuring asynchronous resilience and minimal latency.

### The Serverless Host
* **`func-drillsergeant-7626`**: The core orchestrator. A .NET 10 Isolated Worker Azure Function App running on a Linux F1 Free plan. It handles webhook ingestion, queue processing, LLM orchestration (`AgentOrchestrator`), and native Telegram media dispatch.

### The Compute Tool
* **`app-drillsergeant-tts-7626`**: The containerized Azure App Service hosting the C# Model Context Protocol (MCP) Server. It wraps both Azure Cognitive Services and Gemini 2.5 Flash TTS capabilities, exposing a secure HTTP POST endpoint (`/mcp/execute`) for the serverless host to invoke.

### The Persistence Layer
* **`stdrillsergeant7626`**: The central Azure Storage Account managing asynchronous workload queues (`telegram-messages`) and providing blob containers for securely passing transient voice payloads.

### The Cryptographic Vault
* **`kv-drillsergeant-7626`**: Azure Key Vault providing seamless secret retrieval via Managed Identities (`DefaultAzureCredential`). This eliminates the need for rotating raw connection strings within the `local.settings.json` or App Settings.

---

## 2. Asynchronous Event-Driven Data Pipeline

The following ASCII Sequence Diagram traces the exact lifecycle of a user interaction through the `DrillSergeantFunctions` namespaces, from inbound Telegram message to outbound OGG OPUS voice note.

```mermaid
sequenceDiagram
    autonumber
    actor User as Telegram User
    participant Webhook as TelegramWebhookFunction (HTTP)
    participant Queue as Azure Storage Queue (telegram-messages)
    participant Worker as AgentWorkerFunction (Queue Trigger)
    participant Orchestrator as AgentOrchestrator
    participant MCP as MCP TTS Server (csharp-tts-tool)
    participant Storage as Azure Blob Storage
    participant Telegram as TelegramService (ITelegramService)

    User->>Webhook: Webhook POST (chat_id, text)
    Note over Webhook: Parses JSON, extracts payload
    Webhook->>Queue: Enqueue Base64 JSON
    Webhook-->>User: HTTP 200 OK (Immediate yield)

    Queue->>Worker: Wake up on new item
    Worker->>Orchestrator: ProcessUserRequestAsync(text, chatId)
    
    Orchestrator->>Orchestrator: CallAgentAsync() -> Prompt Azure OpenAI
    Orchestrator->>MCP: HTTP POST /mcp/execute (X-API-Key)
    MCP-->>Orchestrator: Generates .wav (Gemini / Azure Speech)
    
    Note over Orchestrator: Securing the Payload
    Orchestrator->>Storage: Upload .wav (PublicAccessType.None)
    Storage-->>Orchestrator: Generate 10-Min SAS Token URL
    
    Orchestrator->>Telegram: SendAudioMessageAsync(transcript, SAS_URL)
    
    Note over Telegram: Edge Transcoding
    Telegram->>Telegram: Download .wav to /tmp/
    Telegram->>Telegram: Subprocess ffmpeg -c:a libopus
    Telegram->>Telegram: Dispatch .ogg via api.telegram.org/bot{token}/sendVoice
    Telegram-->>User: Delivers Native Voice Note
```

### Inbound Webhook Ingestion
The system catches webhooks at `[HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "telegram/webhook")]` inside `TelegramWebhookFunction.cs`. To prevent HTTP timeout vulnerability, the function parses the JSON payload, base64 encodes it, pushes it to `telegram-messages`, and immediately returns an `OkResult()`.

### Queue-Trigger Wake-up & LLM Orchestration
The decoupled `AgentWorkerFunction.cs` wakes up via `[QueueTrigger("telegram-messages")]`. It extracts the `chatId` and user text, passing them to the `AgentOrchestrator`. Using the `Azure.AI.OpenAI` SDK (`ChatClient`), the orchestrator synthesizes a military-style motivation script. 

### Multi-Engine TTS Call
The `AgentOrchestrator.cs` invokes a tool selection strategy. Depending on the `preferredProvider`, it targets either:
* `Gemini-TTS-Engine` (utilizing Gemini's Sadachbia voice model)
* `Azure-TTS-Engine` (utilizing Microsoft's `en-US-AvaMultilingualNeural`)
It packages the parameters and hits the cloud-hosted `app-drillsergeant-tts-7626` over MCP via a REST POST.

### In-Memory / Local Subprocess Transcoding
Once the orchestrator possesses the raw `.wav` payload URL, it passes it to the `TelegramService.cs`. Telegram's `sendVoice` API strictly demands OGG OPUS formats. The `TelegramService` downloads the `.wav`, checks for a bundled Linux `ffmpeg` binary within the AppContext, grants execution (`chmod +x`), and launches a localized subprocess:
`ffmpeg -y -i "{wavFilePath}" -c:a libopus -b:a 48k "{oggFilePath}"`

### Secure Handshake
Before sending to Telegram, the generated `.wav` in the MCP server is uploaded to Blob Storage. Because the container strictly enforces `PublicAccessType.None` to prevent unauthorized scraping, the `AgentOrchestrator` uses `BlobSasBuilder` to sign the resource path with a transient 10-minute SAS Token (`BlobSasPermissions.Read`). This tokenized URL allows `TelegramService` to securely download the payload for edge transcoding prior to the final dispatch to the user.
