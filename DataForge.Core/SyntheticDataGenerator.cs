// Copyright (C) 2026 Daniel Elliott / Barrer Software. All rights reserved.
// SPDX-License-Identifier: AGPL-3.0-only OR LicenseRef-DataForge-Commercial

using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace DataForge.Core;

/// <summary>
/// Local Sovereign Synthetic Data Generator:
/// Connects directly to local OpenAI-compatible inference servers (e.g. haven.cpp on :11436
/// or haven-server-cs on :18799) to synthesize verified Q&amp;A, DPO preference pairs, code docs,
/// or media captions — with an offline structured fallback when no local LLM is running.
/// </summary>
public static class SyntheticDataGenerator
{
    public static async Task<(bool Reachable, string Endpoint, string[] Models)> ProbeLocalEndpointAsync(string endpointUrl = "http://127.0.0.1:11436/v1/chat/completions")
    {
        try
        {
            var uri = new Uri(endpointUrl);
            string modelsUrl = $"{uri.Scheme}://{uri.Authority}/v1/models";
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2.5) };
            using var resp = await http.GetAsync(modelsUrl);
            if (!resp.IsSuccessStatusCode) return (false, endpointUrl, Array.Empty<string>());
            string json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var list = new List<string>();
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in data.EnumerateArray())
                    if (item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                        list.Add(id.GetString()!);
            }
            return (true, endpointUrl, list.ToArray());
        }
        catch
        {
            return (false, endpointUrl, Array.Empty<string>());
        }
    }

    public static async Task<SyntheticGenResult> GenerateAsync(SyntheticGenRequest req, CancellationToken ct = default)
    {
        int count = Math.Clamp(req.Count, 1, 40);
        string mode = (req.Mode ?? "qa").Trim().ToLowerInvariant();
        if (mode is not ("qa" or "dpo" or "code" or "caption")) mode = "qa";
        string topic = string.IsNullOrWhiteSpace(req.Topic) ? "Sovereign AI Systems Engineering" : req.Topic.Trim();

        string rawDir = Path.Combine(req.WorkspacePath, "raw");
        Directory.CreateDirectory(rawDir);
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        string outFile = Path.Combine(rawDir, $"synthetic_{mode}_{stamp}.jsonl");

        var generated = new List<DatasetRecord>();
        string engineUsed = "offline-structured-synthesizer";

        // Attempt live local OpenAI-compatible LLM (haven.cpp / Ollama / vLLM) first if reachable
        if (!string.IsNullOrWhiteSpace(req.EndpointUrl))
        {
            var probe = await ProbeLocalEndpointAsync(req.EndpointUrl);
            if (probe.Reachable)
            {
                string modelId = (string.IsNullOrWhiteSpace(req.Model) || req.Model == "default")
                    ? (probe.Models.FirstOrDefault() ?? "default")
                    : req.Model;
                var liveRecs = await TryGenerateViaLocalLlmAsync(req.EndpointUrl, modelId, mode, topic, count, ct);
                if (liveRecs.Count > 0)
                {
                    generated.AddRange(liveRecs);
                    engineUsed = $"local-llm ({modelId})";
                }
            }
        }

        // Offline fallback (ensures Data Forge stays 100% functional air-gapped or during CI)
        if (generated.Count == 0)
        {
            if (!req.AllowOfflineFallback)
                throw new InvalidOperationException($"Local LLM endpoint '{req.EndpointUrl}' is unreachable and offline fallback is disabled.");
            generated.AddRange(GenerateOfflineStructured(mode, topic, count));
        }

        // Write clean JSONL records directly into workspace raw/
        var lines = generated.Select(r => mode == "dpo"
            ? JsonSerializer.Serialize(new { prompt = r.Instruction, chosen = r.Output, rejected = r.Rejected ?? "Low-effort generic response." })
            : JsonSerializer.Serialize(new { instruction = r.Instruction, input = r.Input, output = r.Output, tags = r.Tags }));
        File.WriteAllLines(outFile, lines);

        return new SyntheticGenResult(outFile, mode, engineUsed, generated.Count, generated);
    }

    private static async Task<List<DatasetRecord>> TryGenerateViaLocalLlmAsync(
        string endpointUrl, string modelId, string mode, string topic, int count, CancellationToken ct)
    {
        var results = new List<DatasetRecord>();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(35) };
            string schemaHint = mode == "dpo"
                ? "Return ONLY a JSON array of objects with keys \"prompt\", \"chosen\", \"rejected\"."
                : "Return ONLY a JSON array of objects with keys \"instruction\", \"output\".";

            var body = new
            {
                model = modelId,
                temperature = 0.7,
                max_tokens = Math.Min(2048, count * 220),
                messages = new[]
                {
                    new { role = "system", content = $"You are a sovereign dataset engineer generating high-signal {mode} training pairs. {schemaHint} No markdown fences." },
                    new { role = "user", content = $"Generate {count} distinct, technically accurate {mode} training examples about: {topic}" }
                }
            };

            using var resp = await http.PostAsync(endpointUrl,
                new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"), ct);
            if (!resp.IsSuccessStatusCode) return results;

            string rawJson = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(rawJson);
            string content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";

            int arrStart = content.IndexOf('[');
            int arrEnd = content.LastIndexOf(']');
            if (arrStart >= 0 && arrEnd > arrStart)
            {
                string arrJson = content.Substring(arrStart, arrEnd - arrStart + 1);
                using var arrDoc = JsonDocument.Parse(arrJson);
                if (arrDoc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arrDoc.RootElement.EnumerateArray())
                    {
                        string inst = el.TryGetProperty("instruction", out var p1) ? (p1.GetString() ?? "")
                            : (el.TryGetProperty("prompt", out var p2) ? (p2.GetString() ?? "") : "");
                        string outp = el.TryGetProperty("output", out var p3) ? (p3.GetString() ?? "")
                            : (el.TryGetProperty("chosen", out var p4) ? (p4.GetString() ?? "") : "");
                        string? rej = el.TryGetProperty("rejected", out var p5) ? p5.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(inst) && !string.IsNullOrWhiteSpace(outp))
                            results.Add(BuildRecord(results.Count + 1, mode, inst, outp, rej, "local-llm"));
                    }
                }
            }
        }
        catch { }
        return results;
    }

    private static List<DatasetRecord> GenerateOfflineStructured(string mode, string topic, int count)
    {
        var templates = mode switch
        {
            "dpo" => new (string Inst, string Out, string? Rej)[]
            {
                ($"Explain the core memory and compute tradeoffs when designing {topic}.",
                 $"Effective {topic} minimizes host-to-device memory bandwidth bottlenecks through cache-aligned layouts, zero-copy streaming, and deterministic resource lifecycles rather than hiding latency behind bloated abstraction layers.",
                 $"Just throw more servers and random frameworks at {topic} until it runs."),
                ($"How do you verify numerical stability and prevent silent NaN drift in {topic}?",
                 $"Run automated end-to-end invariant checks on real inputs, inspect binary tensor payloads for NaN/Inf and alignment errors, and validate outputs against deterministic reference tolerances on bare metal.",
                 $"Check if it compiles without errors and ship it immediately without tests."),
                ($"What architectural pitfalls should engineers avoid when scaling {topic}?",
                 $"Avoid unverified third-party dependency chains, synchronous blocking I/O on hot loops, and mixing uncurated duplicate data into evaluation splits.",
                 $"Ignore profiling and optimize everything blindly before measuring bottlenecks."),
                ($"Describe a zero-dependency deployment strategy for {topic}.",
                 $"Package self-contained native binaries with SHA-256 verification manifests, clean OS-native fallbacks, and local configuration isolation so users run cleanly offline.",
                 $"Require users to manually install five runtimes and configure environment variables.")
            },
            "code" => new (string Inst, string Out, string? Rej)[]
            {
                ($"Write a clean zero-allocation span-based helper relevant to {topic}.",
                 $"Use ReadOnlySpan<T> with Vector<float> SIMD accumulation and stackalloc scratch buffers (outside loops) so hot kernels in {topic} execute with zero GC pressure.",
                 null),
                ($"How should binary file headers be validated safely in {topic}?",
                 $"Read fixed-size magic bytes using BinaryPrimitives little-endian readers, bounds-check every tensor/record offset against stream length, and verify full SHA-256 digests before loading.",
                 null),
                ($"Design an async loopback HTTP status check for {topic}.",
                 $"Bind TcpListener to IPAddress.Loopback, enforce strict request body caps, return compact JSON telemetry with cache-control no-store, and propagate CancellationToken cleanly on shutdown.",
                 null),
                ($"Explain how to keep multi-project boundaries decoupled in {topic}.",
                 $"Isolate optional external integrations into standalone class libraries with automated assembly-reference assertions in the test suite so core binaries never leak unwanted runtime dependencies.",
                 null)
            },
            "caption" => new (string Inst, string Out, string? Rej)[]
            {
                ($"Generate a detailed visual & lighting training caption for {topic}.",
                 $"High-contrast crisp studio composition depicting {topic}, sharp focus, balanced obsidian and cyan rim lighting, clean framing, zero motion blur.",
                 null),
                ($"Generate a temporal motion & camera caption for {topic}.",
                 $"Smooth 16fps dolly push-in showcasing {topic}, stable horizon, crisp detail retention across frames, subtle volumetric atmosphere.",
                 null),
                ($"Generate an acoustic & production caption for {topic}.",
                 $"48 kHz wide-stereo master featuring {topic}, tight transient punch, -16 LUFS dynamic headroom, natural human pocket timing, zero clipping.",
                 null)
            },
            _ => new (string Inst, string Out, string? Rej)[]
            {
                ($"What are the fundamental design principles behind {topic}?",
                 $"Designing {topic} well centers on transparent data pipelines, measurable performance on real hardware, strict format verification, and keeping full ownership on local user systems.",
                 null),
                ($"How do you benchmark and validate improvements in {topic}?",
                 $"Establish reproducible test fixtures, measure latency/throughput and quality scores before and after each change, and verify zero regressions across edge cases.",
                 null),
                ($"What common data hygiene bugs degrade quality in {topic}?",
                 $"Exact and near-duplicate records, leaked credentials or PII, truncated samples, and imbalanced splits silently skew model outputs unless scrubbed before training.",
                 null),
                ($"How should outputs from {topic} be packaged for long-term portability?",
                 $"Export open, self-describing binary formats with embedded metadata headers, explicit quantization descriptors, and verifiable SHA-256 checksums.",
                 null)
            }
        };

        var list = new List<DatasetRecord>(count);
        for (int i = 0; i < count; i++)
        {
            var tpl = templates[i % templates.Length];
            string suffix = i >= templates.Length ? $" (variant #{i + 1})" : "";
            list.Add(BuildRecord(i + 1, mode, tpl.Inst + suffix, tpl.Out, tpl.Rej, "offline-synth"));
        }
        return list;
    }

    private static DatasetRecord BuildRecord(int idx, string mode, string inst, string outp, string? rej, string tag)
    {
        string combined = string.Join('\n', new[] { inst, outp, rej }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var (q, ent, rep, tok, lang) = DatasetQualityEngine.Evaluate(combined, mode);
        return new DatasetRecord(
            Id: $"syn_{idx:D4}",
            SourceFile: $"synthetic_{mode}.jsonl",
            Modality: mode,
            Instruction: inst,
            Input: "",
            Output: outp,
            Rejected: rej,
            CombinedText: combined,
            Tags: new[] { "synthetic", tag, mode },
            TokenEstimate: tok,
            QualityScore: q,
            EntropyBits: ent,
            RepetitionRatio: rep,
            LanguageHint: lang,
            PiiRedactions: 0,
            ExactSha256: DeduplicationEngine.ComputeNormalizedSha256(combined),
            SimHash64: DeduplicationEngine.ComputeSimHash64(combined));
    }
}
