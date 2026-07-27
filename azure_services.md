# Drill Sergeant Activity Tracker - Azure Services & Billing Documentation

This document provides a comprehensive guide to the Azure architecture of the **Drill Sergeant Activity Tracker**, details the billing metrics (including how to avoid charges), and lists methods to manage the services manually or via automated scripts.

---

## 🏗️ Architecture & Component Overview

The application runs as a hybrid serverless/API structure in Azure Swedencentral, orchestrating message flows between Telegram, Azure OpenAI, and an external Text-to-Speech server.

```mermaid
sequenceDiagram
    autonumber
    actor User as You (Telegram App)
    participant Webhook as Azure Function (HTTP Trigger: TelegramWebhook)
    participant Queue as Azure Storage Queue (telegram-messages)
    participant Worker as Azure Function (Queue Trigger: AgentWorkerFunction)
    participant MCP as MCP Server (app-drillsergeant-tts-7626)
    participant Azure as Azure OpenAI / TTS
    
    User->>Webhook: Sends text message (Telegram)
    Note over Webhook: Validate payload, extract chat_id & text
    Webhook->>Queue: Push message JSON to Queue
    Webhook-->>User: Return HTTP 200 OK (Immediate response)
    
    Queue->>Worker: Dequeue message JSON
    
    Worker->>Azure: Call Azure OpenAI (AgentOrchestrator)
    Note over Azure: Check if status command ("hello") -> Return status directly
    Azure-->>Worker: Return LLM response + Tool Call (TTS)
    
    Worker->>MCP: Trigger TTS Engine (via local MCP)
    MCP-->>Worker: Synthesize Audio & Return .wav
    
    Note over Worker: Docker Container executes ffmpeg locally
    Worker->>Worker: Convert .wav to .ogg
    
    Worker->>User: Send Text Transcript (Telegram API)
    Worker->>User: Send .ogg Voice File (Telegram API)
```

---

## 💰 Azure Resource & Billing Analysis

Below is the list of all Azure resources currently provisioned inside your `drill-sergeant-rg` resource group, along with their pricing models:

### 1. Active Services (Suffix: `7626`)
These are the primary components of your running service.

| Resource Name | Type | Billing Pricing Tier (SKU) | Cost Dynamics / Impact |
| :--- | :--- | :--- | :--- |
| **`plan-drillsergeant`** | App Service Plan | `B1` (Basic Plan) / `F1` (Free Fallback) | **~$0.018 / hour** (~$13.00/month). Currently scaled to B1 with `AlwaysOn` enabled for live demo recordings and high-frequency webhook testing. Can be scaled back down to `F1` (€0.00/month) once active interactive testing completes. |
| **`func-drillsergeant-7626`** | Azure Function App | Dedicated (runs on B1/F1 Plan) | Core .NET 10 Isolated Worker orchestrator. Runs inside Linux container. `WEBSITE_RUN_FROM_PACKAGE=1` ensures the zip package is mounted read-only, preventing `wwwroot` DLL file locks during deployment. Runtime pinned to `DOTNET-ISOLATED\|10`. |
| **`app-drillsergeant-tts-7626`** | Web App (TTS Server) | Dedicated (runs on B1/F1 Plan) | Cloud MCP Text-to-Speech Server API. |
| **`crdrillsergeant7626`** | Container Registry | `Basic` SKU | **~€0.16 / day** (~€5.00/month). **This is why you were charged.** The Basic Container Registry has a daily fee regardless of whether it is active or stopped. |
| **`drill-sergeant-resource`** | Azure AI Services (OpenAI) | `S0` (Standard) | **Consumption-based**. You only pay for what you use (per token sent/received). If stopped or inactive, it costs **€0.00**. |
| **`drill-sergeant-speech`** | Cognitive Speech | `F0` (Free) | **€0.00**. Limited free speech synthesis tier. |
| **`stdrillsergeant7626`** | Storage Account | Standard LRS | **Consumption-based**. Extremely cheap (few cents per GB/month for queue and blob storage). |
| **`kv-drillsergeant-7626`** | Key Vault | Standard | **Consumption-based**. Very small transactional charge (fraction of a cent). |
| **`appi-drillsergeant-7626`** | Application Insights | Workspace-Based | **Consumption-based**. Now linked to `law-drillsergeant-7626` (user-owned workspace in `drill-sergeant-rg`). |
| **`law-drillsergeant-7626`** | Log Analytics Workspace | Pay-per-GB | Free tier: 5 GB/month ingestion. Receives app traces + infrastructure diagnostic logs (Key Vault AuditEvent, StorageBlobLogs, StorageQueueLogs). Created to bypass Azure managed resource group deny lock on the default managed workspace. |

### 2. Leftover Services (Suffix: `7936`)
These are old resources left over from a previous setup attempt and are safe to delete or keep stopped.

* **`func-drillsergeant-7936`** (Function App) — Now stopped.
* **`stdrillsergeant7936`** (Storage Account) — Inactive.
* **`kv-drillsergeant-7936`** (Key Vault) — Inactive.

---

## 🛠️ Service Management

To help you manage running charges and maintain control over your student account, we have created an automated PowerShell control script:

### Method 1: Using the `manage-services.ps1` Script (Recommended)
Open a PowerShell prompt at the root of the project:

* **Check Status of all Services:**
  ```powershell
  .\manage-services.ps1 status
  ```
  *This queries Azure and outputs a clean table of the statuses of all function apps, web apps, app plans, and container registries.*

* **Start the Active Services (Function App & TTS Server):**
  ```powershell
  .\manage-services.ps1 start
  ```
  *Starts the active `func-drillsergeant-7626` function app and the `app-drillsergeant-tts-7626` TTS server.*

* **Stop All Services to Prevent Charges:**
  ```powershell
  .\manage-services.ps1 stop
  ```
  *Stops both function apps and the TTS server. Note that the Container Registry still incurs its daily fee unless deleted.*

---

### Method 2: Manual Azure CLI Commands

* **Stop Services:**
  ```bash
  az functionapp stop --name func-drillsergeant-7626 --resource-group drill-sergeant-rg
  az functionapp stop --name func-drillsergeant-7936 --resource-group drill-sergeant-rg
  az webapp stop --name app-drillsergeant-tts-7626 --resource-group drill-sergeant-rg
  ```

* **Start Services:**
  ```bash
  az functionapp start --name func-drillsergeant-7626 --resource-group drill-sergeant-rg
  az webapp start --name app-drillsergeant-tts-7626 --resource-group drill-sergeant-rg
  ```

* **Completely Eliminate Charges:**
  If you are not going to use the tracker for a while, delete the Container Registry:
  ```bash
  az acr delete --name crdrillsergeant7626 --resource-group drill-sergeant-rg --yes
  ```
  *(You can recreate and push the Docker image whenever you want to deploy again).*

---

## 🔧 Infrastructure Diagnostic Settings

Three Azure Diagnostic Settings have been created to route infrastructure logs into `law-drillsergeant-7626`:

| Diagnostic Setting | Source Resource | Table in LAW | Created By |
|:---|:---|:---|:---|
| `kv-to-law-audit` | `kv-drillsergeant-7626` | `AzureDiagnostics` | `enable_infra_diagnostics.sh` |
| `st-blob-to-law` | `stdrillsergeant7626/blobServices/default` | `StorageBlobLogs` | `enable_infra_diagnostics.sh` |
| `st-queue-to-law` | `stdrillsergeant7626/queueServices/default` | `StorageQueueLogs` | `enable_infra_diagnostics.sh` |

Re-run `bash enable_infra_diagnostics.sh` if the workspace is recreated — it is idempotent and safe.

---

## 🔍 Telegram Status Check & Startup Notification

We have added two key features for observability and testing without wasting LLM or TTS credits:

### 1. Startup Notification (Proactive)
When the Azure Function App boots up (starts or restarts), it will check if a `TELEGRAM_CHAT_ID` setting is present in its App Settings. If configured, it will immediately send a greeting message with a billing receipt:
> **"Hello! Drill Sergeant service setup is complete. The system is online."**
> `💸 Transaction Cost: $0.00000000`
> `• Telegram Webhook Compute: $0.000000 (B1 Basic tier allocated)`

### 2. Status Check Command (Reactive)
If you send any of the following text messages to the Telegram bot:
* `/start`, `/help`
* `hello`, `hi`
* `/status`, `/hello`

The service will **bypass OpenAI LLM and TTS audio generation**, responding immediately with a status summary and cost receipt reflecting `B1 Basic tier allocated`.

*You can copy the `Your Telegram Chat ID` value and use it to set the `TELEGRAM_CHAT_ID` app setting in Azure.*
