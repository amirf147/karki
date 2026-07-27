# Lessons Learned: Local HTTPS & Custom Domain Trust Resolution

## 1. Context & Objective

To eliminate `localhost:5000` from demo recordings and establish a production-grade appearance, the local observability dashboard was configured to run on a custom internal domain (`https://drillsergeant.internal`) over standard HTTPS (Port 443). The objective was to achieve a pure, trusted padlock icon across all browsers without triggering security warnings or requiring manual bypass clicks.

---

## 2. The Challenge

Standard web browsers strictly enforce TLS/SSL validation. When serving traffic locally over a custom domain mapped in the Windows `hosts` file (`127.0.0.1 drillsergeant.internal`), browsers refuse to trust self-signed certificates unless the issuing Certificate Authority (CA) is explicitly present in the browser's trusted root store.

The primary complication stems from **browser trust store architecture divergence**:

* **Chromium Browsers (Chrome, Edge):** Use the OS-level Windows System Certificate Store (`Cert:\LocalMachine\Root`).
* **Gecko/NSS Browsers (Firefox, Waterfox, Zen):** Use an isolated, internal Network Security Services (NSS) certificate database by default, ignoring the OS certificate store.

---

## 3. Problem & Root Cause Analysis

### Attempt 1: PowerShell `New-SelfSignedCertificate`

A self-signed certificate was generated via PowerShell and imported into `Cert:\LocalMachine\Root`.

* **Result in Edge/Chrome:** Trusted immediately with a valid padlock.
* **Result in Firefox/Waterfox/Zen:** Failed with `SEC_ERROR_UNKNOWN_ISSUER` or forced an "Accept Risk and Continue" prompt.

### Root Cause 1: Lack of CA Basic Constraints (`CA: TRUE`)

Even when enabling `security.enterprise_roots.enabled` in Firefox (which forces Firefox to inspect the Windows store), Firefox strictly rejects certificates from the OS store unless they explicitly contain the `Basic Constraints: CA: TRUE` extension. PowerShell’s default `New-SelfSignedCertificate` creates an end-entity (leaf) certificate rather than a Root CA, causing Firefox to ignore it.

### Root Cause 2: Manual Server Exceptions Leave Visual Artifacts

Adding a manual "Security Exception" inside Firefox bypasses the blocking page, but Firefox attaches a permanent yellow warning badge (`🔒⚠️`) to the URL padlock, failing the aesthetic requirement.

### Root Cause 3: Certificate Manager Import Mismatches

* Importing an end-entity `cert.pem` directly into Firefox **Certificate Manager → Authorities** throws:
`"This is not a certificate authority certificate, so it can't be imported into the certificate authority list."`
* Importing `cert.pem` into **Your Certificates** throws:
`"This personal certificate can't be installed because you do not own the corresponding private key..."`

---

## 4. Fixes & Solution Architecture

```
                               ┌─────────────────────────────────────────┐
                               │             mkcert -install             │
                               └────────────────────┬────────────────────┘
                                                    │
                           ┌────────────────────────┴────────────────────────┐
                           ▼                                                 ▼
            [ Windows System Cert Store ]                              [ Firefox NSS Database ]
             (Trusted by Chrome / Edge)                              (Trusted by Firefox / Zen)
                           │                                                 │
                           └────────────────────────┬────────────────────────┘
                                                    │
                                                    ▼
                                     [ Generates rootCA.pem ]
                                                    │
                                                    ▼
                       [ Signs cert.pem / key.pem for drillsergeant.internal ]
```

1. **Local Root CA Generation (`mkcert`):**
Adopted `mkcert` (`winget install FiloSottile.mkcert`) to automate proper X.509 v3 certificate hierarchy creation.
```powershell
mkcert -install
```
This created a local Root CA containing `Basic Constraints: CA: TRUE` and automatically registered it into both the Windows System Store and Firefox’s NSS database.

2. **Domain Certificate Signing:**
Generated explicit domain certificates bound to `drillsergeant.internal`:
```powershell
mkcert -cert-file cert.pem -key-file key.pem drillsergeant.internal
```

3. **Manual Root Import (Firefox Fallback):**
For isolated Firefox profiles, retrieved the Root CA path (`mkcert -CAROOT`) and manually imported `rootCA.pem` under **Firefox Settings → Certificates → Authorities** with **"Trust this CA to identify websites"** checked.

4. **Cleanup Stale Exceptions:**
Removed all existing manual server exceptions from **Certificate Manager → Servers** to allow full CA chain verification.

5. **Python Server Port & Context Wrapping:**
Configured `dashboard_server.py` using modern `ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)` bound to elevated Port `443`:
```python
context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
context.load_cert_chain(certfile="cert.pem", keyfile="key.pem")
httpd.socket = context.wrap_socket(httpd.socket, server_side=True)
```

---

## 5. Key Takeaways & Engineering Standards

* **Never Rely on Manual Exceptions for Demos:** Manually adding a security exception in browsers leaves visual warning indicators (`🔒⚠️`). A valid local Root CA must be generated to achieve clean green/trusted status.
* **Understand Store Propagation:** Chromium and Gecko browsers evaluate trust differently. Always test custom local domains in both engine families (Chrome/Edge vs. Firefox/Zen) to verify true store propagation.
* **Strict Git Hygiene (`.gitignore`):** Because `mkcert` creates a local Root CA, any leaked `rootCA-key.pem` or domain `.key`/`.pem` file could allow an attacker to sign fraudulent certificates on your machine. **All `.pem`, `.key`, and `.pfx` files must remain strictly excluded from source control:**
```text
# .gitignore
*.pem
*.key
*.pfx
```
* **Post-Project Cleanup:** Once the development cycle or demo recording is complete, run `mkcert -uninstall` to purge the local CA from all system and browser stores, restoring default OS trust parameters.
