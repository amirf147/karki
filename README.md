# 🛡️ Kärki (Serverless 3-Agent System)

> **What does "Kärki" mean?**
> It is a Finnish word meaning tip, point, or spearhead. When someone is *kärjessä*, they are in the lead or at the front of the pack. The name does double duty: it represents the "sharp end that opens something" (our Tactical Wedge Strategist) and "the leading position" we aim to achieve.

Welcome to **Kärki**—a production-grade, 100% serverless 3-Agent autonomous system built in C# .NET 10 on Azure App Services and Azure Functions.

It combines live RSS job-board market intelligence (Agent 2), candidate profile resume analysis and CTO strategy formulation (Agent 3), and aggressive vocal debriefing (Agent 1) delivered directly to Telegram via text and native OGG OPUS voice notes.

---

## 📚 Master Documentation & Resources

- 📖 **[Master System Wiki (WIKI.md)](WIKI.md)** — Comprehensive architecture, setup, and operations manual.
- 📐 **[Architectural Blueprint (architectural_blueprint.md)](architectural_blueprint.md)** — Structural, state lifecycle, sequence, and deployment views (Mermaid.js).
- 🎬 **[Video Demo Script & Production Guide (DEMO_SCRIPT.md)](DEMO_SCRIPT.md)** — Timecoded 60-second video demo script, exact code line cutaway guide, and visual direction.
- 📊 **[Observability & Unit Economics (OBSERVABILITY_AND_LOGGING.md)](OBSERVABILITY_AND_LOGGING.md)** — Real-time ledger micro-costs and ACR flat fee baseline framework.
- 🧠 **[Lessons Learned (architecture_lessons_learned.md)](architecture_lessons_learned.md)** — Documented architectural challenges and resolution patterns.

---

## 🏗️ System Architecture

```mermaid
graph TD
    TelegramUser([Telegram Client / Mobile Device]) <-->|HTTPS Webhook| WebhookFunc["TelegramWebhookFunction (C# Azure Function)"]
    WebhookFunc -->|Enqueue Base64 Payload| StorageQueue[("Azure Queue Storage: telegram-messages")]
    StorageQueue -->|QueueTrigger| AgentWorker["AgentWorkerFunction (Queue Consumer)"]
    AgentWorker --> AgentOrchestrator["AgentOrchestrator (3-Agent Pipeline)"]
    
    subgraph "3-Agent Triad Pipeline"
        AgentOrchestrator -->|1. Fetch Tech Intel| Agent2["Agent 2: Horizon Scanner (RSS Scout)"]
        AgentOrchestrator -->|2. Generate Strategy| Agent3["Agent 3: Tactical Wedge (Azure OpenAI)"]
        AgentOrchestrator -->|3. Synthesize Vocal Brief| Agent1["Agent 1: Drill Sergeant (Azure OpenAI)"]
    end
    
    AgentOrchestrator <-->|Persist State & Snapshots| BlobStorage[("Azure Blob Storage: user-state / candidate-profile / wedge-plans")]
    AgentOrchestrator -->|Synthesize Voice| MCPTTS["MCP TTS Container Engine (ASP.NET Core)"]
    MCPTTS -->|In-Container FFmpeg| TelegramService["TelegramService (sendVoice)"]
    TelegramService -->|Deliver Text + OGG Voice Note| TelegramUser
```

---

## ⚡ Key Highlights

1. **Queue-Decoupled Webhook Ingestion**: Webhooks return `<50ms` `200 OK` by pushing Base64 payloads into Azure Storage Queues, preventing webhook retry storms and cold-start timeouts.
2. **Cold-Start Stateful Resilience**: Ephemeral serverless compute memory wipes are solved by persisting user state, candidate profiles, and market intel to Azure Blob Storage containers (`user-state`, `candidate-profile`, `market-intel`, `wedge-plans`).
3. **In-Container Edge Transcoding**: Bundled Linux `ffmpeg` binary automatically transcodes `.wav` speech into native Telegram `.ogg` OPUS audio notes on the fly.
4. **Hybrid Unit Economics Engine**: Real-time financial ledger tracking LLM tokens, Queue ops, Blob ops, TTS chars, and ACR Basic SKU baseline fees down to micro-cents via `/costs`.
5. **Zero-Trust Security**: Authenticates with Azure Blob Storage and Key Vault using **Managed Identity (`DefaultAzureCredential`)** without hardcoded connection strings or secrets.
6. **Autonomous Morning Briefing**: Serverless Timer Trigger (`TimerTrigger("0 0 4 * * *")`) generates and dispatches daily briefing reports and voice notes at 04:00 AM UTC.
7. **Local Observability Dashboard**: Real-time hacker-style telemetry web dashboard running at `http://localhost:5000` backed by Application Insights KQL queries, RBAC verification, resource traffic lights, and Blob Storage ledger tickers.

---

## 📊 Local Observability Dashboard (`http://localhost:5000`)

The project includes a lightweight, real-time local web dashboard for live monitoring and portfolio demonstrations:

- **Hacker/Terminal Aesthetic**: Dark-themed UI displaying real-time infrastructure state, live logs, and financial telemetry.
- **Resource Traffic Lights**: Live health indicators for core Azure resources (`func-drillsergeant-7626`, `app-drillsergeant-tts-7626`, Storage Account, Key Vault).
- **Live Log Stream**: Direct KQL telemetry stream from Application Insights (`appi-drillsergeant-7626`) with severity filtering (INFO, WARN, ERR).
- **24-Hour Unit Economics Ticker**: Real-time spend ticker reading directly from `billing-ledger/ledger.json` in Azure Blob Storage (`stdrillsergeant7626`).
- **RBAC Verification**: Automatically verifies and assigns `Monitoring Reader` role on Azure resource group `drill-sergeant-rg`.

### Launching the Dashboard

```powershell
python dashboard_server.py
```

Then open your browser to **[http://localhost:5000](http://localhost:5000)**.

---

## 🎮 Interactive Telegram Commands

The Telegram interface includes persistent reply buttons:

| Command | Icon | Description |
| :--- | :--- | :--- |
| `/morning` | 🌅 | Triggers or retrieves today's autonomous morning briefing & voice note |
| `/wedge` | 🎯 | Formulates a 3-part CTO technical strategy against live market intel |
| `/scout` | 📡 | Scrapes and summarizes the latest tech market job postings |
| `/costs` | 💳 | Displays real-time 24-hour and cumulative cost ledger breakdown |
| `/speak` | 🔊 | Synthesizes and plays the last generated vocal script as an audio note |

---

## 🚀 One-Command Deployment

Deploy the compiled solution directly to Azure Function App `func-drillsergeant-7626`:

```powershell
.\deploy.ps1
```

This automated PowerShell deployment script:
- Compiles the solution in `Release` mode.
- Enforces Linux container pathing and sets `chmod +x` permissions on `binaries/ffmpeg`.
- Packages `publish.zip` entry-by-entry.
- Pushes the bundle to Azure Function App using Run-From-Package deployment.

