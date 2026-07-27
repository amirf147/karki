# Code-Fidelity Review: Diagrams & Documentation vs. Actual Source Code

**Reviewer Role:** Technical Documentation Lead — Code-Fidelity Audit  
**Date:** 2026-07-27  
**Scope:** All Mermaid diagrams and system documentation text in [SYSTEM_ARCHITECTURE.md](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/SYSTEM_ARCHITECTURE.md), [architectural_blueprint.md](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md), and [WIKI.md](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/WIKI.md) compared against the live codebase.

> [!IMPORTANT]
> This review focuses **exclusively on technical accuracy** — whether the diagrams and prose faithfully represent the actual code. No architectural refactoring or design changes are suggested.

---

## Summary Scorecard

| Review Area | Files Audited | Findings | Severity |
|:---|:---|:---|:---|
| **Sequence Diagrams** | 3 diagrams across 3 files | 6 findings | 🟡 Medium |
| **State Diagrams** | 2 diagrams across 2 files | 4 findings | 🟡 Medium |
| **Structural/Dependency Graphs** | 4 diagrams across 3 files | 5 findings | 🟠 Medium-High |
| **Prose/Documentation Text** | ~15 sections across 3 files | 8 findings | 🟡 Medium |

---

## 1. Sequence Diagram Check

### 1.1 `/wedge` Sequence — [architectural_blueprint.md:L89–127](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md#L89-L127) & [WIKI.md:L296–334](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/WIKI.md#L296-L334)

These two documents contain nearly identical `/wedge` command sequence diagrams. Both share the same findings:

#### ❌ Finding 1.1a: Missing `IBillingService` Transaction Logging Steps

**What the diagram shows:** The sequence jumps directly from `ProcessUserRequestAsync` to `FetchLatestIntelAsync` and then straight to `SendTextMessageAsync` at the end.

**What the code actually does:** In [AgentOrchestrator.cs:L265–266](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L265-L266), *before* any agent work begins, the orchestrator logs two billing transactions:

```csharp
await _billingService.LogTransactionAsync("Process Plan Command", ...);
await _billingService.LogTransactionAsync("Queue Message Read", ...);
```

And after the LLM call at [L287](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L287):

```csharp
await _billingService.LogTransactionAsync("OpenAI LLM Completion", ...);
```

**Impact:** The `BillingService` participant is entirely absent from both sequence diagrams. The billing ledger write to `billing-ledger/ledger.json` (via `BlobContainerClient`) is a real async I/O boundary that is omitted.

---

#### ❌ Finding 1.1b: Missing Candidate Profile Fallback Branch

**What the diagram shows:** `Orchestrator->>Storage: GetCandidateProfileAsync(chatId)` → `Storage-->>Orchestrator: Return Candidate Profile Text` (single happy path).

**What the code actually does:** At [AgentOrchestrator.cs:L272–275](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L272-L275), there is an explicit fallback branch:

```csharp
if (candidateProfile == "Candidate Profile not yet uploaded.")
{
    candidateProfile = MockCandidateProfile;
}
```

**Impact:** The fallback to `MockCandidateProfile` constant is a real conditional path that affects output quality. The sequence diagram implies the profile always exists.

---

#### ❌ Finding 1.1c: Return Tuple Shape Inconsistency (Documentation vs. Code)

**What the diagram shows (architectural_blueprint.md L123):**
`Wedge-->>Orchestrator: Return (StrategyText, InputTokens, OutputTokens)`

**What the code actually returns:** The [IWedgeStrategistService](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/Services/IWedgeStrategistService.cs#L7) interface signature is:

```csharp
Task<(string StrategyText, int InputTokens, int OutputTokens)> GenerateStrategyAsync(...)
```

**Verdict:** ✅ This is accurate. The tuple matches. No issue here.

---

#### ❌ Finding 1.1d: Wedge Strategy Output Described as "4-Section" but Code Produces 3-Section

**What documentation says:** Multiple locations refer to "4-Section Surgical MVP Plan" ([SYSTEM_ARCHITECTURE.md:L18](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/SYSTEM_ARCHITECTURE.md#L18), [architectural_blueprint.md:L18](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md#L18), [WIKI.md:L147](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/WIKI.md#L147)).

**What the code/prompt produces:** The fallback system prompt in [TacticalWedgeService.cs:L36](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/Services/TacticalWedgeService.cs#L36) specifies:

> "Output a **3-part strategy**: 1. The Tactical Gap, 2. Proof of Work Blueprint, 3. CTO Pitch Angle."

And the WIKI itself in [WIKI.md:L183–187](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/WIKI.md#L183-L187) correctly describes **3 sections** (Tactical Gap, Proof of Work Blueprint, CTO Pitch Angle).

**Impact:** The term "4-Section" appears in at least 6 locations across the documentation and diagrams, but the actual prompt and its own detailed description show **3 sections**. This is an inconsistency within the documentation itself, and the prompt file `wedge_prompt.md` is the authoritative source.

---

### 1.2 `/scout` Sequence — Missing from Dedicated Diagrams

**Finding:** There is no dedicated sequence diagram for the `/scout` command flow. The prose in [WIKI.md:L146](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/WIKI.md#L146) and [architectural_blueprint.md:L81](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md#L81) describes the `/scout` data flow textually but it lacks a sequence diagram. The `/scout` flow in code ([AgentOrchestrator.cs:L224–258](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L224-L258)) includes a two-step process — RSS fetch *then* LLM summarization via `CallAgentAsync` — which is non-obvious and worth diagramming. This is not strictly an accuracy error but a completeness gap.

---

### 1.3 `/morning` Briefing Sequence — Completely Absent

#### ❌ Finding 1.3a: No Sequence Diagram for `ExecuteMorningBriefingAsync`

**Impact (High):** The morning briefing is the most complex execution pathway in the entire codebase — a 120-line method ([AgentOrchestrator.cs:L581–698](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L581-L698)) involving:

1. Blob cache lookup (`GetWedgePlanAsync`)
2. `IN_PROGRESS` concurrency lock with 5-second polling wait
3. Conditional Scout → Wedge → Drill Sergeant pipeline (only if not cached)
4. Separate LLM call for vocal script generation
5. Script persistence to blob
6. MCP TTS synthesis call
7. SAS signing
8. Audio delivery

None of this multi-branch, cache-aware flow is captured in any sequence diagram. The [architectural_blueprint.md](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md) View 4 diagram (L195–218) shows the *target* architecture as if it were event-driven with `ScoutIntelFoundEvent` queues, but the *actual* implementation is a synchronous in-process pipeline with blob-based caching — a fundamentally different execution model.

---

### 1.4 `/speak` Flow — Partial Coverage Only

#### ❌ Finding 1.4a: TTS Fallback Chain Missing from All Diagrams

**What the code does:** The [CallMcpTtsToolAsync](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L428-L522) method contains a 3-tier automatic fallback:

1. Try Gemini TTS → On `TooManyRequests`/`RESOURCE_EXHAUSTED`/429/error content → Retry with Azure TTS
2. Try Gemini TTS → On HTTP error status code → Retry with Azure TTS
3. Try Gemini TTS → On exception → Retry with Azure TTS

The state diagram in [architectural_blueprint.md:L159](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md#L159) shows `SynthesizingAudio: Call MCP TTS Server (gemini / azure)` as a single step, but the recursive fallback from Gemini → Azure is invisible.

---

## 2. State Diagram Verification

### 2.1 State Diagram — [architectural_blueprint.md:L143–164](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md#L143-L164) & [WIKI.md:L340–361](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/WIKI.md#L340-L361)

#### ❌ Finding 2.1a: Missing `/morning` Command as a State Trigger

**What the diagram shows:** Only two entry triggers from `Idle`: "User sends text message" → `GeneratingScript`, and "User sends /speak command" → `FetchingScript`.

**What's missing:** The `/morning` command (and the `MorningBriefingTimerFunction` timer trigger) is a major state entry point that follows a completely different execution path. It triggers `ExecuteMorningBriefingAsync` which:
- Checks for cached wedge plans (a state the diagram doesn't model)
- Potentially enters an `IN_PROGRESS` wait state ([AgentOrchestrator.cs:L588–593](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L588-L593))
- Generates both text AND voice output in one pass

---

#### ❌ Finding 2.1b: Missing Error/Exception Recovery States

**What the diagram shows:** A clean, linear happy path with no error transitions except `ScriptNotFound → Idle`.

**What the code actually handles:**

| State | Error Recovery in Code | Diagram Coverage |
|:---|:---|:---|
| `FetchingScript` (`GetLastScriptAsync`) | Returns `null` on exception ([StorageKnowledgeService.cs:L58–61](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/Services/StorageKnowledgeService.cs#L58-L61)) — silently degrades | ✅ Partially (shown as `ScriptNotFound`) |
| `SynthesizingAudio` (`CallMcpTtsToolAsync`) | Falls back from Gemini → Azure on quota exhaustion/error | ❌ Missing |
| `SynthesizingAudio` (both providers fail) | Returns `"dummy_error_path.wav"` ([AgentOrchestrator.cs:L521](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L521)) | ❌ Missing |
| `TranscodingFFmpeg` (ffmpeg fails) | Falls back to original `.wav` file ([TelegramService.cs:L257](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/Services/TelegramService.cs#L257)) | ❌ Missing |
| `Dispatched` (Telegram `sendVoice` fails) | Falls back to `sendAudio` endpoint ([TelegramService.cs:L124–125](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/Services/TelegramService.cs#L124-L125)) | ❌ Missing |
| `SendTextMessage` (Markdown parse fails) | Strips markdown and retries plain text ([TelegramService.cs:L301–314](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/Services/TelegramService.cs#L301-L314)) | ❌ Missing |
| `AgentWorkerFunction` (any unhandled error) | Rethrows for queue poison/dead-letter ([AgentWorkerFunction.cs:L46](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentWorkerFunction.cs#L46)) | ❌ Missing |

---

#### ❌ Finding 2.1c: Missing `SavingToBlob` Intermediate State for `/speak` Pipeline

**What the diagram shows:** After `SynthesizingAudio`, it goes directly to `UploadingAudio`.

**What the code actually does:** The MCP TTS server uploads the `.wav` to blob storage, but the *orchestrator* then signs that blob URL with a SAS token ([AgentOrchestrator.cs:L320](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L320)). This `SignBlobUrlIfPrivate` step is a distinct state transition involving `BlobSasBuilder` and conditional logic (skip if not a blob URL, skip if development storage). The diagram merges this into `UploadingAudio`, which is misleading since the upload and signing are done by different components.

---

#### ❌ Finding 2.1d: "Upload .wav to audio-briefs container" Step Attribution

**What the diagram shows:** `UploadingAudio: Upload .wav to audio-briefs container`

**What the code actually does:** The *MCP TTS Server* (an external service) uploads the `.wav` file. The orchestrator only *receives* the blob URL from the MCP response. The diagram implies the orchestrator does the upload. This is a component attribution error.

---

## 3. Structural/Dependency Graph Check

### 3.1 Main Structural Graph — [architectural_blueprint.md:L26–72](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md#L26-L72)

#### ❌ Finding 3.1a: Missing `IBillingService` / `BillingService` Node

**What the diagram shows:** No node for `BillingService`. The `BillingService` is injected into *both* `TelegramWebhookFunction` ([TelegramWebhookFunction.cs:L18](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/TelegramWebhookFunction.cs#L18)) and `AgentOrchestrator` ([AgentOrchestrator.cs:L25](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L25)). It writes to `billing-ledger/ledger.json` in Azure Blob Storage using its own `BlobContainerClient`.

**Impact:** `BillingService` is a first-class service registered in DI ([Program.cs:L48](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/Program.cs#L48)) with its own storage coupling. Its absence from the structural graph is a significant dependency gap.

---

#### ❌ Finding 3.1b: Missing `MorningBriefingTimerFunction` Node

**What the diagram shows:** The entry path is only `Telegram App User → TelegramWebhookFunction → Queue → AgentWorkerFunction → AgentOrchestrator`.

**What actually exists:** [MorningBriefingTimerFunction.cs](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/MorningBriefingTimerFunction.cs) is a separate Azure Function that directly calls `AgentOrchestrator.ExecuteMorningBriefingAsync()`, completely bypassing the webhook → queue → worker pipeline. This is a real, deployed function (`[Function("MorningBriefingTimerFunction")]`) that is invisible in the structural graph.

---

#### ❌ Finding 3.1c: `TelegramWebhookFunction` → `BillingService` Coupling Missing

**What the code does:** [TelegramWebhookFunction.cs:L42](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/TelegramWebhookFunction.cs#L42) calls `_billingService.LogTransactionAsync(...)` directly inside the webhook function *before* enqueuing. The webhook function constructor injects `IBillingService`. This dependency is not shown in any structural diagram.

---

#### ❌ Finding 3.1d: Missing `TelegramServiceStub` / Conditional DI Registration

**What exists in the codebase:** [TelegramServiceStub.cs](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/Services/TelegramServiceStub.cs) implements `ITelegramService` and is designed for local development (console-only logging, no real HTTP calls). It even has a `StartPollingAsync` method that the interface `ITelegramService` does *not* declare, suggesting it may be vestigial or from an older polling-based architecture. No diagram or documentation mentions this stub.

---

#### ❌ Finding 3.1e: Phantom Node — `DefaultAzureCredential` → Key Vault Edge

**What the diagram shows ([architectural_blueprint.md:L33](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md#L33)):** `Orchestrator -->|"DefaultAzureCredential"| KeyVault["Azure Key Vault"]`

**What the code actually does:** The `AgentOrchestrator` constructor uses `DefaultAzureCredential` to authenticate with **Azure OpenAI** ([AgentOrchestrator.cs:L100–102](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L100-L102)), not Key Vault directly. It creates a `BearerTokenPolicy` for the `https://ai.azure.com/.default` scope. There is no `SecretClient` or `KeyVaultSecret` anywhere in the codebase. The `MCP_API_KEY` is read from `IConfiguration` (which *may* be backed by Key Vault references in App Settings), but the orchestrator never directly calls Key Vault.

**Impact:** The `Orchestrator → KeyVault` edge in the structural diagram is **misleading**. The `DefaultAzureCredential` authenticates against Azure AD/Entra for an OpenAI token, not Key Vault. Key Vault's involvement is indirect (Azure App Service Key Vault references resolve at the platform level, not at the application code level).

---

### 3.2 WIKI Structural Graph — [WIKI.md:L62–89](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/WIKI.md#L62-L89)

This graph is largely a duplicate of the one in `architectural_blueprint.md` with the same issues. Additionally:

- The graph shows step `"7. Download & ffmpeg (.wav -> .ogg)"` attributed to the Orchestrator, but in the code, the ffmpeg subprocess is executed inside [TelegramService.cs:L183–268](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/Services/TelegramService.cs#L183-L268), not the Orchestrator.

---

### 3.3 Target Architecture Graph — [architectural_blueprint.md:L195–218](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md#L195-L218)

#### ⚠️ Finding 3.3a: Mislabeled as "Target" — Partially Implemented as Production

**What the diagram shows:** An event-driven architecture with `ScoutIntelFoundEvent`, `WedgeStrategyCreatedEvent`, dedicated `WedgeStrategistWorker` and `DrillSergeantBriefingWorker` queue-triggered functions, and separate `scout-events` / `plan-events` Storage Queues.

**What actually exists:** The morning briefing pipeline ([AgentOrchestrator.cs:L581–698](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L581-L698)) implements the Scout → Wedge → Drill pipeline **synchronously** in a single method call, with blob-based caching rather than event queues. The [architectural_blueprint.md:L240](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md#L240) checklist even marks this as "✅ **Completed**: Phase 2 Autonomous Morning Briefing", but the diagram still presents the event-driven queue model as the target.

**Impact:** The diagram should either reflect the *actual* synchronous blob-cached implementation, or be clearly labeled as "Future / Not Yet Implemented" if the event-driven model is still planned. Currently it's ambiguous — the checklist says done, but the diagram shows a different architecture than what was built.

---

## 4. Documentation Text Accuracy Findings

### ❌ Finding 4.1: Timer Trigger CRON Expression Mismatch

| Document | Stated CRON | Meaning |
|:---|:---|:---|
| [SYSTEM_ARCHITECTURE.md:L73](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/SYSTEM_ARCHITECTURE.md#L73) | "Runs via `TimerTrigger` at midnight" | 00:00 UTC |
| [SYSTEM_ARCHITECTURE.md:L75](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/SYSTEM_ARCHITECTURE.md#L75) | "Runs via `TimerTrigger` at 7:00 AM" | 07:00 UTC |
| [architectural_blueprint.md:L191](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md#L191) | `0 0 0 * * *` | 00:00 UTC |
| [architectural_blueprint.md:L193](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md#L193) | `0 0 7 * * *` | 07:00 UTC |
| [architectural_blueprint.md:L240](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md#L240) | `0 0 6 * * *` | 06:00 UTC |
| [WIKI.md:L476](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/WIKI.md#L476) | `0 0 6 * * *` | 06:00 UTC |
| **Actual code** ([MorningBriefingTimerFunction.cs:L20](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/MorningBriefingTimerFunction.cs#L20)) | `0 15 2 * * *` | **02:15 UTC** |

**Impact:** None of the documented CRON expressions match the actual deployed value. The code runs at **02:15 UTC**, not midnight, 6 AM, or 7 AM. This suggests the CRON was adjusted (likely for timezone alignment) but documentation was never updated.

---

### ❌ Finding 4.2: Command Router Token Extraction — Code Mismatch in WIKI

**What [WIKI.md:L138–139](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/WIKI.md#L138-L139) shows:**
```csharp
string firstToken = msgLower.Split(...).FirstOrDefault() ?? "";
string mainCmd = firstToken.Split('@')[0];
```

**What the actual code does ([AgentOrchestrator.cs:L156–157](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L156-L157)):**
```csharp
string commandToken = tokens.FirstOrDefault(t => t.StartsWith("/")) ?? tokens.FirstOrDefault() ?? "";
string mainCmd = commandToken.Split('@')[0];
```

**Key difference:** The actual code uses `FirstOrDefault(t => t.StartsWith("/"))` — it **prefers the first slash-command token** rather than always taking the first token. If the message is `"hey /scout"`, the WIKI version would extract `"hey"` as the command, but the real code extracts `"/scout"`. This is a functional behavioral difference.

---

### ❌ Finding 4.3: Missing Commands from Documentation

**Commands in code but not in any command matrix or documentation:**

| Command | Code Location | Documented? |
|:---|:---|:---|
| `/morning`, `/briefing`, `/daily` | [AgentOrchestrator.cs:L300](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L300) | Partially — mentioned in roadmap checklist but absent from WIKI command matrix ([WIKI.md:L144–151](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/WIKI.md#L144-L151)) |
| `/play` | [AgentOrchestrator.cs:L307](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L307) | ❌ Not in any table. `/play` is a valid alias for `/speak`. |
| `/start`, `/help` | [AgentOrchestrator.cs:L197](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L197) | ❌ Not in any table. `/start` is the standard Telegram bot entry point. |
| `/cost`, `/billing` | [AgentOrchestrator.cs:L160](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L160) | Partially — `/costs` and `/billing` listed but not `/cost` singular |
| `/costs_24h`, `/costs_30d`, `/costs_lifetime` | [AgentOrchestrator.cs:L161](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L161) | ❌ Not documented — these are sub-commands for granular billing views |
| `"hi"` (without slash) | [AgentOrchestrator.cs:L198](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L198) | ❌ Undocumented alias for status check |

---

### ❌ Finding 4.4: `ProcessUserRequestAsync` Signature Has Undocumented `preferredProvider` Parameter

**What documentation implies:** `ProcessUserRequestAsync(text, chatId)` — two parameters.

**Actual signature ([AgentOrchestrator.cs:L150](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L150)):**
```csharp
public async Task ProcessUserRequestAsync(string userMessage, long chatId, string preferredProvider = "gemini")
```

The third parameter `preferredProvider` defaults to `"gemini"` and controls TTS engine selection. This is never mentioned in any documentation or diagram.

---

### ❌ Finding 4.5: `IStorageKnowledgeService` Interface — Incomplete in WIKI

**What [WIKI.md:L199–204](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/WIKI.md#L199-L204) shows:**
```csharp
public interface IStorageKnowledgeService
{
    Task SaveLastScriptAsync(long chatId, string script);
    Task<string?> GetLastScriptAsync(long chatId);
    Task<string> GetCandidateProfileAsync(long chatId);
}
```

**Actual interface ([IStorageKnowledgeService.cs](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/Services/IStorageKnowledgeService.cs)):**
```csharp
public interface IStorageKnowledgeService
{
    Task SaveLastScriptAsync(long chatId, string script);
    Task<string?> GetLastScriptAsync(long chatId);
    Task<string> GetCandidateProfileAsync(long chatId);
    Task SaveMarketIntelAsync(string dateKey, string intel);        // MISSING
    Task<string?> GetMarketIntelAsync(string dateKey);              // MISSING
    Task SaveWedgePlanAsync(string dateKey, string plan);           // MISSING
    Task<string?> GetWedgePlanAsync(string dateKey);                // MISSING
    Task CleanupOldBlobsAsync(int retentionDays = 30);              // MISSING
}
```

**Impact:** 5 of 8 interface methods are undocumented. The `market-intel/` and `wedge-plans/` containers are mentioned in diagrams but the service methods that interact with them are missing from the WIKI code snippet.

---

### ❌ Finding 4.6: Blob Container List Incomplete in Storage Diagram

**What [WIKI.md:L210–216](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/WIKI.md#L210-L216) diagram shows:** 4 containers: `user-state`, `candidate-profile`, `audio-briefs`, `billing-ledger`.

**What the code actually uses (confirmed by scanning all `GetBlobContainerClient` calls):**

| Container | Used By | In Diagram? |
|:---|:---|:---|
| `user-state` | `StorageKnowledgeService` | ✅ |
| `candidate-profile` | `StorageKnowledgeService` | ✅ |
| `audio-briefs` | MCP TTS Server (external) + `CleanupOldBlobsAsync` | ✅ |
| `billing-ledger` | `BillingService` | ✅ |
| `market-intel` | `StorageKnowledgeService.SaveMarketIntelAsync` / `GetMarketIntelAsync` | ❌ Missing from WIKI diagram |
| `wedge-plans` | `StorageKnowledgeService.SaveWedgePlanAsync` / `GetWedgePlanAsync` | ❌ Missing from WIKI diagram |

The `architectural_blueprint.md` graph at [L37](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md#L37) and the View 4 diagram [L200](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/architectural_blueprint.md#L200) *do* mention `market-intel/` and `wedge-plans/`, but the WIKI's storage schema diagram is missing them.

---

### ❌ Finding 4.7: `scout_prompt.md` — Undocumented Prompt File

**What exists in the file system:** [prompts/scout_prompt.md](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/prompts/scout_prompt.md) (3,635 bytes)

**What the documentation mentions:** Only `drill_prompt.md` and `wedge_prompt.md` are referenced in any documentation or diagram.

**Code check:** The `/scout` handler in [AgentOrchestrator.cs:L234–236](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/AgentOrchestrator.cs#L234-L236) uses a hardcoded inline prompt `"You are a Scout. Summarize these 3 job postings in 2 short, punchy sentences."` — it does *not* load `scout_prompt.md`. This means the file exists but is **unused** by the current code.

---

### ❌ Finding 4.8: `TriggerPayload.cs` Model — Undocumented, Potentially Vestigial

**What exists:** [Models/TriggerPayload.cs](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/Models/TriggerPayload.cs) defines `TriggerPayload` and `TriggerMetadata` records with properties like `trigger_type`, `handoff_document`, `preferred_provider`, `days_since_last_run`, `scout_data_included`.

**Code usage:** No grep results for `TriggerPayload` usage anywhere in the active codebase outside its own file. No documentation references it.

**Impact:** This appears to be either vestigial from an earlier design iteration or scaffolding for the future event-driven handoff system. Either way, its presence adds confusion if not documented.

---

## 5. Startup Notification — Undocumented Background Task

**What the code does:** [Program.cs:L56–87](file:///c:/Users/Amir/Documents/Antigravity-Projects/Drill-Sergeant-Activity-Tracker/DrillSergeantFunctions/Program.cs#L56-L87) launches a fire-and-forget `Task.Run` that waits 5 seconds after host boot, then sends a Telegram message "Hello! Drill Sergeant service setup is complete. The system is online." and logs a billing transaction.

**Documentation coverage:** No documentation or diagram mentions this startup notification behavior. It's a real production side-effect that a new developer would find surprising.

---

## Overall Assessment

> [!WARNING]
> The documentation suite is **architecturally faithful at a high level** — the 3-Agent Triad model, webhook → queue decoupling, and Azure resource topology are all correct in broad strokes. However, at the **method-call and state-transition level**, the diagrams have drifted significantly from the current codebase, particularly around:
> 
> 1. **The morning briefing pipeline** — the most complex feature — has zero diagram coverage
> 2. **TTS fallback chains** and **error recovery states** are entirely invisible
> 3. **BillingService** is a first-class component absent from all structural graphs
> 4. **Timer CRON values** don't match any documented expression
> 5. **5 of 8** `IStorageKnowledgeService` interface methods are undocumented

The documentation reads as if it was written at the "Phase 1" milestone and partially updated for Phase 2 in prose, but the diagrams were never brought forward to reflect the caching, concurrency locking, and multi-provider fallback patterns that the actual `ExecuteMorningBriefingAsync` implementation contains.
