#!/usr/bin/env bash
# =============================================================================
# enable_infra_diagnostics.sh
# =============================================================================
# Objective: Route Key Vault and Storage Account diagnostic logs to the
# Log Analytics Workspace that backs appi-drillsergeant-7626 so that:
#   - Key Vault audit events  appear in AzureDiagnostics table
#   - Blob / Queue operations appear in StorageBlobLogs / StorageQueueLogs
#
# Run from any shell (bash, zsh, or PowerShell with wsl/git-bash) where
# 'az' is authenticated.  Idempotent — safe to re-run.
# =============================================================================

set -e

# ── Configuration ────────────────────────────────────────────────────────────
RG="${AZURE_RESOURCE_GROUP:-drill-sergeant-rg}"
SUBSCRIPTION_ID="${AZURE_SUBSCRIPTION_ID:?'ERROR: Set AZURE_SUBSCRIPTION_ID environment variable before running this script.'}"
LAW_NAME="${AZURE_LAW_NAME:-law-drillsergeant-7626}"
LAW_ID="/subscriptions/${SUBSCRIPTION_ID}/resourceGroups/${RG}/providers/Microsoft.OperationalInsights/workspaces/${LAW_NAME}"

KV_NAME="kv-drillsergeant-7626"
ST_NAME="stdrillsergeant7626"

echo ""
echo "==================================================================="
echo "  Drill Sergeant — Infrastructure Diagnostic Settings Setup"
echo "==================================================================="
echo "  Subscription : ${SUBSCRIPTION_ID}"
echo "  Resource Grp : ${RG}"
echo "  Log Analytics: ${LAW_ID##*/}"
echo "==================================================================="
echo ""

# ── 1. Key Vault — Audit & All-Logs to Log Analytics ─────────────────────────
echo "[1/5] Enabling Key Vault diagnostic settings..."

KV_ID="/subscriptions/${SUBSCRIPTION_ID}/resourceGroups/${RG}/providers/Microsoft.KeyVault/vaults/${KV_NAME}"

az monitor diagnostic-settings create \
  --name "kv-to-law-audit" \
  --resource "${KV_ID}" \
  --workspace "${LAW_ID}" \
  --logs '[
    {
      "category": "AuditEvent",
      "enabled": true,
      "retentionPolicy": { "enabled": false, "days": 0 }
    },
    {
      "category": "AzurePolicyEvaluationDetails",
      "enabled": true,
      "retentionPolicy": { "enabled": false, "days": 0 }
    }
  ]' \
  --metrics '[
    {
      "category": "AllMetrics",
      "enabled": true,
      "retentionPolicy": { "enabled": false, "days": 0 }
    }
  ]'

echo "  [OK] Key Vault AuditEvent → Log Analytics"
echo ""

# ── 2. Storage Account (Blob Service) → StorageBlobLogs ──────────────────────
echo "[2/5] Enabling Storage Account Blob Service diagnostic settings..."

BLOB_SVC_ID="/subscriptions/${SUBSCRIPTION_ID}/resourceGroups/${RG}/providers/Microsoft.Storage/storageAccounts/${ST_NAME}/blobServices/default"

az monitor diagnostic-settings create \
  --name "st-blob-to-law" \
  --resource "${BLOB_SVC_ID}" \
  --workspace "${LAW_ID}" \
  --logs '[
    {
      "category": "StorageRead",
      "enabled": true,
      "retentionPolicy": { "enabled": false, "days": 0 }
    },
    {
      "category": "StorageWrite",
      "enabled": true,
      "retentionPolicy": { "enabled": false, "days": 0 }
    },
    {
      "category": "StorageDelete",
      "enabled": true,
      "retentionPolicy": { "enabled": false, "days": 0 }
    }
  ]' \
  --metrics '[
    {
      "category": "Transaction",
      "enabled": true,
      "retentionPolicy": { "enabled": false, "days": 0 }
    }
  ]'

echo "  [OK] Storage Blob (StorageRead/Write/Delete) → Log Analytics"
echo ""

# ── 3. Storage Account (Queue Service) → StorageQueueLogs ────────────────────
echo "[3/5] Enabling Storage Account Queue Service diagnostic settings..."

QUEUE_SVC_ID="/subscriptions/${SUBSCRIPTION_ID}/resourceGroups/${RG}/providers/Microsoft.Storage/storageAccounts/${ST_NAME}/queueServices/default"

az monitor diagnostic-settings create \
  --name "st-queue-to-law" \
  --resource "${QUEUE_SVC_ID}" \
  --workspace "${LAW_ID}" \
  --logs '[
    {
      "category": "StorageRead",
      "enabled": true,
      "retentionPolicy": { "enabled": false, "days": 0 }
    },
    {
      "category": "StorageWrite",
      "enabled": true,
      "retentionPolicy": { "enabled": false, "days": 0 }
    },
    {
      "category": "StorageDelete",
      "enabled": true,
      "retentionPolicy": { "enabled": false, "days": 0 }
    }
  ]' \
  --metrics '[
    {
      "category": "Transaction",
      "enabled": true,
      "retentionPolicy": { "enabled": false, "days": 0 }
    }
  ]'

echo "  [OK] Storage Queue (StorageRead/Write/Delete) → Log Analytics"
echo ""

# ── 4. Verify diagnostic settings were created ────────────────────────────────
echo "[4/5] Verifying created diagnostic settings..."

echo ""
echo "--- Key Vault Diagnostic Settings ---"
az monitor diagnostic-settings list \
  --resource "${KV_ID}" \
  --query "[].{name:name, workspace:workspaceId}" \
  -o table

echo ""
echo "--- Storage Blob Diagnostic Settings ---"
az monitor diagnostic-settings list \
  --resource "${BLOB_SVC_ID}" \
  --query "[].{name:name, workspace:workspaceId}" \
  -o table

echo ""
echo "--- Storage Queue Diagnostic Settings ---"
az monitor diagnostic-settings list \
  --resource "${QUEUE_SVC_ID}" \
  --query "[].{name:name, workspace:workspaceId}" \
  -o table

echo ""

# ── 5. Summary ────────────────────────────────────────────────────────────────
echo "[5/5] Setup complete."
echo ""
echo "==================================================================="
echo "  WHAT TO EXPECT IN THE DASHBOARD"
echo "==================================================================="
echo ""
echo "  After 5-10 minutes, the following KQL tables will populate in"
echo "  the Log Analytics workspace backing appi-drillsergeant-7626:"
echo ""
echo "  TABLE              SOURCE                  CARD FILTER"
echo "  -----------------  ----------------------  --------------------------"
echo "  AzureDiagnostics   Key Vault AuditEvent     [kv-drillsergeant-7626]"
echo "  StorageBlobLogs    Blob Read/Write/Delete   [stdrillsergeant7626]"
echo "  StorageQueueLogs   Queue Enqueue/Dequeue    [telegram-messages]"
echo ""
echo "  The dashboard KQL query uses 'union isfuzzy=true' so existing"
echo "  telemetry continues streaming immediately. New infra tables appear"
echo "  automatically — no dashboard restart required."
echo ""
echo "  NOTE: AzureActivity (subscription-level control-plane operations)"
echo "  is always available in Log Analytics without additional settings."
echo "==================================================================="
echo ""
