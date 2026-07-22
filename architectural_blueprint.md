# Drill Sergeant Activity Tracker - Architectural Blueprint

This document provides a deep architectural analysis of the **Drill Sergeant Activity Tracker** based on the current active workspace, including the newly resolved context of its external TTS Tool Provider / MCP Server (`csharp-tts-tool`).

---

## VIEW 1: The Structural & Dependency View

**Goal:** Map the physical coupling, service boundaries, and namespace hierarchies.

**Analytical Summary:**
The core module is the `DrillSergeantFunctions` C# serverless application (Azure Function), acting as the central orchestrator. It is tightly coupled to Azure OpenAI's SDK (`ChatClient`) for LLM interactions and relies on Azure Identity for secure authentication (`DefaultAzureCredential`). A critical service boundary exists between the agent and the Text-to-Speech (TTS) generation layer: the agent delegates TTS via an authenticated HTTP POST over the Model Context Protocol (MCP) to an external cloud endpoint hosted on Azure App Services (`app-drillsergeant-tts-7626`). This MCP server acts as an ASP.NET Core API wrapper that further delegates generation to either Google Gemini or Azure Cognitive Services. The system also relies on cloud blob storage for saving the resulting audio.

**Diagram:**
```mermaid
graph TD
    User["User / Scheduler"] -->|"TriggerPayload (JSON)"| Program["Program.cs (Main Entry)"]
    Program -->|"Dependency Injection"| Telegram["TelegramServiceStub (ITelegramService)"]
    Program -->|"HTTP POST (X-API-Key)"| MCP["Cloud MCP Server (app-drillsergeant-tts-7626)"]
    Program -->|"Azure.Identity Token"| AzureOpenAI["Azure OpenAI Service (gpt-4.1-nano)"]
    Program -->|"File I/O"| LocalFiles["Local File System (.env, prompts)"]
    
    MCP -->|"HTTP POST"| GeminiTTS["Google Gemini API (gemini-2.5-flash-preview-tts)"]
    MCP -->|"Speech SDK (TCP)"| AzureTTS["Azure Cognitive Services Speech"]
    MCP -->|"File I/O"| LocalWAV["Local .wav Audio Files"]
    MCP -->|"System.Media.SoundPlayer"| WindowsAudio["Windows Audio Playback"]
```

---

## VIEW 2: The State & Lifecycle View

**Goal:** Track the behavioral lifecycle of the system's most critical data structures or core operational agent.

**Analytical Summary:**
The lifecycle of `Program.cs` is strictly linear and ephemeral, running per invocation and terminating immediately after processing. The system starts in an `Initialization` state, loading environment variables and setting up DI. It transitions to `Payload Parsing` to handle the `TriggerPayload`. It enters either `scheduled_handoff` or `user_request` processing flows. The agent reaches the `TTS Generation` state by passing a transcript to the local MCP server. Here, the system expects a success/failure text response from the MCP, along with the audio file written to disk. Finally, it proceeds to the `Notification Dispatch` phase before cleanly exiting.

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
    
    state "TTS Generation (via MCP)" as TTSGeneration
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

    TTSGeneration --> NotificationDispatch : "MCP Return Success (.wav path)"
    TTSGeneration --> NotificationDispatch : "MCP Return Error (Fallback dummy.wav)"

    NotificationDispatch --> Termination : "Audio Logged/Sent"

    ErrorHandling --> [*] : "Environment.Exit(1)"
    Termination --> [*] : "Environment.Exit(0)"
```

---

## VIEW 3: The Execution & Sequence View

**Goal:** Illustrate the runtime execution of the system's primary entry point or main "Happy Path".

**Analytical Summary:**
The sequence involves calling the cloud App Service URL endpoint over an authenticated REST endpoint. The Drill Sergeant app parses its payload from the queue and obtains the generated transcript from Azure OpenAI. It then invokes a POST request against the cloud MCP endpoint (e.g., `https://app-drillsergeant-tts-[rand].azurewebsites.net/mcp/execute`) with an `X-API-Key` header and the JSON payload specifying the tool. The MCP tool resolves the TTS externally, saves the `.wav` to blob storage temporarily, and returns the result and server logs back to the Drill Sergeant agent. The sequence finishes with edge transcoding via ffmpeg and a notification dispatch via Telegram.

**Diagram:**
```mermaid
sequenceDiagram
    participant User as "User / Scheduler"
    participant Entry as "Program.cs (Main)"
    participant Agent as "Azure OpenAI (ChatClient)"
    participant MCP as "Cloud MCP Server (app-drillsergeant-tts-7626)"
    participant TTSProvider as "Azure / Gemini External API"
    participant Telegram as "TelegramService"
    
    User->>Entry: "Webhook to Queue Execution"
    Entry->>Agent: "CallAgentAsync(Prompt)"
    Agent-->>Entry: "Return Transcript"
    
    Entry->>MCP: "POST /mcp/execute (via Cloud URL with X-API-Key)"
    
    Note right of MCP: "MCP Server Validates Key & Routes Request"
    MCP->>TTSProvider: "Generate Audio (Speech SDK / HTTP Post)"
    TTSProvider-->>MCP: "Return Audio Bytes"
    
    MCP->>MCP: "Save .wav to AppContext.BaseDirectory"
    
    opt "IsWindows()"
        MCP->>MCP: "System.Media.SoundPlayer.PlaySync()"
    end
    
    MCP-->>Entry: "Return JSON (Result Text + Diagnostic Logs)"
    
    Entry->>Telegram: "SendAudioMessageAsync(Merged Transcript, WAV Path)"
    Telegram-->>Entry: "Task.CompletedTask"
    
    Entry->>User: "Environment.Exit(0)"
```

---

## ❓ Architectural Unknowns
*All previous unknowns related to `csharp-tts-tool` have been resolved.*

1. **`ITelegramService` Production Resolution:** The only implementation of `ITelegramService` present in the `Services` directory is `TelegramServiceStub.cs`, which merely logs to the console. It is unclear if there is a separate repository module intended for production Telegram bot webhook handling, or if this system relies exclusively on console output.
