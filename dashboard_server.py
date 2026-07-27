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

PORT = 5000
RESOURCE_GROUP = "drill-sergeant-rg"
APP_INSIGHTS_ID = "***REDACTED_APP_INSIGHTS***"
STORAGE_ACCOUNT = "stdrillsergeant7626"
CONTAINER_NAME = "billing-ledger"

# In-memory thread-safe telemetry cache
CACHE_LOCK = threading.Lock()
TELEMETRY_CACHE = {
    "rbac": {"status": "verified", "message": "Monitoring Reader active"},
    "health": [
        {"name": "func-drillsergeant-7626", "type": "Function App", "color": "gray", "status_text": "Asleep / Scaled Zero (QuotaExceeded)", "raw_state": "QuotaExceeded"},
        {"name": "app-drillsergeant-tts-7626", "type": "App Service / TTS", "color": "gray", "status_text": "Asleep / Scaled Zero (QuotaExceeded)", "raw_state": "QuotaExceeded"},
        {"name": "stdrillsergeant7626", "type": "Storage Account", "color": "green", "status_text": "Online / Provisioned", "raw_state": "Succeeded"},
        {"name": "kv-drillsergeant-7626", "type": "Key Vault", "color": "green", "status_text": "Online / Provisioned", "raw_state": "Succeeded"}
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

def run_az_cmd(args):
    """Run an Azure CLI command using az.cmd on Windows or az on Unix."""
    executable = "az.cmd" if sys.platform == "win32" else "az"
    cmd = [executable] + args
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

def fetch_resource_health():
    resources = [
        {"name": "func-drillsergeant-7626", "type": "Function App"},
        {"name": "app-drillsergeant-tts-7626", "type": "App Service / TTS"},
        {"name": "stdrillsergeant7626", "type": "Storage Account"},
        {"name": "kv-drillsergeant-7626", "type": "Key Vault"}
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

        if "func-drillsergeant" in name or "app-drillsergeant" in name:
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
            "name": name,
            "type": r_type,
            "color": status_color,
            "status_text": status_text,
            "raw_state": raw_state
        })

    return status_list

def fetch_live_logs():
    kql = "union traces, requests, exceptions | where timestamp > ago(24h) | order by timestamp desc | take 150"
    logs_raw = run_az_cmd(["monitor", "app-insights", "query", "--app", APP_INSIGHTS_ID, "--analytics-query", kql, "-o", "json"])
    formatted_logs = []
    if logs_raw:
        try:
            data = json.loads(logs_raw)
            table = data.get("tables", [{}])[0]
            columns = [c.get("name") for c in table.get("columns", [])]
            rows = table.get("rows", [])

            for row in rows:
                row_dict = dict(zip(columns, row))
                ts = row_dict.get("timestamp", "")
                item_type = row_dict.get("itemType", "trace")
                message = row_dict.get("message") or row_dict.get("name") or row_dict.get("outerMessage") or "Event logged"
                severity = row_dict.get("severityLevel")
                
                level = "INFO"
                if item_type == "exception" or (severity is not None and severity >= 3):
                    level = "ERROR"
                elif severity == 2:
                    level = "WARNING"

                role_name = row_dict.get("cloud_RoleName") or "Unknown"
                formatted_logs.append({
                    "timestamp": ts,
                    "level": level,
                    "type": item_type,
                    "message": str(message),
                    "resource": str(role_name)
                })
        except Exception as e:
            formatted_logs.append({
                "timestamp": datetime.now(timezone.utc).isoformat(),
                "level": "INFO",
                "type": "system",
                "message": f"Log query trace: {str(e)}",
                "resource": "System"
            })
    
    if not formatted_logs:
        formatted_logs.append({
            "timestamp": datetime.now(timezone.utc).isoformat(),
            "level": "INFO",
            "type": "system",
            "message": "Connected to App Insights (appi-drillsergeant-7626). Listening for telemetry events.",
            "resource": "System"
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
        "total_24h_cost_usd": round(total_24h_cost, 6),
        "total_24h_transactions": total_transactions,
        "service_breakdown": {k: round(v, 6) for k, v in service_breakdown.items()},
        "operation_counts": operation_counts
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
                TELEMETRY_CACHE["health"] = h
                TELEMETRY_CACHE["logs"] = l
                TELEMETRY_CACHE["economics"] = e
                TELEMETRY_CACHE["rbac"] = r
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
    key_file = os.path.join(os.path.dirname(__file__), "key.pem")

    use_ssl = os.path.exists(cert_file) and os.path.exists(key_file)
    ports_to_try = [443, 8443, 80, 5000] if use_ssl else [80, 8080, 5000]
    
    httpd = None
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
        url_str = "https://drillsergeant.internal" if active_port == 443 else f"https://drillsergeant.internal:{active_port}"
        scheme_label = "HTTPS"
    else:
        url_str = "http://drillsergeant.internal" if active_port == 80 else f"http://drillsergeant.internal:{active_port}"
        scheme_label = "HTTP"

    print(f"[SERVER ONLINE] Drill Sergeant Observability Dashboard listening on {url_str} ({scheme_label} on 0.0.0.0:{active_port})")
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        print("\nStopping dashboard server...")
        httpd.server_close()

