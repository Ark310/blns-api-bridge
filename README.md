# BLNS API Bridge: a .NET 8 front door for a localhost LLM engine

> A thin ASP.NET Core 8 reverse proxy, hosted in IIS, that let other machines call the
> [BLNS sanctions-screening engine](https://github.com/Ark310/blns-sanctions-screening-rag) while the
> Python/LLM engine itself stayed bound to `127.0.0.1`. Explicit route allow-list, optional
> constant-time API key, long timeouts for LLM calls, and no body logging.

![C#](https://img.shields.io/badge/C%23-.NET%208-512BD4?logo=dotnet&logoColor=white)
![ASP.NET Core](https://img.shields.io/badge/ASP.NET%20Core-minimal%20API-512BD4)
![IIS](https://img.shields.io/badge/hosted%20in-IIS%20(ANCM%20v2)-0078D4)
![Status](https://img.shields.io/badge/status-retired-lightgrey)
![License](https://img.shields.io/badge/license-MIT-blue)
![Built with Claude Code](https://img.shields.io/badge/Built%20with-Claude%20Code-D97757?logo=anthropic&logoColor=white)

<!-- showcase:banner:start -->
> 🧭 Part of **Abdul Raqeeb Khatri's portfolio**: [📂 Hub](https://github.com/Ark310/portfolio) · [🌐 Site](https://portfolio.khatris.ca) · [💼 Experience](https://github.com/Ark310/experience)
<!-- showcase:banner:end -->

> **Part of the BLNS story.** This bridge fronted the R&D (a proof of concept) in
> **[blns-sanctions-screening-rag](https://github.com/Ark310/blns-sanctions-screening-rag)** from July to
> October 2026. When the R&D became its production-ready version,
> **[ClearScreen](https://github.com/Ark310/clearscreen)**, the bridge was **replaced by Caddy behind
> Cloudflare** (HTTPS with an origin certificate, mandatory per-client API keys). It is kept here as a
> small, self-contained example of the pattern.

---

## Overview

The adjudication engine was a FastAPI service with a local LLM (Ollama) and a vector store on one
Windows machine with an 8 GB GPU. Its payloads carry screening data (names, dates of birth, addresses),
so the engine was hard-pinned to `127.0.0.1:8000` and never listened on the network.

Other machines still needed to call it, and the machine already ran IIS. The bridge is the part IIS
exposes:

- It forwards **only the routes it names**, and only to the engine's loopback address.
- It can require an `X-API-Key` header before anything reaches the engine.
- It waits long enough for slow LLM calls (20 minutes), and turns upstream failures into clean
  `502` / `504` answers.
- It never logs request or response bodies, and keeps ASP.NET Core's own logging at `Warning` so query
  strings (which can contain names) stay out of the logs.

The request and response contract is the engine's own: the bridge copies the query string, JSON body
and API key through unchanged and returns the engine's status code and content.

<!-- showcase:why-impact:start -->
## 💡 Why I Built It

A screening engine that runs a local LLM on personal data should never listen on the network itself,
yet other machines still had to call it. The machine already ran IIS, so the smallest safe answer was a
thin .NET front door that forwards only named routes to the engine on loopback.

## 📈 Impact

- Kept the Python/LLM engine bound to `127.0.0.1` for its whole life (July to October 2026), with every reachable route listed explicitly in 111 lines of C#.
- Carried the engine through 16 redeploys between 28 Sep and 5 Oct as the gate pipelines and the six-model bake-off were added, with a backup of the deployed build before each one.
- Its limits (manual route edits, an optional key) shaped the product's replacement: Caddy behind Cloudflare with mandatory per-client API keys in ClearScreen.

`.NET 8 · IIS` · `16 redeploys` · `26 allow-listed routes`
<!-- showcase:why-impact:end -->

## Features

- **Explicit allow-list.** Every proxied route is a `MapGet` / `MapPost` line. Nothing else is
  reachable, so a new engine endpoint is invisible until it is added here on purpose.
- **Optional API key.** When `Bridge:ApiKey` is set, the middleware compares `X-API-Key` with
  `CryptographicOperations.FixedTimeEquals` (no timing side channel) and returns `401` otherwise. The
  header is also forwarded, so the engine can enforce its own key.
- **LLM-friendly timeouts.** A named `HttpClient` with a 20-minute timeout. Batch adjudications on a
  local GPU can take minutes.
- **Clear failure modes.** Engine timeout gives `504 Upstream adjudication engine timed out.`;
  engine down gives `502 Cannot reach the adjudication engine.`.
- **No PII in logs.** Bodies are never logged; `Microsoft.AspNetCore` logging is at `Warning`.
- **IIS in-process hosting** through the ASP.NET Core Module v2 and a "No Managed Code" app pool.

## Tech Stack

| Layer | Technology |
|---|---|
| Language / runtime | C# 12, .NET 8 (`Microsoft.NET.Sdk.Web`, nullable, implicit usings) |
| Web | ASP.NET Core minimal APIs, `IHttpClientFactory` |
| Hosting | IIS with the .NET 8 Hosting Bundle (ANCM v2, in-process) |
| Downstream | [blns-sanctions-screening-rag](https://github.com/Ark310/blns-sanctions-screening-rag): FastAPI on `127.0.0.1:8000`, Ollama, Chroma / SQLite |

## Architecture

```mermaid
flowchart LR
    C[Caller on the LAN<br/>Swagger, test scripts, other apps] -->|HTTP / HTTPS<br/>optional X-API-Key| I

    subgraph Host["Windows host (one machine)"]
        I[IIS site<br/>ApiBridge, ASP.NET Core 8] -->|allow-listed routes only<br/>http://127.0.0.1:8000| E[BLNS engine<br/>FastAPI / uvicorn<br/>localhost-only scheduled task]
        E --> O[Ollama<br/>127.0.0.1:11434]
        E --> D[(Chroma / SQLite<br/>on disk)]
    end
```

| Request | Bridge does | Engine sees |
|---|---|---|
| `POST /adjudicate/fastv4.4` with a JSON body | key check, then forward | the same path, body and key |
| `GET /search?q=...` | key check, then forward | the same query string |
| `POST /anything-else` | `404` from ASP.NET Core routing | nothing |
| engine slower than 20 min | `504` | (request cancelled) |
| engine not running | `502` | nothing |

## Proxied routes (final version, 5 Oct 2026)

| Group | Routes |
|---|---|
| Read-only | `GET /health`, `GET /corpus/stats`, `GET /search` |
| Original pipelines | `POST /adjudicate`, `/adjudicate/fast`, `/adjudicate/hybrid` |
| Gate pipelines | `POST /adjudicate/fastv2`, `fastv3`, `fastv4`, `fastv4.1` ... `fastv4.5` |
| Model tests | `POST /adjudicate/modeltest/` + `qwen3-4b-thinking`, `deepseek-r1-8b`, `gpt-oss-20b`, `gpt-oss-20b-high`, `qwen3-30b-a3b-thinking`, `modified-prompt-gpt-oss-20b`, `qwen3-8b`, `modified-prompt-qwen3-8b`, `fast5-gpt-oss-20b-low`, `fast5-qwen3-8b-nothink`, `fast5v2-gpt-oss-20b-low`, `pattern-gpt-oss-20b` |

The engine retired `/adjudicate/hybrid` on 6 Aug, so that route had become a harmless dead entry.
The engine's later `/whitelist/*` and `/match/*` routes (22 Oct) were never added here.

## Getting Started

You need the .NET 8 SDK, and the engine from
[blns-sanctions-screening-rag](https://github.com/Ark310/blns-sanctions-screening-rag) running on
`127.0.0.1:8000` (`scripts\run_api.ps1`, or `scripts\install_service.ps1` for a boot-time service).

```powershell
git clone https://github.com/Ark310/blns-api-bridge.git
cd blns-api-bridge
dotnet run                                   # prints a URL such as http://localhost:5201
curl.exe http://localhost:5201/health
```

### Deploy to IIS

1. Install the **.NET 8 Hosting Bundle** on the server.
2. Publish: `dotnet publish -c Release -o C:\path\to\ApiBridge` (this also writes the IIS `web.config`).
3. In IIS, create a site (for example `ApiBridge`) pointing at that folder, with an app pool set to
   **No Managed Code**. Bind it to `https://YOUR_BRIDGE_HOST` with a certificate.
4. Put the production settings next to the published files (see below) and restart the site.

Back up the deployed folder before each republish. That habit is how the later versions of
`Program.cs` in this history survived.

## Configuration

`appsettings.json` ships with auth **off** for local testing. For anything reachable from another
machine, use a production file such as [`docs/appsettings.Production.example.json`](docs/appsettings.Production.example.json):

```json
{
  "PythonEngine": { "BaseUrl": "http://127.0.0.1:8000" },
  "Bridge": { "ApiKey": "YOUR_BRIDGE_API_KEY_HERE" },
  "Logging": { "LogLevel": { "Default": "Information", "Microsoft.AspNetCore": "Warning" } },
  "AllowedHosts": "YOUR_BRIDGE_HOST"
}
```

| Setting | Meaning |
|---|---|
| `PythonEngine:BaseUrl` | Where the engine listens. Keep it on loopback. |
| `Bridge:ApiKey` | Empty = no auth (local testing only). Set a long random value before exposure, and keep it out of git (environment variable `Bridge__ApiKey` or a file excluded by `.gitignore`). |
| `Logging:LogLevel:Microsoft.AspNetCore` | Keep at `Warning`, so request lines with names are not logged. |

**Before any exposure beyond the machine:** set the API key, bind HTTPS, restrict source IPs at the
firewall, and get compliance sign-off, because the payloads contain personal data.

## Project Journey

| Date | Step |
|---|---|
| 21 Jul 2026 | Project scaffolded; appsettings with the engine URL and an optional key; deployment and security notes ([docs/deploy-notes.md](docs/deploy-notes.md)). |
| 22 Jul | The proxy itself: allow-listed routes, constant-time key check, 20-minute timeout, 502/504 mapping. Published to IIS and checked end to end at about 51–54 s per adjudication. |
| 28 Sep – 1 Oct | Each new gate pipeline in the engine (`fastv2` to `fastv4.5`) got a route here, with a republish and a backup of the deployed build every time (8 releases). |
| 2 Oct | The model bake-off: one route per local model and prompt variant, added and redeployed seven times in one day as each test ran. |
| 5 Oct | Last change: the `pattern-gpt-oss-20b` model test. 16 redeploys between 28 Sep and 5 Oct in total. |
| Nov 2026 | The engine was rebuilt as ClearScreen. HTTPS, keys and routing moved to **Caddy + Cloudflare** in front of the product's own API, and this bridge was retired. |

**What it taught.** Keeping the LLM engine off the network was easy to get right and cheap to keep:
one allow-list, one key check, one timeout. What did not scale was the manual part. Every new engine
endpoint needed a code change, a publish and an IIS restart. And because the API key was optional,
every deployed build kept it empty, on a plain-HTTP binding: fine for a proof of concept inside one
network, not for clients. The
product fixed both by putting a standard reverse proxy (Caddy) and Cloudflare in front, and by making
per-client API keys mandatory in the application itself.

*History note:* the source folder was never under git. The history here is rebuilt from file
modification times. The `Program.cs` versions from 2 to 5 Oct come from the pre-deploy backups taken
before each republish. Between 28 Sep and 1 Oct only the deployed builds were backed up, so those
eight route additions arrive in one commit dated 2 Oct.

## 🤖 Built with AI

The bridge was written with **Claude Code** in July 2026 as part of the BLNS engine's deployment
plan (the transcripts of those July sessions are no longer on disk; the work is known from the
project's saved notes and file dates). The later route additions were made during the engine's
Claude Code sessions in late September and October.

| Metric | Value |
|---|---|
| Commits | 13 (12 dated snapshot commits + 1 portfolio commit) |
| Date span | 21 Jul 2026 → 5 Oct 2026 |
| Lines of C# | 111 (`Program.cs`) |
| Tests | none (a thin proxy; verified end to end against the engine) |

Designed and built by Abdul Raqeeb Khatri, with Claude Code and Codex as AI pair-programmers.

## License

MIT. See [LICENSE](LICENSE). Copyright (c) 2026 Abdul Raqeeb Khatri.

<!-- showcase:footer:start -->
---

<p align="center"><a href="https://github.com/Ark310/portfolio">← Back to the portfolio hub</a> · <a href="https://portfolio.khatris.ca">Interactive site</a> · <a href="https://github.com/Ark310/experience">Experience</a></p>

**Related projects:** [ClearScreen (pseudonym)](https://github.com/Ark310/clearscreen) · [BLNS: Sanctions Screening R&D](https://github.com/Ark310/blns-sanctions-screening-rag) · [Local LLM Setup](https://github.com/Ark310/local-llm-setup)
<!-- showcase:footer:end -->
