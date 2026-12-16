# 🗄️ Data Forge (`v0.1.0`)

**Zero-NuGet `.NET 10` Universal Sovereign Dataset Curation, Deduplication, PII Scrubbing & Synthetic Data Foundry** — part of the [Ash Forge](https://ash-forge.com) foundry suite by **Barrer Software**.

Prepare, clean, deduplicate, scrub, synthesize, and route sovereign training datasets straight into **Mind Forge**, **Diffusion Forge**, **LoRA Forge**, **Vocal Forge**, **Musical Forge**, and **Video Forge** — 100% locally with zero cloud leakage and zero Python dependency hell.

---

## ✨ What's Inside `v0.1.0`

| Studio Module | Highlights |
| --- | --- |
| **🧬 1. Multi-Format Ingest & Hygiene** | Ingests `.jsonl`/`.ndjson` (ChatML, ShareGPT, Alpaca, DPO, Raw), `.json`, RFC-4180 `.csv`/`.tsv`, `.md`/`.txt`, and source code (`.cs`, `.cpp`, `.py`, `.ts`, `.rs`, `.go`, `.sql`). Automatically generates a verifiable `dataset_card.md`. |
| **🛡️ 2. PII & Secret Scrubber + 64-bit SimHash** | Redacts emails, phones, SSNs, non-loopback IPv4s, Luhn-verified credit cards, OpenAI/GitHub/Google/AWS API keys, Bearer tokens, and PEM private keys; removes exact SHA-256 duplicates, near-duplicates via **64-bit FNV-1a SimHash + POPCNT Hamming distance**, and low-entropy/repetition spam. |
| **🤖 3. Local Synthetic Data Foundry** | Auto-probes local OpenAI-compatible inference servers (`haven.cpp` on `:11436`, `haven-server-cs` on `:18799`, or Ollama) to generate Q&A, DPO (`chosen` + `rejected`), Code, and Media Captions — with a deterministic offline synthesizer fallback. |
| **📁 4. Multi-Modal Media Folder Auditor** | Audits arbitrary mixed folders (images, audio, video, code, text) for exact SHA-256 duplicates, missing `.txt` captions, and recommends the exact Ash Forge destination studio for every asset. |
| **📦 5. Multi-Format Export & 1-Click Forge Handoff** | Deterministic shuffled Train/Eval splits exported to **ChatML**, **ShareGPT**, **Alpaca**, **DPO**, **Raw JSONL**, or **POSIX `ustar` `.tar`**, with 1-click routing straight into any Ash Forge studio workspace. |

---

## 🚀 Quick Start

```bash
dotnet build DataForge.slnx -c Release
dotnet run --project DataForge.Tests/DataForge.Tests.csproj -c Release --no-build

# Headless Web Workbench on http://127.0.0.1:18970
dotnet run --project DataForge.Core/DataForge.Core.csproj -c Release -- serve

# Windows WPF Desktop Studio
dotnet run --project DataForge.App/DataForge.App.csproj -c Release
```

## 📄 License
Dual-licensed under **AGPL-3.0-only** OR **Commercial License** (Barrer Software). See [LICENSE](LICENSE).
