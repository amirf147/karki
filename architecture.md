```mermaid
sequenceDiagram
    autonumber
    actor User as You (Telegram App)
    participant Webhook as Azure Function (HTTP Trigger)
    participant Queue as Azure Storage Queue
    participant Worker as Azure Function (Queue Trigger)
    participant MCP as MCP Server (ngrok/local)
    participant Azure as Azure OpenAI / TTS
    
    User->>Webhook: Sends text message via Telegram
    Note over Webhook: Validate payload, extract chat_id & text
    Webhook->>Queue: Push message JSON to Queue
    Webhook-->>User: Return HTTP 200 OK (Immediate)
    
    Note over Worker: Triggered automatically by new message
    Queue->>Worker: Dequeue message JSON
    
    Worker->>Azure: Call Azure OpenAI (AgentOrchestrator)
    Azure-->>Worker: Return LLM response + Tool Call (TTS)
    
    Worker->>MCP: Trigger TTS Engine (via local MCP)
    MCP-->>Worker: Synthesize Audio & Return .wav
    
    Note over Worker: Docker Container executes ffmpeg locally
    Worker->>Worker: Convert .wav to .ogg
    
    Worker->>User: Send Text Transcript (Telegram API)
    Worker->>User: Send .ogg Voice File (Telegram API)
    Note over Worker: Delete temp .wav/.ogg files
```