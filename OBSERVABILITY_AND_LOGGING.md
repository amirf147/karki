# Observability & Logging

This document outlines the methodologies implemented within the Tactical Agentic Activity Tracker to guarantee total system visibility, track precise cloud unit economics, and resolve execution bottlenecks.

---

## 1. The Cost Logging Framework

To prevent unexpected budget exhaustion during automated multi-agent deployments, a custom, high-precision `BillingService` (`IBillingService.cs`) was engineered to capture transactional economics in real-time.

The system tracks resource utilization across six granular dimensions:
1. **Azure OpenAI (LLM)**: Token consumption (input/output) priced at $0.00000015 and $0.00000060 respectively.
2. **Azure Cognitive Speech (TTS)**: Character serialization usage (for tracking against the 500k free monthly characters tier).
3. **Gemini Sadachbia Engine (TTS)**: Request invocations (Free Tier).
4. **Azure Blob Storage**: Blob upload and SAS read operations (Micro-costed at $0.000005/op for uploads, $0.0000004/op for reads).
5. **Azure Queue Storage**: `telegram-messages` Enqueue/Dequeue operations ($0.00000004/op).
6. **Telegram Webhook Compute**: Function App executions (Tracking against the 1M free F1 executions).

### Real-Time Ledger Implementation
Every major orchestrator checkpoint within `AgentOrchestrator.cs` commits a `LedgerTransaction` to an immutable `ledger.json` blob housed within the `billing-ledger` container in `stdrillsergeant7626`.

Users can retrieve an instantaneous calculation of these economics by sending `/costs` via Telegram. The orchestrator intercepts this, bypassing the LLM, and triggers `_billingService.GetCostSummaryAsync()` to return a 24-hour and cumulative cost breakdown directly to the chat client.

---

## 2. Hot-Path vs. Cold-Path Architecture

During early multi-agent testing loops, a severe architectural flaw triggered an 89% spike in free-tier storage container operations within a single billing cycle. 

### The Flaw: Chatty Infrastructure
The system attempted to guarantee execution safety by invoking `await containerClient.CreateIfNotExistsAsync()` directly inside the active runtime execution path (the "Hot Path"). Every TTS request or logging transaction spawned an unnecessary HTTP validation handshake against Azure Storage to confirm container presence.

### The Resolution
The architecture was refactored to treat resource initialization as a static, explicit deployment step ("Cold Path"). Container assertions were removed from the `BlobStorageService` and `BillingService` hot paths. Infrastructure is now pre-provisioned via `az storage container create` prior to code deployment. This flatlined operational validation metrics to absolute zero.

---

## 3. Agent-First Observability

During the development sprints inside the Antigravity IDE, agentic intelligence required robust telemetry streams to diagnose transient, cloud-native execution failures. The integration of Application Insights and Log Analytics provided the necessary debugging signals.

* **Surfacing 409 Storage Conflicts:** When attempting to upload raw `.wav` blobs for Telegram dispatch, Application Insights flagged HTTP `409 PublicAccessNotPermitted` errors. This allowed the developer and agent to immediately identify that modern Azure storage containers explicitly reject anonymous `PublicAccessType.Blob` uploads. This led directly to the implementation of the `BlobSasBuilder` architecture.
* **Cold Start Delays & Timeouts:** Log Analytics streams revealed that processing LLM loops synchronously within `TelegramWebhookFunction.cs` was dangerously close to hitting the Telegram API's strict webhook timeout thresholds when Azure Functions experienced "Cold Starts" from an idle state. This telemetry data drove the fundamental architectural shift to an asynchronous `telegram-messages` queue trigger decoupled model.
