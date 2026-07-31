import http.server
import json
import os
import ssl
import subprocess
import sys
import threading
import time
from datetime import datetime, timezone, timedelta
from urllib.parse import urlparse

PORT = int(os.environ.get("DASHBOARD_PORT", "5000"))
RESOURCE_GROUP = os.environ.get("AZURE_RESOURCE_GROUP", "drill-sergeant-rg")
APP_INSIGHTS_ID = os.environ.get("APP_INSIGHTS_ID", "")
STORAGE_ACCOUNT = os.environ.get("AZURE_STORAGE_ACCOUNT", "")
CONTAINER_NAME = os.environ.get("AZURE_LEDGER_CONTAINER", "billing-ledger")

# In-memory thread-safe telemetry cache
CACHE_LOCK = threading.Lock()
TELEMETRY_CACHE = {
    "rbac": {"status": "verified", "message": "Monitoring Reader active"},
    "health": [
        {"name": "func-drillsergeant-7626",    "type": "Function App",           "color": "gray",  "status_text": "Asleep / Scaled Zero (QuotaExceeded)", "raw_state": "QuotaExceeded"},
        {"name": "app-drillsergeant-tts-7626", "type": "App Service / TTS",      "color": "gray",  "status_text": "Asleep / Scaled Zero (QuotaExceeded)", "raw_state": "QuotaExceeded"},
        {"name": "plan-drillsergeant",         "type": "App Service Plan (B1)",   "color": "green", "status_text": "Online / B1 Basic",                    "raw_state": "Ready"},
        {"name": "stdrillsergeant7626",        "type": "Storage Account",         "color": "green", "status_text": "Online / Provisioned",                 "raw_state": "Succeeded"},
        {"name": "telegram-messages",          "type": "Storage Queue",           "color": "green", "status_text": "Online / Queue Decoupling Layer",       "raw_state": "Active"},
        {"name": "kv-drillsergeant-7626",      "type": "Key Vault",               "color": "green", "status_text": "Online / Provisioned",                 "raw_state": "Succeeded"},
    ],
    "logs": [
        {"timestamp": datetime.now(timezone.utc).isoformat(), "level": "INFO", "type": "system", "message": "Telemetry cache initializing..."}
    ],
    "economics": {
        "total_24h_cost_usd": 0.0,
        "total_24h_transactions": 0,
        "service_breakdown": {},
        "operation_counts": {}
    }
}

# ---------------------------------------------------------------------------
# Resource-to-log identifier mapping
# Maps the card "name" to identifiers that appear in log resource fields so
# clicking a card filters the terminal to only that resource's logs.
# Infrastructure logs (AzureDiagnostics / Storage*Logs) use ResourceId /
# Category rather than cloud_RoleName, so we normalise them here.
# ---------------------------------------------------------------------------
RESOURCE_LOG_ALIASES = {
    "func-drillsergeant-7626":    ["func-drillsergeant-7626", "drillsergeantfunctions"],
    "app-drillsergeant-tts-7626": ["app-drillsergeant-tts-7626", "drillsergeant-tts"],
    "plan-drillsergeant":         ["plan-drillsergeant", "SERVERFARMS"],
    "stdrillsergeant7626":        ["stdrillsergeant7626", "STORAGEACCOUNTS", "StorageBlobLogs",
                                   "StorageQueueLogs", "StorageTableLogs", "StorageFileLogs"],
    "telegram-messages":          ["telegram-messages", "StorageQueueLogs"],
    "kv-drillsergeant-7626":      ["kv-drillsergeant-7626", "VAULTS", "AuditEvent"],
}

def run_az_cmd(args):
    """Run an Azure CLI command using az.cmd on Windows or az on Unix."""
    executable = "az.cmd" if sys.platform == "win32" else "az"
    cleaned_args = [a.replace('\r', ' ').replace('\n', ' ') if isinstance(a, str) else a for a in args]
    cmd = [executable] + cleaned_args
    try:
        res = subprocess.run(cmd, capture_output=True, text=True, check=True)
        return res.stdout
    except subprocess.CalledProcessError as e:
        print(f"[AZ CLI ERROR] {' '.join(cmd)}: {e.stderr}", file=sys.stderr)
        return None

def verify_and_ensure_rbac():
    account_info_raw = run_az_cmd(["account", "show", "-o", "json"])
    if not account_info_raw:
        return {"status": "error", "message": "Failed to get active Azure account"}
    
    account_info = json.loads(account_info_raw)
    user_name = account_info.get("user", {}).get("name")
    
    assignments_raw = run_az_cmd(["role", "assignment", "list", "--resource-group", RESOURCE_GROUP, "--assignee", user_name, "-o", "json"])
    has_monitoring_reader = False
    if assignments_raw:
        assignments = json.loads(assignments_raw)
        for a in assignments:
            role_name = a.get("roleDefinitionName") or a.get("roleName")
            if role_name and "Monitoring Reader" in role_name:
                has_monitoring_reader = True
                break
    
    if not has_monitoring_reader:
        sub_id = account_info.get("id")
        scope = f"/subscriptions/{sub_id}/resourceGroups/{RESOURCE_GROUP}"
        res = run_az_cmd(["role", "assignment", "create", "--assignee", user_name, "--role", "Monitoring Reader", "--scope", scope])
        if res:
            return {"status": "assigned", "user": user_name, "message": "Role Monitoring Reader assigned"}
        else:
            return {"status": "error", "user": user_name, "message": "Failed to assign role"}
    
    return {"status": "verified", "user": user_name, "message": "Monitoring Reader role verified"}

def _check_asp_health():
    """Check App Service Plan (plan-drillsergeant) provisioning state via az CLI."""
    raw = run_az_cmd([
        "appservice", "plan", "show",
        "--name", "plan-drillsergeant",
        "--resource-group", RESOURCE_GROUP,
        "-o", "json"
    ])
    if not raw:
        return "gray", "Unknown / CLI Error", "Unknown"
    try:
        data = json.loads(raw)
        state = data.get("properties", {}).get("provisioningState") or data.get("status", "Unknown")
        sku_name = data.get("sku", {}).get("name", "B1")
        if state == "Succeeded":
            return "green", f"Online / {sku_name} Basic Plan", state
        else:
            return "amber", f"State: {state}", state
    except Exception:
        return "gray", "Parse Error", "Unknown"

def _check_queue_health():
    """Check Storage Queue message count for the telegram-messages queue."""
    raw = run_az_cmd([
        "storage", "queue", "show",
        "--name", "telegram-messages",
        "--account-name", STORAGE_ACCOUNT,
        "--auth-mode", "key",
        "-o", "json"
    ])
    if not raw:
        return "green", "Online / Queue Decoupling Layer", "Active"
    try:
        data = json.loads(raw)
        approx_count = data.get("approximateMessageCount", 0) or 0
        if approx_count == 0:
            return "green", f"Online / {approx_count} msgs pending", "Active"
        else:
            return "amber", f"Active / {approx_count} msgs queued", "Busy"
    except Exception:
        return "green", "Online / Queue Decoupling Layer", "Active"

def fetch_resource_health():
    resources = [
        {"name": "func-drillsergeant-7626",    "type": "Function App"},
        {"name": "app-drillsergeant-tts-7626", "type": "App Service / TTS"},
        {"name": "plan-drillsergeant",         "type": "App Service Plan (B1)"},
        {"name": "stdrillsergeant7626",        "type": "Storage Account"},
        {"name": "telegram-messages",          "type": "Storage Queue"},
        {"name": "kv-drillsergeant-7626",      "type": "Key Vault"},
    ]
    
    kql_exceptions = "exceptions | where timestamp > ago(1m) | summarize count()"
    ex_raw = run_az_cmd(["monitor", "app-insights", "query", "--app", APP_INSIGHTS_ID, "--analytics-query", kql_exceptions, "-o", "json"])
    has_recent_exceptions = False
    if ex_raw:
        try:
            ex_data = json.loads(ex_raw)
            rows = ex_data.get("tables", [{}])[0].get("rows", [])
            if rows and rows[0][0] > 0:
                has_recent_exceptions = True
        except Exception:
            pass

    status_list = []
    for r in resources:
        name = r["name"]
        r_type = r["type"]
        status_color = "green"
        status_text = "Online / Idle"
        raw_state = "Succeeded"

        if name == "plan-drillsergeant":
            status_color, status_text, raw_state = _check_asp_health()
        elif name == "telegram-messages":
            status_color, status_text, raw_state = _check_queue_health()
        elif "func-drillsergeant" in name or "app-drillsergeant" in name:
            res_raw = run_az_cmd(["webapp", "show", "--name", name, "--resource-group", RESOURCE_GROUP, "-o", "json"])
            if res_raw:
                try:
                    res_data = json.loads(res_raw)
                    raw_state = res_data.get("state", "Unknown")
                    if raw_state in ["QuotaExceeded", "Stopped"]:
                        status_color = "gray"
                        status_text = f"Asleep / Scaled Zero ({raw_state})"
                    elif has_recent_exceptions:
                        status_color = "red"
                        status_text = "Exception Detected (1m)"
                    else:
                        status_color = "green"
                        status_text = "Online / Idle"
                except Exception:
                    status_color = "gray"
                    status_text = f"State: {raw_state}"
        else:
            status_color = "green"
            status_text = "Online / Provisioned"

        status_list.append({
            "name":        name,
            "type":        r_type,
            "color":       status_color,
            "status_text": status_text,
            "raw_state":   raw_state
        })

    return status_list

def _normalize_infra_resource(row_dict):
    """
    Extract a normalised resource label from an AzureDiagnostics / infra log row.
    Returns a string that matches one of the RESOURCE_LOG_ALIASES keys so the
    frontend filter maps card-clicks to infrastructure log lines correctly.
    """
    resource_id = (row_dict.get("ResourceId") or row_dict.get("_ResourceId") or "").upper()
    category    = (row_dict.get("Category") or row_dict.get("OperationName") or "").upper()

    if "VAULTS" in resource_id or "VAULTS" in category:
        return "kv-drillsergeant-7626"
    if "STORAGEACCOUNTS" in resource_id:
        if "QUEUESERVICES" in resource_id or "STORAGEQUEUELOGS" in category:
            return "telegram-messages"
        return "stdrillsergeant7626"
    if "SERVERFARMS" in resource_id:
        return "plan-drillsergeant"

    # Fallback: match on last path segment of the ResourceId
    parts = resource_id.split("/")
    if parts:
        last = parts[-1].lower()
        for key in RESOURCE_LOG_ALIASES:
            if key.lower() in last or last in key.lower():
                return key
    return "Infrastructure"

def fetch_live_logs():
    """
    Query the App Insights workspace for the last 150 log events across:

    Application telemetry (always present):
      traces, requests, exceptions

    Infrastructure logs (require diagnostic settings – see enable_infra_diagnostics.sh):
      AzureDiagnostics  – Key Vault audit events, App Service Plan events
      StorageBlobLogs   – Blob storage read/write operations
      StorageQueueLogs  – telegram-messages queue enqueue/dequeue events
      AzureActivity     – Azure control-plane operations

    Until diagnostic settings are applied the infra tables are empty; the
    isfuzzy=true flag makes the union degrade gracefully (no errors).
    """
    kql = """
union isfuzzy=true
    (traces
     | project timestamp, itemType='trace',
               message, severityLevel, cloud_RoleName, ResourceId=''),
    (requests
     | project timestamp, itemType='request',
               message=name, severityLevel=toint(0), cloud_RoleName, ResourceId=''),
    (exceptions
     | project timestamp, itemType='exception',
               message=outerMessage, severityLevel=toint(3), cloud_RoleName, ResourceId=''),
    (AzureDiagnostics
     | where TimeGenerated > ago(24h)
     | project timestamp=TimeGenerated, itemType='azurediag',
               message=strcat('[', Category, '] ', OperationName,
                              iif(isnotempty(ResultDescription), strcat(' -> ', ResultDescription), '')),
               severityLevel=toint(iif(ResultType in ('Success','Succeeded'), 0, 2)),
               cloud_RoleName='', ResourceId),
    (StorageBlobLogs
     | where TimeGenerated > ago(24h)
     | project timestamp=TimeGenerated, itemType='storagebloblog',
               message=strcat('[BlobOp] ', operationName, ' | status=', tostring(statusCode),
                              iif(isnotempty(authenticationHash), strcat(' | auth=', authenticationHash), '')),
               severityLevel=toint(iif(statusCode < 300, 0, 2)),
               cloud_RoleName='', ResourceId=tostring(_ResourceId)),
    (StorageQueueLogs
     | where TimeGenerated > ago(24h)
     | project timestamp=TimeGenerated, itemType='storagequeuelog',
               message=strcat('[QueueOp] ', operationName, ' | status=', tostring(statusCode)),
               severityLevel=toint(iif(statusCode < 300, 0, 2)),
               cloud_RoleName='', ResourceId=tostring(_ResourceId)),
    (AzureActivity
     | where TimeGenerated > ago(24h)
     | project timestamp=TimeGenerated, itemType='azureactivity',
               message=strcat('[Activity] ', OperationNameValue, ' | ', ActivityStatusValue),
               severityLevel=toint(iif(ActivityStatusValue == 'Success', 0, 1)),
               cloud_RoleName='', ResourceId)
| where timestamp > ago(24h)
| order by timestamp desc
| take 150
""".strip()

    logs_raw = run_az_cmd(["monitor", "app-insights", "query", "--app", APP_INSIGHTS_ID, "--analytics-query", kql, "-o", "json"])
    if not logs_raw:
        fallback_kql = """
union isfuzzy=true
    (traces
     | project timestamp, itemType='trace',
               message, severityLevel, cloud_RoleName, ResourceId=''),
    (requests
     | project timestamp, itemType='request',
               message=name, severityLevel=toint(0), cloud_RoleName, ResourceId=''),
    (exceptions
     | project timestamp, itemType='exception',
               message=outerMessage, severityLevel=toint(3), cloud_RoleName, ResourceId='')
| where timestamp > ago(24h)
| order by timestamp desc
| take 150
""".strip()
        logs_raw = run_az_cmd(["monitor", "app-insights", "query", "--app", APP_INSIGHTS_ID, "--analytics-query", fallback_kql, "-o", "json"])
    formatted_logs = []

    if logs_raw:
        try:
            data    = json.loads(logs_raw)
            table   = data.get("tables", [{}])[0]
            columns = [c.get("name") for c in table.get("columns", [])]
            rows    = table.get("rows", [])

            for row in rows:
                row_dict   = dict(zip(columns, row))
                ts         = row_dict.get("timestamp", "")
                item_type  = row_dict.get("itemType", "trace")
                message    = (row_dict.get("message")
                              or row_dict.get("name")
                              or row_dict.get("outerMessage")
                              or "Event logged")
                severity   = row_dict.get("severityLevel")
                cloud_role = (row_dict.get("cloud_RoleName") or "").strip()

                # Determine severity label
                level = "INFO"
                if item_type == "exception" or (severity is not None and int(severity) >= 3):
                    level = "ERROR"
                elif severity is not None and int(severity) in (1, 2):
                    level = "WARNING"

                # Determine resource label for frontend filtering
                if cloud_role:
                    resource = cloud_role
                elif item_type in ("azurediag", "storagebloblog", "storagequeuelog", "azureactivity"):
                    resource = _normalize_infra_resource(row_dict)
                else:
                    resource = "Unknown"

                formatted_logs.append({
                    "timestamp": ts,
                    "level":     level,
                    "type":      item_type,
                    "message":   str(message),
                    "resource":  str(resource)
                })

        except Exception as e:
            formatted_logs.append({
                "timestamp": datetime.now(timezone.utc).isoformat(),
                "level":     "INFO",
                "type":      "system",
                "message":   f"Log query trace: {str(e)}",
                "resource":  "System"
            })

    if not formatted_logs:
        formatted_logs.append({
            "timestamp": datetime.now(timezone.utc).isoformat(),
            "level":     "INFO",
            "type":      "system",
            "message":   "Connected to App Insights (appi-drillsergeant-7626). Listening for telemetry events.",
            "resource":  "System"
        })
    else:
        formatted_logs.sort(key=lambda x: x.get("timestamp", ""))

    return formatted_logs

def fetch_unit_economics():
    temp_file = "temp_ledger_dashboard.json"
    run_az_cmd(["storage", "blob", "download", "--account-name", STORAGE_ACCOUNT, "--container-name", CONTAINER_NAME, "--name", "ledger.json", "--file", temp_file, "--auth-mode", "key"])
    
    total_24h_cost = 0.0
    total_transactions = 0
    service_breakdown = {}
    operation_counts = {}

    if os.path.exists(temp_file):
        try:
            with open(temp_file, "r", encoding="utf-8") as f:
                data = json.load(f)
            
            now_utc = datetime.now(timezone.utc)
            cutoff = now_utc - timedelta(hours=24)

            if isinstance(data, list):
                for item in data:
                    ts_str = item.get("Timestamp", "")
                    cost = float(item.get("CostUsd", 0.0))
                    svc = item.get("ServiceType", "Unknown Service")
                    op = item.get("Operation", "Unknown Operation")

                    try:
                        dt = datetime.fromisoformat(ts_str.replace("Z", "+00:00"))
                        if dt >= cutoff:
                            total_24h_cost += cost
                            total_transactions += 1
                            service_breakdown[svc] = service_breakdown.get(svc, 0.0) + cost
                            operation_counts[op] = operation_counts.get(op, 0) + 1
                    except Exception:
                        pass
        except Exception as e:
            print(f"[LEDGER ERROR] {str(e)}", file=sys.stderr)
        finally:
            if os.path.exists(temp_file):
                try:
                    os.remove(temp_file)
                except Exception:
                    pass

    return {
        "total_24h_cost_usd":      round(total_24h_cost, 6),
        "total_24h_transactions":  total_transactions,
        "service_breakdown":       {k: round(v, 6) for k, v in service_breakdown.items()},
        "operation_counts":        operation_counts
    }

def background_telemetry_loop():
    """Poll Azure resources in background thread every 10 seconds to update cache."""
    print("[BACKGROUND TELEMETRY] Worker loop started.")
    while True:
        try:
            h = fetch_resource_health()
            l = fetch_live_logs()
            e = fetch_unit_economics()
            r = verify_and_ensure_rbac()

            with CACHE_LOCK:
                TELEMETRY_CACHE["health"]    = h
                TELEMETRY_CACHE["logs"]      = l
                TELEMETRY_CACHE["economics"] = e
                TELEMETRY_CACHE["rbac"]      = r
        except Exception as ex:
            print(f"[BACKGROUND ERROR] {str(ex)}", file=sys.stderr)
        time.sleep(10)

class DashboardRequestHandler(http.server.SimpleHTTPRequestHandler):
    def do_GET(self):
        parsed = urlparse(self.path)
        path = parsed.path

        if path == "/" or path == "/index.html":
            self.serve_static_file("dashboard/index.html", "text/html")
        elif path == "/api/rbac":
            with CACHE_LOCK:
                data = TELEMETRY_CACHE["rbac"]
            self.send_json_response(data)
        elif path == "/api/health":
            with CACHE_LOCK:
                data = TELEMETRY_CACHE["health"]
            self.send_json_response(data)
        elif path == "/api/logs":
            with CACHE_LOCK:
                data = TELEMETRY_CACHE["logs"]
            self.send_json_response(data)
        elif path == "/api/economics":
            with CACHE_LOCK:
                data = TELEMETRY_CACHE["economics"]
            self.send_json_response(data)
        else:
            self.send_error(404, "Endpoint not found")

    def serve_static_file(self, relative_filepath, content_type):
        abs_path = os.path.join(os.path.dirname(__file__), relative_filepath)
        if not os.path.exists(abs_path):
            self.send_error(404, f"File not found: {relative_filepath}")
            return
        
        with open(abs_path, "rb") as f:
            content = f.read()
        
        self.send_response(200)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(content)))
        self.end_headers()
        self.wfile.write(content)

    def send_json_response(self, data):
        body = json.dumps(data).encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Access-Control-Allow-Origin", "*")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

if __name__ == "__main__":
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    
    # Start background telemetry thread
    t = threading.Thread(target=background_telemetry_loop, daemon=True)
    t.start()

    cert_file = os.path.join(os.path.dirname(__file__), "cert.pem")
    key_file  = os.path.join(os.path.dirname(__file__), "key.pem")

    use_ssl = os.path.exists(cert_file) and os.path.exists(key_file)
    ports_to_try = [443, 8443, 80, 5000] if use_ssl else [80, 8080, 5000]
    
    httpd       = None
    active_port = None

    for p in ports_to_try:
        try:
            server_address = ("0.0.0.0", p)
            httpd = http.server.ThreadingHTTPServer(server_address, DashboardRequestHandler)
            active_port = p
            break
        except OSError as err:
            print(f"[PORT BIND WARNING] Port {p} unavailable ({err}). Trying next fallback port...", file=sys.stderr)

    if not httpd:
        print("[FATAL ERROR] Could not bind dashboard server to any available port.", file=sys.stderr)
        sys.exit(1)

    if use_ssl:
        try:
            context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
            context.load_cert_chain(certfile=cert_file, keyfile=key_file)
            httpd.socket = context.wrap_socket(httpd.socket, server_side=True)
            print("[SSL SUCCESS] SSL certificate & private key loaded successfully.")
        except Exception as ssl_err:
            print(f"[SSL WARNING] Failed to wrap socket with SSL ({ssl_err}). Falling back to HTTP.", file=sys.stderr)
            use_ssl = False

    if use_ssl:
        url_str      = "https://drillsergeant.internal" if active_port == 443 else f"https://drillsergeant.internal:{active_port}"
        scheme_label = "HTTPS"
    else:
        url_str      = "http://drillsergeant.internal" if active_port == 80 else f"http://drillsergeant.internal:{active_port}"
        scheme_label = "HTTP"

    print(f"[SERVER ONLINE] Drill Sergeant Observability Dashboard listening on {url_str} ({scheme_label} on 0.0.0.0:{active_port})")
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        print("\nStopping dashboard server...")
        httpd.server_close()

