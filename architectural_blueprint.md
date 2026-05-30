# Drill Sergeant Activity Tracker - Architectural Blueprint

This document provides a deep architectural analysis of the **Drill Sergeant Activity Tracker** based on the current active workspace. 

---

## VIEW 1: The Structural & Dependency View

**Goal:** Map the physical coupling, service boundaries, and namespace hierarchies.

**Analytical Summary:**
The core module is the `DrillSergeantAgent` C# console application, acting as the central orchestrator. It is tightly coupled to Azure OpenAI's SDK (`ChatClient`) for LLM interactions and relies on Azure Identity for secure authentication (`DefaultAzureCredential`). A critical service boundary exists between the agent and the Text-to-Speech (TTS) generation layer: the agent does not perform TTS natively but delegates it via HTTP POST over the Model Context Protocol (MCP) to an external local server (`csharp-tts-tool`). The notification layer is abstracted via `ITelegramService`, though currently implemented as a stub (`TelegramServiceStub`) for local execution. There are no circular dependencies, but the reliance on a separate local MCP server creates a runtime dependency bottleneck.

**Diagram:**
```mermaid
graph TD
    User["User / Scheduler"] -->|"TriggerPayload (JSON)"| Program["Program.cs (Main Entry)"]
    Program -->|"Dependency Injection"| Telegram["TelegramServiceStub (ITelegramService)"]
    Program -->|"HTTP POST (X-API-Key)"| MCP["Local MCP Server (csharp-tts-tool)"]
    Program -->|"Azure.Identity Token"| AzureOpenAI["Azure OpenAI Service (gpt-4.1-nano)"]
    Program -->|"File I/O"| LocalFiles["Local File System (.env, prompts)"]
    
    MCP -.->|"External API"| AzureTTS["Azure Cognitive Services Speech"]
    MCP -.->|"External API"| GeminiTTS["Google Gemini API (TTS)"]
```

---

## VIEW 2: The State & Lifecycl
e View

**Goal:** Track the behavioral lifecycle of the system's most critical data structures or core operational agent.

**Analytical Summary:**
The lifecycle of `Program.cs` is strictly linear and ephemeral, running per invocation and terminating immediately after processing. The system starts in an `Initialization` state, loading environment variables and setting up DI. It transitions to `Payload Parsing` where the JSON payload (`TriggerPayload`) is deserialized. Based on the `TriggerType`, it enters either `scheduled_handoff` or `user_request` processing flows. A critical sub-state exists in the `scheduled_handoff` path: if `ScoutDataIncluded` is true, it branches to invoke a secondary "Wedge Strategist" LLM prompt before merging the outputs. Both flows converge on `TTS Generation` and `Notification Dispatch`. If external services (like MCP) fail, the system elegantly falls back to a dummy audio path without crashing, though critical initialization failures result in `Environment.Exit(1)`.

**Diagram:**
```mermaid
stateDiagram-v2
    [*] --> Initialization : "App Started"
    
    state "Initialization" as Initialization
    state "Payload Parsing" as ParsingPayload
    state "Error Handling" as ErrorHandling
    state "Routing" as Routing
    state "Scheduled Handoff Flow" as ProcessScheduledHandoff {
        [*] --> DrillSergeantPhase
        state "Drill Sergeant Phase" as DrillSergeantPhase
        state "Check Scout Data" as CheckScoutData
        state "Wedge Strategist Phase" as WedgeStrategistPhase
        state "Output Merge" as OutputMerge
        
        DrillSergeantPhase --> CheckScoutData
        CheckScoutData --> WedgeStrategistPhase : "ScoutDataIncluded == true"
        CheckScoutData --> OutputMerge : "ScoutDataIncluded == false"
        WedgeStrategistPhase --> OutputMerge
    }
    
    state "User Request Flow" as ProcessUserRequest {
        [*] --> UserDrillSergeantPhase
        state "User Drill Sergeant Phase" as UserDrillSergeantPhase
    }
    
    state "TTS Generation" as TTSGeneration
    state "Notification Dispatch" as NotificationDispatch
    state "Termination" as Termination

    Initialization --> ParsingPayload : "Config & Prompts Loaded"
    Initialization --> ErrorHandling : "Missing Env/Config"

    ParsingPayload --> Routing : "Deserialize TriggerPayload"
    ParsingPayload --> ErrorHandling : "Invalid JSON / Missing File"

    Routing --> ProcessScheduledHandoff : "TriggerType == scheduled_handoff"
    Routing --> ProcessUserRequest : "TriggerType == user_request"
    Routing --> ErrorHandling : "Unknown TriggerType"

    ProcessScheduledHandoff --> TTSGeneration : "Combined Transcript"
    ProcessUserRequest --> TTSGeneration : "Drill Sergeant Transcript"

    TTSGeneration --> NotificationDispatch : "Success (.wav path)"
    TTSGeneration --> NotificationDispatch : "Fallback (dummy_error_path.wav)"

    NotificationDispatch --> Termination : "Audio Logged/Sent"

    ErrorHandling --> [*] : "Environment.Exit(1)"
    Termination --> [*] : "Environment.Exit(0)"
```

---

## VIEW 3: The Execution & Sequence View

**Goal:** Illustrate the runtime execution of the system's primary entry point or main "Happy Path".

**Analytical Summary:**
The "Happy Path" follows a synchronous sequence optimized for a scheduled batch job. Upon execution, the payload is read, and the `ChatClient` is initialized with Azure AD credentials. For a scheduled handoff, the agent sequentially makes one or two blocking calls to the `ChatClient` depending on the presence of scout data. The outputs are merged synchronously. The system then makes an asynchronous HTTP POST to the local MCP server, passing the synthesized transcript and preferred provider parameters. Once the `.wav` file path is returned, the notification is dispatched via the Telegram stub, and the application gracefully exits.

**Diagram:**
```mermaid
sequenceDiagram
    participant User as "User / Scheduler"
    participant Entry as "Program.cs (Main)"
    participant Agent as "Azure OpenAI (ChatClient)"
    participant MCP as "Local MCP Server (csharp-tts-tool)"
    participant Telegram as "TelegramServiceStub"
    
    User->>Entry: "Execute with JSON Payload (args[0])"
    Entry->>Entry: "Load .env & Setup Dependency Injection"
    Entry->>Entry: "Read system_prompt.txt"
    Entry->>Agent: "Initialize with DefaultAzureCredential"
    
    Note over Entry: "Routing Flow: scheduled_handoff"
    
    Entry->>Agent: "CallAgentAsync(Drill Sergeant Prompt + Handoff Doc)"
    Agent-->>Entry: "Return Drill Sergeant Transcript"
    
    opt "ScoutDataIncluded == true"
        Entry->>Agent: "CallAgentAsync(Wedge Strategist Prompt + Market Data)"
        Agent-->>Entry: "Return Wedge Strategist Transcript"
        Entry->>Entry: "Merge Transcripts"
    end
    
    Entry->>MCP: "CallMcpTtsToolAsync(Merged Transcript, Preferred Provider)"
    Note right of MCP: "External Server Resolves Audio via Azure/Gemini TTS"
    MCP-->>Entry: "Return WAV File Path"
    
    Entry->>Telegram: "SendAudioMessageAsync(Merged Transcript, WAV Path)"
    Telegram-->>Entry: "Task.CompletedTask"
    
    Entry->>User: "Environment.Exit(0)"
```

---

## ❓ Architectural Unknowns
During the local workspace crawl, the following elements were identified as ambiguous or missing from the immediate context:

1. **`csharp-tts-tool` Implementation:** The local MCP server code is heavily referenced in the `README.md` and explicitly targeted via `http://localhost:5000/mcp/execute`, but its source code is completely absent from this repository/workspace. Its internal routing and error-handling logic for Gemini and Azure TTS services are treated as a black box.
2. **`ITelegramService` Production Resolution:** The only implementation of `ITelegramService` present in the `Services` directory is `TelegramServiceStub.cs`, which merely logs to the console. It is unclear if there is a separate repository module intended for production Telegram bot webhook handling, or if this system relies exclusively on console output.
