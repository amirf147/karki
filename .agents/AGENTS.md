# Project Rules & Customizations for Drill Sergeant Activity Tracker

## Azure Deployment Timer Strategy
When executing `deploy.ps1` or checking Azure Function App deployment status:
- **First Timer**: Set a **120-second (2-minute)** timer (`DurationSeconds=120`) using the `schedule` tool for the initial deployment check to allow Azure package extraction and endpoint initialization without burning context tokens.
- **Subsequent Timers**: Set **30-second** timers (`DurationSeconds=30`) for any follow-up status polling if needed.
