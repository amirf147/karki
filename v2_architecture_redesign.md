# V2 Multi-Agent Architecture Redesign: Tactical Agent Activity Tracker

> **Document Purpose:** Single source of truth for the V2 enterprise redesign of the Tactical Agent Activity Tracker. Formulated as a transition plan from the V1 proof-of-concept to a production-grade, event-driven, decoupled multi-agent architecture built on .NET 10 and the Microsoft Agent Framework (`Microsoft.Agents.AI` and `Microsoft.Extensions.AI`).

---

## 1. V1 Architecture Critique & Lessons Learned

Before redesigning the system, the V1 proof-of-concept was subjected to a rigorous architectural audit to identify brittle anti-patterns, performance bottlenecks, and resource constraints:

<CRITIQUE_TO_INTERNALIZE>
1. **VM-Style Compute Abuse**: The V1 host treated Azure Functions like a persistent VM by spawning heavy OS-level `ffmpeg` subprocesses directly inside the web-facing container during HTTP/webhook execution, risking socket exhaustion, RAM spikes, and host thread starvation.
2. **Synchronous Monolith Disguised as Serverless**: V1 ran three sequential LLM agent invocations (Scout → Wedge → Drill Sergeant) plus TTS audio synthesis in a single blocking HTTP thread. Any downstream network delay or rate limit destroyed the entire execution loop.
3. **Storage Mis-tiering**: V1 relied on Azure Blob Storage to store tiny, highly dynamic mutable strings (such as concurrency locks, last script state, and billing JSON arrays) instead of using atomic key-value stores like Azure Table Storage.
4. **Hardcoded SKUs & Business Logic Coupling**: Pricing constants, SKU names ("B1", "F1"), and deployment names were hardcoded directly in C# business logic rather than bound dynamically using `IConfiguration` and `IOptions<T>`.
</CRITIQUE_TO_INTERNALIZE>

---

## 2. High-Level Design (HLD): V2 Compute & Event Topology

V2 shifts from a synchronous pipeline to an **Event-Driven Choreography** model. Execution steps are isolated across specialized worker functions connected by Azure Storage Queues.

```mermaid
graph TD
    TelegramUser["Telegram API"] -->|"HTTP POST (Webhook)"| Ingestion["1. IngestionWorker (HttpTrigger)"]
    Ingestion -->|"HTTP 200 OK (<10ms)"| TelegramUser
    Ingestion -->|"Enqueue Payload"| CmdQueue["Azure Storage Queue: cmd-inbound"]

    CmdQueue -->|"Queue Trigger"| Orchestration["2. AgentOrchestrationWorker (QueueTrigger)"]
    
    subgraph "State & Telemetry Layer"
        Orchestration <-->|"Atomic Reads/Writes"| TableStorage[("Azure Table Storage<br/>• SessionState<br/>• UserProfiles<br/>• BillingLedger")]
        Orchestration <-->|"Vector RAG"| VectorStore[("Vector Store<br/>(InMemory / Azure AI Search)")]
    end

    Orchestration -->|"If Audio Needed"| AudioQueue["Azure Storage Queue: audio-jobs"]
    Orchestration -->|"If Text Only"| EgressQueue["Azure Storage Queue: msg-egress"]

    AudioQueue -->|"Queue Trigger"| MediaWorker["3. MediaProcessingWorker (QueueTrigger)"]
    MediaWorker -->|"Call TTS API & FFmpeg"| MediaWorker
    MediaWorker -->|"Upload .ogg Payload"| BlobStorage[("Azure Blob Storage<br/>• audio-briefs")]
    MediaWorker -->|"Enqueue Egress Task"| EgressQueue

    EgressQueue -->|"Queue Trigger"| EgressWorker["4. TelegramEgressWorker (QueueTrigger)"]
    EgressWorker -->|"HTTP POST (Text / Native Voice)"| TelegramUser
```

### Serverless Function Breakdown
1. **`IngestionWorker` (`HttpTrigger` $\rightarrow$ Queue)**:
   * *Responsibility*: Pure webhook ingest endpoint. Validates Telegram signature, drops payload into `cmd-inbound` Azure Storage Queue, and immediately returns HTTP `200 OK`. Sub-10ms response window.
2. **`AgentOrchestrationWorker` (`QueueTrigger`)**:
   * *Responsibility*: The multi-agent brain. Dequeues from `cmd-inbound`. Runs Microsoft Agent Framework orchestration, handles intent routing, updates session state in Azure Table Storage, and drops downstream jobs to `audio-jobs` or `msg-egress`.
3. **`MediaProcessingWorker` (`QueueTrigger`)**:
   * *Responsibility*: Asynchronous heavy compute. Dequeues from `audio-jobs`. Calls TTS providers (Azure Speech / Google Gemini), writes to temporary disk, executes `ffmpeg` audio transcoding to `.ogg` OPUS format, uploads to Azure Blob Storage, generates SAS tokens, and enqueues payload metadata to `msg-egress`. CPU spikes are isolated from web and orchestration workers.
4. **`TelegramEgressWorker` (`QueueTrigger`)**:
   * *Responsibility*: Final message dispatch. Dequeues from `msg-egress` and dispatches formatted text or native voice notes to Telegram via `ITelegramService`. Handles Telegram API retries independently.

---

## 3. Multi-Agent Triad (Microsoft Agent Framework Architecture)

V2 replaces manual prompt concatenation and raw Azure OpenAI SDK calls with native primitives from `Microsoft.Agents.AI` and `Microsoft.Extensions.AI`.

```mermaid
graph TD
    UserQuery["Incoming User Intent"] --> DrillSergeant["Drill Sergeant Agent (Supervisor ChatClientAgent)"]
    
    subgraph "Agent Tooling & Delegation"
        DrillSergeant -->|"Invoke Tool"| ScoutTool["Scout Agent (AITool via AIFunctionFactory)"]
        ScoutTool -->|"Fetch & Parse"| RSS["Live RSS Job Feeds"]
        
        DrillSergeant -->|"Delegate Structured Sub-Task"| WedgeAgent["Wedge Strategist Agent (ChatClientAgent + Structured Output)"]
        WedgeAgent -->|"Returns Typed C# Strategy"| DrillSergeant
    end

    subgraph "Middleware & Observability"
        DrillSergeant <-->|"Intercept Token Metrics"| BillingMiddleware["Billing Interceptor (IChatClient Middleware)"]
        WedgeAgent <-->|"Intercept Token Metrics"| BillingMiddleware
        BillingMiddleware -->|"Write Ledger Record"| BillingTable[("Azure Table: BillingLedger")]
    end
```

### Triad Roles & Components
* **The Drill Sergeant (Supervisor Router)**:
  * Modeled as a `ChatClientAgent`. Serves as the primary user-facing agent. Evaluates natural language commands, decides whether to execute direct responses, invoke tools, or delegate to specialized sub-agents.
* **The Scout (Semantic Tool)**:
  * Exposes RSS fetching and market data scraping as a native `AITool` created via `AIFunctionFactory.Create()`. Called on demand by the Drill Sergeant or Wedge Strategist.
* **The Wedge Strategist (Specialized Sub-Agent)**:
  * A discrete `ChatClientAgent` configured for CTO-level technical positioning. Uses framework **Structured Output** (`.RunAsync<T>()`) to guarantee that strategy outputs are returned as strongly-typed C# objects rather than raw markdown string blobs.
* **Telemetry Interceptor (Middleware)**:
  * Implemented as an `IChatClient` delegating handler / `AIContextProvider`. Intercepts `InvokingCoreAsync` and `StoreAIContextAsync` to capture token usage metrics automatically across all 3 agents and log atomic transaction records into Azure Table Storage.

---

## 4. Storage & State Tiering Strategy

| Storage Tier | Target Resource | Data Stored | Access Pattern & Rationale |
| :--- | :--- | :--- | :--- |
| **Messaging (Queue)** | Azure Storage Queues | `cmd-inbound`<br/>`audio-jobs`<br/>`msg-egress` | Guaranteed async handoffs, automatic retries, Poison Queue / Dead-Lettering (DLQ) support. |
| **State & Ledger (Table)** | Azure Table Storage | `SessionState`<br/>`UserProfiles`<br/>`BillingLedger` | **PartitionKey**: `ChatId` / `YYYY-MM`<br/>**RowKey**: `Context` / `Guid`<br/>Fast, atomic key-value operations. Eliminates file lock issues and JSON blob rewrites. |
| **Media Vault (Blob)** | Azure Blob Storage | `audio-briefs` | Immutable `.wav` and `.ogg` binaries. Write-once, read-many via short-lived SAS tokens. Lifecycle management auto-deletes files older than 30 days. |
| **Configuration (Options)** | Strongly Typed `record`s | `AppOptions`<br/>`BillingOptions`<br/>`AiOptions` | Bound via `IOptions<T>` from `local.settings.json` and Key Vault references. Zero hardcoded model names or SKUs in C#. |

---

## 5. Educational Framework Study Guide (Microsoft Agent Framework)

To facilitate team onboarding and mastery of `Microsoft.Agents.AI` and `Microsoft.Extensions.AI`, the following study workflow targets sample implementations in the official samples repository.

### Master Educational Prompt
Use the following prompt when auditing sample C# files from the Microsoft Agent Framework samples repository:

```markdown
You are a Principal Software Architect specializing in C# .NET 10 and modern AI Frameworks (specifically `Microsoft.Agents.AI` and `Microsoft.Extensions.AI`). 

I am a Software Engineering student studying the Microsoft Agent Framework using sample codebase files. 

I will provide a C# file from the `MicrosoftAgentFrameworkSamples` repository. Your task is to act as an expert mentor and give me a complete, deep-dive technical breakdown of the code.

### Instructions for your response:

1. 📝 HEAVILY COMMENTED CODE:
   - Re-output the full C# code provided.
   - Add extensive inline comments (`//`) and XML summary blocks (`///`) explaining EVERY major line and framework extension method.
   - Explain what classes/types belong to `Microsoft.Agents.AI` vs `Microsoft.Extensions.AI` vs `Azure.AI.OpenAI`.

2. 🧠 ARCHITECTURAL BREAKDOWN:
   - Identify the primary Design Pattern demonstrated in this file (e.g., Agent-as-a-Tool, Structured Output, Interceptor/Middleware, Session State Persistence).
   - Explain WHY this pattern is superior to traditional raw prompt concatenation or manual HTTP API calls.

3. ⚙️ UNDER THE HOOD MECHANICS:
   - Explain what the framework is doing behind the scenes during execution (e.g., Reflection, JSON Schema generation, state serialization, HTTP delegating handlers).

4. 💡 ENTERPRISE TAKEAWAYS & BOUNDARIES:
   - State 2–3 best practices for using this pattern in a production-ready serverless environment (e.g., Azure Functions or ASP.NET Core).
   - Mention any potential pitfalls or performance bottlenecks with this approach.

5. 🧪 SELF-CHECK QUESTIONS:
   - Provide 2 conceptual quiz questions based on this file to test my understanding, along with spoiler-tagged or hidden answers.
```

### Recommended Study Sequence

| Module | Core Learning Target | Target Repository File |
| :--- | :--- | :--- |
| **1. Agent Bootstrapping** | `.AsAIAgent()` wrapper & execution loop | `src\ZeroToFirstAgent.AzureOpenAi\Program.cs` |
| **2. Typed Outputs** | `RunAsync<T>()` & schema reflection | `src\StructuredOutput\Program.cs` |
| **3. Tool Binding** | `AIFunctionFactory.Create()` C# tool binding | `src\ToolCalling.Basics\Program.cs` |
| **4. State & History** | `AgentSession` & thread persistence | `src\ConversationThreads\Program.cs` |
| **5. Multi-Agent Delegation** | `agent.AsAIFunction()` (Agent-as-a-Tool) | `src\MultiAgent.AgentAsTool\Program.cs` |
| **6. Pipeline Interceptors** | `ProvideAIContextAsync` & `StoreAIContextAsync` | `src\AIContextProviders\Program.cs` |

---

## 6. Implementation Rules & Scaffolding Blueprint

Three master configuration files govern the V2 development repository:

### File 1: `01_Master_Prompt.md` (Mission Briefing)
```markdown
# MISSION BRIEFING: V2 TACTICAL AGENT ACTIVITY TRACKER

You are an elite Principal Cloud Architect and C# .NET 10 Developer. I am building V2 of my "Azure Agent Activity Tracker." 

## Context
I have a legacy V1 codebase in the directory `../Drill-Sergeant-Activity-Tracker/`. You may read those files ONLY to understand the business requirements, API contracts, and the general "Drill Sergeant" persona. 
**DO NOT copy the architecture of V1.** V1 is a synchronous monolith that violates cloud-native patterns. 

## The Goal
We are rewriting this system from scratch. V2 will be a highly scalable, event-driven, serverless architecture on Azure, utilizing the **Microsoft Agent Framework** (`Microsoft.Agents.AI` and `Microsoft.Extensions.AI`).

## Execution Methodology
We will build this iteratively. Do not attempt to write the entire application at once. 
1. **Phase 1 (Current Focus):** Project scaffolding, Dependency Injection (DI) setup, Azure Resource bindings (Storage Queues, Tables, Blobs), and basic health-check testing.
2. **Phase 2:** Agent Framework initialization and Context Providers (Middleware).
3. **Phase 3:** Tool building and Structured Output implementation.
4. **Phase 4:** Asynchronous Queue-driven workflow (Webhooks -> Queues -> Workers).

## Instructions for this turn:
Acknowledge these instructions, review `02_Architecture_Design.md` and `03_Master_Rules.md`, and then provide the CLI commands to scaffold the new .NET 10 Azure Functions (Isolated Worker) project. Set up the basic `Program.cs` with Dependency Injection for Azure Storage and the `AzureOpenAIClient`. Wait for my approval before writing any agent logic.
```

### File 2: `02_Architecture_Design.md` (System Topology)
```markdown
# SYSTEM ARCHITECTURE: V2

## 1. Compute Topology (Event-Driven Choreography)
The system runs on Azure Functions (.NET 10 Isolated Worker). Heavy tasks must NEVER block HTTP requests.
*   **Webhook Ingress (`HttpTrigger`):** Receives the Telegram payload, validates it, enqueues it to `cmd-inbound` queue, and immediately returns `200 OK`. 
*   **Orchestrator Worker (`QueueTrigger`):** Reads from `cmd-inbound`. This is where the Agent Framework lives. It determines intent, coordinates the multi-agent triad, and persists state.
*   **Media Worker (`QueueTrigger`):** Reads from `audio-jobs` queue. Handles external TTS APIs (Azure/Gemini), generates audio files, uploads to Blob Storage, and queues egress tasks.
*   **Egress Worker (`QueueTrigger`):** Reads from `msg-egress`. Sends the final text/audio payloads back to the Telegram API.

## 2. Multi-Agent Triad (Microsoft Agent Framework)
We utilize a Supervisor/Worker pattern using native framework concepts.
*   **The Drill Sergeant (Supervisor):** A `ChatClientAgent`. Acts as the primary router. Analyzes the incoming message and decides whether to respond directly, use a tool, or delegate to a sub-agent.
*   **The Scout (Semantic Tool):** Exposes RSS/Web Scraping as an `AITool` via `AIFunctionFactory.Create()`.
*   **The Wedge Strategist (Specialized Sub-Agent):** A `ChatClientAgent` that utilizes **Structured Output** (`.RunAsync<T>()`) to guarantee the CTO strategy is returned as a parsable C# object, not raw markdown.

## 3. Advanced AI Capabilities
*   **RAG (Retrieval-Augmented Generation):** User candidate profiles and market intel are stored as vectors. We will use `Microsoft.Extensions.VectorData` (backed by Azure AI Search or InMemory for dev) to inject context into the Wedge Strategist.
*   **Telemetry & Billing:** We will implement an `AIContextProvider` (Middleware interceptor) to hook into `InvokingCoreAsync` and `StoreAIContextAsync`. This will automatically intercept Token Usage metrics from every LLM call and write it to Azure Table Storage as a ledger entry.

## 4. State Management (Azure Storage)
*   **Queues:** Inter-function communication (`cmd-inbound`, `audio-jobs`, `msg-egress`).
*   **Tables:** Fast, atomic state. `ChatHistory` (using `ChatHistoryProvider`), `SessionLocks`, and `BillingLedger`.
*   **Blobs:** Immutable media files (`.wav`, `.ogg`).
```

### File 3: `03_Master_Rules.md` (Coding Constraints)
```markdown
# MASTER CODING CONSTRAINTS & RULES

If you violate these rules, the PR will be rejected.

## 1. Strict Framework Adherence
*   MUST use `Microsoft.Agents.AI` and `Microsoft.Extensions.AI` for all LLM interactions.
*   DO NOT use raw `HttpClient` calls to the OpenAI/Azure OpenAI REST APIs. 
*   DO NOT use string manipulation to build system prompts. Use `ChatOptions.Instructions` and `AIContextProviders`.

## 2. Asynchronous & Non-Blocking Architecture
*   HTTP Triggers MUST NOT await LLM calls, `ffmpeg` processes, or external API fetches. They must drop a queue message and return `200 OK`. 
*   Use `CancellationToken` in every asynchronous method signature.

## 3. Configuration & Secrets
*   DO NOT hardcode model names (e.g., "gpt-4o"), deployment names, or SKUs in the C# code.
*   All settings must be bound to strongly-typed C# `record` classes via the `IOptions<T>` pattern.
*   Use `DefaultAzureCredential` (Managed Identity) for Azure services whenever possible, falling back to connection strings only for local development.

## 4. State & Persistence
*   DO NOT store mutable state, chat history, or locking mechanisms in Azure Blob Storage (Blobs are for files, not databases).
*   Use Azure Table Storage for structured, fast-access state (Billing Ledger, User Profiles, Chat History).

## 5. Clean Code
*   Code must be defensive. Handle nulls, missing configuration, and transient network failures gracefully.
*   Extract generic utility functions (like Telegram API wrappers) into separate services with Interfaces injected via DI.
```

---

## 7. Tech Stack & Infrastructure Tradeoff Decisions

1. **Imperative Scripts vs. Declarative IaC**:
   * *Decision*: Use **Azurite** local storage emulator for local Phase 1 development. Migrate to declarative **Bicep** / **Terraform** for cloud resource provisioning to ensure idempotent deployments.
2. **Azure AI Search vs. In-Memory Vector Store**:
   * *Decision*: Use `Microsoft.Extensions.VectorData` with **InMemory Vector Store** for local dev/testing ($0 cost). Upgrade to **Azure Cosmos DB Free Tier** or Azure AI Search for production vector persistence.
3. **FFmpeg Execution in Serverless Azure Functions**:
   * *Decision*: Isolate `ffmpeg` execution inside a `QueueTrigger` worker (`MediaProcessingWorker`) to prevent HTTP thread blocking. Future expansion option: Move `MediaProcessingWorker` to **Azure Container Apps (ACA)** with KEDA auto-scaling if media volumes demand dedicated OS container isolation.

---

## 8. Phase 1 Project Scaffolding CLI Commands

To initialize the V2 project structure, execute the following commands in the target workspace:

```bash
# 1. Create .NET 10 Azure Functions Isolated Worker solution & project
dotnet new func -n DrillSergeantV2.Functions --worker-runtime dotnet-isolated --target-framework net10.0
cd DrillSergeantV2.Functions

# 2. Install Azure Storage & Identity SDK packages
dotnet add package Azure.Storage.Queues
dotnet add package Azure.Data.Tables
dotnet add package Azure.Storage.Blobs
dotnet add package Azure.Identity

# 3. Install Microsoft Agent Framework & Extensions
dotnet add package Microsoft.Agents.AI --prerelease
dotnet add package Microsoft.Extensions.AI --prerelease
dotnet add package Microsoft.Extensions.AI.OpenAI --prerelease
dotnet add package Azure.AI.OpenAI --prerelease

# 4. Install Dependency Injection & Options support
dotnet add package Microsoft.Extensions.Options.ConfigurationExtensions
```
