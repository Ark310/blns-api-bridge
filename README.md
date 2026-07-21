# ApiBridge — .NET front door for the BLNS adjudication engine

A thin **ASP.NET Core (.NET 8) reverse proxy** that sits in front of the Python
BLNS adjudication engine (FastAPI on `127.0.0.1:8000`). The Python engine stays
**localhost-only**; this bridge is the part that other machines / IIS expose.
It forwards requests unchanged, so the request/response contract is identical to
the engine's.

```
caller ──► ApiBridge (.NET, IIS)  ──localhost──►  Python engine (127.0.0.1:8000)
           auth + HTTPS + access                   adjudication + Ollama + Chroma
```

## Proxied endpoints
`GET /health`, `GET /corpus/stats`, `GET /search`, `POST /adjudicate`,
`POST /adjudicate/hybrid` — same payloads as the engine (single object **or** a
list/batch). See the engine's Swagger at `http://127.0.0.1:8000/docs` for shapes.

## Configuration (`appsettings.json`)
- `PythonEngine:BaseUrl` — where the engine listens (default `http://127.0.0.1:8000`).
- `Bridge:ApiKey` — if set, callers must send a matching `X-API-Key` header; the
  bridge also forwards that header to the engine. Empty = no auth (local testing only).

## Prereq: run the Python engine as a localhost service
In production the engine should run unattended as a **localhost-only Windows
service** (Task Scheduler, binds `127.0.0.1:8000`). From the Python project, in an
**elevated** PowerShell:
```powershell
powershell -ExecutionPolicy Bypass -File scripts\install_service.ps1
```
This registers "BLNS Adjudication Engine" to start at boot as SYSTEM and auto-restart.
Uninstall with `scripts\uninstall_service.ps1`. For ad-hoc dev runs you can instead
just run `powershell scripts\run_api.ps1`.

## Run locally (dev)
Prereq: the Python engine is running (service above, or `scripts\run_api.ps1`) and
reachable at `PythonEngine:BaseUrl`.

```powershell
cd "C:\path\to\Desktop\ApiBridge Project"
dotnet run
```
Note the printed URL (e.g. `http://localhost:5xxx`), then hit `GET /health`.
Override the listen address with `--urls`, e.g. `dotnet run --urls http://0.0.0.0:8080`.

## Deploy to IIS
1. Install the **.NET 8 Hosting Bundle** on the IIS server (ASP.NET Core Module v2).
2. Publish:
   ```powershell
   dotnet publish -c Release -o .\publish
   ```
   (this generates a `web.config` for IIS automatically.)
3. Create an IIS site/app pointing at the `publish` folder; set the App Pool to
   **"No Managed Code"** (ASP.NET Core runs out-of-process/in-process via ANCM).
4. Make sure the IIS server can reach the engine at `PythonEngine:BaseUrl`
   (if the engine is on another box, that box must allow the bridge's IP).

## Security — read before exposing
- **Set `Bridge:ApiKey`** to a strong secret before the site is reachable beyond
  your own machine.
- **Use HTTPS** (bind an HTTPS certificate in IIS). Adjudication payloads contain
  counterparty **PII** — never send them over plain HTTP across a network.
- **Internet exposure needs a compliance sign-off** — PII crosses the network.
  Prefer internal/VPN access; restrict source IPs at the firewall.
- The bridge does **not log request/response bodies**, and `Microsoft.AspNetCore`
  logging is set to `Warning` so request query strings (which can contain names)
  are not written to logs. Keep it that way.

## Notes
- Long timeout (20 min) is set on the engine HttpClient because LLM/batch calls
  are slow; large batches can take minutes.
- This project is separate from the Python engine repo; version it independently
  if you want.
