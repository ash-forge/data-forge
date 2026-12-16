// Copyright (C) 2026 Daniel Elliott / Barrer Software. All rights reserved.
// SPDX-License-Identifier: AGPL-3.0-only OR LicenseRef-DataForge-Commercial

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DataForge.Core;

/// <summary>
/// Universal Multi-Format Dataset Ingestor, Hygiene Foundry &amp; Multi-Modal Folder Auditor.
/// Supports JSONL/NDJSON (ChatML, ShareGPT, Alpaca, DPO, Raw), JSON, RFC-4180 CSV/TSV,
/// Markdown/Text chunking, source code extraction, and multi-modal media folder auditing.
/// </summary>
public static class MultiFormatIngestor
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static readonly HashSet<string> SupportedTextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jsonl", ".ndjson", ".json", ".csv", ".tsv", ".txt", ".md",
        ".cs", ".cpp", ".hpp", ".c", ".h", ".py", ".ts", ".js", ".rs", ".go", ".sql", ".ps1", ".xaml"
    };

    private static readonly HashSet<string> CodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".cpp", ".hpp", ".c", ".h", ".py", ".ts", ".js", ".rs", ".go", ".sql", ".ps1", ".xaml"
    };

    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".bmp" };
    private static readonly HashSet<string> AudioExts = new(StringComparer.OrdinalIgnoreCase) { ".wav", ".mp3", ".m4a", ".flac", ".ogg", ".opus", ".aac", ".wma" };
    private static readonly HashSet<string> VideoExts = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".gif", ".vfclip" };

    public static (string WorkspacePath, int SeededFiles) SeedStarterWorkspace(string workspacePath)
    {
        string rawDir = Path.Combine(workspacePath, "raw");
        Directory.CreateDirectory(rawDir);

        // 1. Mixed ChatML + Alpaca + DPO JSONL with planted duplicates, spam & fake PII so Hygiene Engine shines immediately!
        string jsonl = string.Join('\n', new[]
        {
            JsonSerializer.Serialize(new { instruction = "Explain zero-copy MemoryMappedFile loading for 400GB GGUF weights in .NET 10.", output = "Using System.IO.MemoryMappedFiles lets Mind Forge map 400GB GGUF headers and individual tensor slices directly from virtual address space without reading full model buffers into RAM, keeping startup under 300ms." }),
            JsonSerializer.Serialize(new { instruction = "Explain zero-copy MemoryMappedFile loading for 400GB GGUF weights in .NET 10.", output = "Using System.IO.MemoryMappedFiles lets Mind Forge map 400GB GGUF headers and individual tensor slices directly from virtual address space without reading full model buffers into RAM, keeping startup under 300ms." }), // Exact duplicate!
            JsonSerializer.Serialize(new { instruction = "Explain zero-copy MemoryMappedFile loading for 400GB GGUF models in .NET 10.", output = "Using System.IO.MemoryMappedFiles lets Mind Forge map 400GB GGUF headers and individual tensor slices directly from virtual address space without reading full model buffers into RAM, keeping startup under 300ms." }), // Near duplicate (SimHash)!
            JsonSerializer.Serialize(new { prompt = "How should a self-hosted voice model handle 24 kHz audio normalization?", chosen = "Normalize input stems to -16 LUFS integrated loudness with a -1 dBFS true-peak ceiling, trim leading silence with raised-cosine fades, and preserve natural vocal breath dynamics.", rejected = "Just boost volume by +20dB until it clips and drop the sample rate to 8 kHz." }),
            JsonSerializer.Serialize(new { prompt = "Contact support@example.com or call 555-867-5309 using key sk-testsecretkey1234567890abcdef from 192.168.1.42 for cluster access.", output = "Never hardcode credentials, emails, phone numbers, or private keys inside training corpora; scrub them automatically with Data Forge before exporting." }),
            JsonSerializer.Serialize(new { text = "spam spam spam spam spam spam spam spam spam spam spam spam spam spam spam spam spam spam spam spam" }), // Degenerate repetition spam!
            JsonSerializer.Serialize(new { messages = new[] { new { role = "user", content = "Why use 3D Causal VAE FP16 .vflat caches for video DiT training?" }, new { role = "assistant", content = "Pre-encoding video clips into FP16 .vflat 3D causal latents eliminates repeated H.264 decoding bottlenecks during training and cuts disk I/O by over 25x." } } })
        });
        File.WriteAllText(Path.Combine(rawDir, "ash_forge_starter.jsonl"), jsonl);

        // 2. CSV dataset sample
        string csv = """
instruction,input,output
"Summarize 2-Hand 2-Foot drum biomechanics","Musical Forge","A physical human drummer has two hands and two feet, so realistic drum models enforce zero 3-hand simultaneous collisions, natural 4-9ms pocket jitter, and dynamic snare ghost notes."
"Explain Rectified Flow ODE sampling","Diffusion & Video","Rectified Flow learns straight velocity paths v_theta(z_t, t) = z_1 - z_0 so a 2nd-order Heun ODE sampler synthesizes crisp outputs in 8 to 16 steps."
""";
        File.WriteAllText(Path.Combine(rawDir, "foundry_concepts.csv"), csv);

        // 3. Markdown technical doc sample
        string md = """
# Sovereign Local AI Architecture

Running clean-room zero-NuGet .NET 10 studios alongside native C++20 inference backends lets builders own their entire data, training, evaluation, and deployment pipeline on local hardware.

## Why Dataset Hygiene Matters

Even a 10% duplicate rate or leaked API tokens inside raw logs causes memorization, wasted FLOPs, and security exposure. Exact SHA-256 + 64-bit SimHash deduplication paired with Luhn/regex secret scrubbing prevents contaminated weights before step 1.
""";
        File.WriteAllText(Path.Combine(rawDir, "sovereign_notes.md"), md);

        return (Path.GetFullPath(workspacePath), 3);
    }

    public static CuratedDatasetManifest CurateWorkspace(string workspacePath, HygieneOptions? options = null, Action<string>? log = null)
    {
        options ??= new HygieneOptions();
        string rawDir = Path.Combine(workspacePath, "raw");
        string curatedDir = Path.Combine(workspacePath, "curated");
        Directory.CreateDirectory(rawDir);
        Directory.CreateDirectory(curatedDir);

        var files = Directory.EnumerateFiles(rawDir, "*.*", SearchOption.AllDirectories)
            .Where(f => SupportedTextExtensions.Contains(Path.GetExtension(f)))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (files.Length == 0)
            throw new InvalidOperationException($"No supported text/data files found in '{rawDir}'. Drop .jsonl/.csv/.md/.txt/code files or click 'Seed Starter Dataset'.");

        var rawRecords = new List<(string SourceFile, string Modality, string Inst, string Inp, string Out, string? Rej, string[] Tags)>();
        foreach (var file in files)
        {
            log?.Invoke($"Ingesting {Path.GetFileName(file)}...");
            rawRecords.AddRange(ParseFile(file));
        }

        var kept = new List<DatasetRecord>();
        var seenExact = new HashSet<string>(StringComparer.Ordinal);
        var seenSimHashes = new List<ulong>();
        var piiTotals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var modCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var langCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        int exactDups = 0, nearDups = 0, lenFiltered = 0, lowQual = 0, totalPii = 0;

        foreach (var raw in rawRecords)
        {
            string inst = raw.Inst, inp = raw.Inp, outp = raw.Out;
            string? rej = raw.Rej;
            int recPii = 0;

            if (options.NormalizeWhitespace)
            {
                inst = CleanWhitespace(inst);
                inp = CleanWhitespace(inp);
                outp = CleanWhitespace(outp);
                if (rej != null) rej = CleanWhitespace(rej);
            }

            if (options.ScrubPiiAndSecrets)
            {
                void ApplyScrub(ref string field)
                {
                    if (string.IsNullOrEmpty(field)) return;
                    var sr = PiiSecretScrubber.Scrub(field);
                    field = sr.ScrubbedText;
                    recPii += sr.TotalRedactions;
                    totalPii += sr.TotalRedactions;
                    foreach (var kv in sr.CategoryCounts)
                        piiTotals[kv.Key] = piiTotals.GetValueOrDefault(kv.Key) + kv.Value;
                }
                ApplyScrub(ref inst);
                ApplyScrub(ref inp);
                ApplyScrub(ref outp);
                if (rej != null) { string rTmp = rej; ApplyScrub(ref rTmp); rej = rTmp; }
            }

            string combined = BuildCombinedText(inst, inp, outp, rej);
            if (combined.Length < options.MinChars || combined.Length > options.MaxChars)
            {
                lenFiltered++;
                continue;
            }

            var (qScore, entropy, repRatio, tokens, lang) = DatasetQualityEngine.Evaluate(combined, raw.Modality);
            if (qScore < options.MinQualityScore)
            {
                lowQual++;
                continue;
            }

            string sha = DeduplicationEngine.ComputeNormalizedSha256(combined);
            if (options.DeduplicateExact && !seenExact.Add(sha))
            {
                exactDups++;
                continue;
            }

            ulong simHash = DeduplicationEngine.ComputeSimHash64(combined);
            if (options.DeduplicateNearSimHash)
            {
                bool isNear = false;
                int maxH = Math.Clamp(options.SimHashMaxHamming, 0, 12);
                for (int k = 0; k < seenSimHashes.Count; k++)
                {
                    if (DeduplicationEngine.HammingDistance(simHash, seenSimHashes[k]) <= maxH)
                    {
                        isNear = true;
                        break;
                    }
                }
                if (isNear)
                {
                    nearDups++;
                    continue;
                }
            }
            seenSimHashes.Add(simHash);

            modCounts[raw.Modality] = modCounts.GetValueOrDefault(raw.Modality) + 1;
            langCounts[lang] = langCounts.GetValueOrDefault(lang) + 1;

            kept.Add(new DatasetRecord(
                Id: $"rec_{kept.Count + 1:D5}",
                SourceFile: raw.SourceFile,
                Modality: raw.Modality,
                Instruction: inst,
                Input: inp,
                Output: outp,
                Rejected: rej,
                CombinedText: combined,
                Tags: raw.Tags,
                TokenEstimate: tokens,
                QualityScore: qScore,
                EntropyBits: entropy,
                RepetitionRatio: repRatio,
                LanguageHint: lang,
                PiiRedactions: recPii,
                ExactSha256: sha,
                SimHash64: simHash));
        }

        string curatedJsonl = Path.Combine(curatedDir, "dataset_clean.jsonl");
        File.WriteAllLines(curatedJsonl, kept.Select(r => JsonSerializer.Serialize(r)));

        var report = new HygieneReport(
            InputCount: rawRecords.Count,
            KeptCount: kept.Count,
            ExactDuplicatesRemoved: exactDups,
            NearDuplicatesRemoved: nearDups,
            LengthFilteredRemoved: lenFiltered,
            LowQualityRemoved: lowQual,
            TotalPiiRedactions: totalPii,
            PiiBreakdown: piiTotals,
            TotalTokenEstimate: kept.Sum(r => (long)r.TokenEstimate),
            AverageQualityScore: kept.Count > 0 ? Math.Round(kept.Average(r => r.QualityScore), 3) : 0.0,
            ModalityCounts: modCounts,
            LanguageCounts: langCounts);

        string cardPath = Path.Combine(curatedDir, "dataset_card.md");
        File.WriteAllText(cardPath, BuildDatasetCard(workspacePath, report, options));

        var manifest = new CuratedDatasetManifest(
            WorkspacePath: Path.GetFullPath(workspacePath),
            CreatedUtc: DateTime.UtcNow,
            Options: options,
            Report: report,
            CuratedJsonlPath: curatedJsonl,
            DatasetCardPath: cardPath,
            SamplePreviewCount: Math.Min(kept.Count, 50));

        File.WriteAllText(Path.Combine(workspacePath, "manifest.json"), JsonSerializer.Serialize(manifest, JsonOpts));
        log?.Invoke($"Hygiene complete: {report.InputCount} raw -> {report.KeptCount} clean records ({report.TotalTokenEstimate:N0} est tokens, -{exactDups} exact dups, -{nearDups} near dups, -{lowQual} low-quality, {totalPii} PII/secret redactions).");
        return manifest;
    }

    public static List<DatasetRecord> LoadCuratedRecords(string workspacePath, int maxCount = 50000)
    {
        string path = Path.Combine(workspacePath, "curated", "dataset_clean.jsonl");
        if (!File.Exists(path)) return new List<DatasetRecord>();
        var list = new List<DatasetRecord>();
        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                var rec = JsonSerializer.Deserialize<DatasetRecord>(line, JsonOpts);
                if (rec != null) list.Add(rec);
                if (list.Count >= maxCount) break;
            }
            catch { }
        }
        return list;
    }

    public static CuratedDatasetManifest? TryLoadManifest(string workspacePath)
    {
        string path = Path.Combine(workspacePath, "manifest.json");
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<CuratedDatasetManifest>(File.ReadAllText(path), JsonOpts); }
        catch { return null; }
    }

    public static MediaFolderAuditReport AuditMediaFolder(string folderPath)
    {
        string root = Path.GetFullPath(folderPath);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"Folder not found: {root}");

        var seenSha = new HashSet<string>(StringComparer.Ordinal);
        var modCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var studioCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var audited = new List<MediaAuditFile>();
        long totalBytes = 0;
        int dups = 0, missingCaptions = 0;

        foreach (var f in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories).Take(2000))
        {
            string ext = Path.GetExtension(f).ToLowerInvariant();
            string modality, studio;
            bool needsCaption = false;

            if (ImageExts.Contains(ext)) { modality = "image"; studio = "diffusion-forge / lora-forge"; needsCaption = true; }
            else if (AudioExts.Contains(ext)) { modality = "audio"; studio = "vocal-forge / musical-forge"; needsCaption = true; }
            else if (VideoExts.Contains(ext)) { modality = "video"; studio = "video-forge"; needsCaption = true; }
            else if (CodeExtensions.Contains(ext)) { modality = "code"; studio = "mind-forge"; }
            else if (SupportedTextExtensions.Contains(ext)) { modality = "text"; studio = "mind-forge"; }
            else continue;

            long len = new FileInfo(f).Length;
            totalBytes += len;
            string sha = DeduplicationEngine.ComputeFileSha256(f);
            bool isDup = !seenSha.Add(sha);
            if (isDup) dups++;

            bool hasCap = File.Exists(Path.ChangeExtension(f, ".txt"));
            if (needsCaption && !hasCap) missingCaptions++;

            modCounts[modality] = modCounts.GetValueOrDefault(modality) + 1;
            studioCounts[studio] = studioCounts.GetValueOrDefault(studio) + 1;

            audited.Add(new MediaAuditFile(
                RelativePath: Path.GetRelativePath(root, f).Replace('\\', '/'),
                Modality: modality,
                RecommendedStudio: studio,
                Bytes: len,
                Sha256: sha,
                HasSiblingCaption: hasCap,
                IsExactDuplicate: isDup));
        }

        return new MediaFolderAuditReport(root, audited.Count, totalBytes, dups, missingCaptions, modCounts, studioCounts, audited);
    }

    private static List<(string SourceFile, string Modality, string Inst, string Inp, string Out, string? Rej, string[] Tags)> ParseFile(string path)
    {
        var list = new List<(string, string, string, string, string, string?, string[])>();
        string name = Path.GetFileName(path);
        string ext = Path.GetExtension(path).ToLowerInvariant();

        if (ext is ".jsonl" or ".ndjson")
        {
            foreach (var line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    if (TryExtractJsonRecord(doc.RootElement, name, out var r)) list.Add(r);
                }
                catch { }
            }
        }
        else if (ext == ".json")
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in doc.RootElement.EnumerateArray())
                        if (TryExtractJsonRecord(el, name, out var r)) list.Add(r);
                }
                else if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (TryExtractJsonRecord(doc.RootElement, name, out var r)) list.Add(r);
                }
            }
            catch { }
        }
        else if (ext is ".csv" or ".tsv")
        {
            char sep = ext == ".tsv" ? '\t' : ',';
            var rows = ParseDelimited(File.ReadAllText(path), sep);
            if (rows.Count >= 2)
            {
                var hdr = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
                int iInst = hdr.FindIndex(h => h is "instruction" or "prompt" or "question" or "user");
                int iInp = hdr.FindIndex(h => h is "input" or "context");
                int iOut = hdr.FindIndex(h => h is "output" or "response" or "answer" or "chosen" or "assistant" or "text");
                int iRej = hdr.FindIndex(h => h == "rejected");
                if (iOut < 0) iOut = Math.Min(hdr.Count - 1, Math.Max(0, iInst >= 0 ? 1 : 0));

                for (int r = 1; r < rows.Count; r++)
                {
                    var cols = rows[r];
                    string inst = (iInst >= 0 && iInst < cols.Count) ? cols[iInst] : "";
                    string inp = (iInp >= 0 && iInp < cols.Count) ? cols[iInp] : "";
                    string outp = (iOut >= 0 && iOut < cols.Count) ? cols[iOut] : "";
                    string? rej = (iRej >= 0 && iRej < cols.Count && !string.IsNullOrWhiteSpace(cols[iRej])) ? cols[iRej] : null;
                    string mod = rej != null ? "dpo" : (!string.IsNullOrWhiteSpace(inst) ? "qa" : "text");
                    list.Add((name, mod, inst, inp, outp, rej, new[] { ext.TrimStart('.') }));
                }
            }
        }
        else if (CodeExtensions.Contains(ext))
        {
            string code = File.ReadAllText(path);
            list.Add((name, "code", $"Inspect and explain the {ext.TrimStart('.')} module '{name}'.", "", code, null, new[] { "code", ext.TrimStart('.') }));
        }
        else
        {
            // .txt / .md paragraph/section chunking
            string text = File.ReadAllText(path);
            string[] sections = Regex.Split(text, @"\r?\n\s*\r?\n");
            string activeHeading = Path.GetFileNameWithoutExtension(path);
            foreach (var sec in sections)
            {
                string trimmed = sec.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;
                if (trimmed.StartsWith('#'))
                {
                    activeHeading = trimmed.TrimStart('#', ' ');
                    continue;
                }
                list.Add((name, "text", activeHeading, "", trimmed, null, new[] { ext.TrimStart('.') }));
            }
        }

        return list;
    }

    private static bool TryExtractJsonRecord(JsonElement el, string srcName, out (string, string, string, string, string, string?, string[]) rec)
    {
        rec = default;
        if (el.ValueKind != JsonValueKind.Object) return false;

        string GetProp(params string[] names)
        {
            foreach (var n in names)
                if (el.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.String)
                    return p.GetString() ?? "";
            return "";
        }

        // ChatML messages[] or ShareGPT conversations[]
        if (el.TryGetProperty("messages", out var msgs) && msgs.ValueKind == JsonValueKind.Array)
        {
            string u = "", a = "";
            foreach (var m in msgs.EnumerateArray())
            {
                string role = m.TryGetProperty("role", out var rp) ? (rp.GetString() ?? "") : "";
                string content = m.TryGetProperty("content", out var cp) ? (cp.GetString() ?? "") : "";
                if (role == "user" && string.IsNullOrEmpty(u)) u = content;
                else if (role == "assistant") a = content;
            }
            if (!string.IsNullOrWhiteSpace(u) || !string.IsNullOrWhiteSpace(a))
            {
                rec = (srcName, "qa", u, "", a, null, new[] { "chatml" });
                return true;
            }
        }

        if (el.TryGetProperty("conversations", out var convs) && convs.ValueKind == JsonValueKind.Array)
        {
            string u = "", a = "";
            foreach (var m in convs.EnumerateArray())
            {
                string from = m.TryGetProperty("from", out var fp) ? (fp.GetString() ?? "") : "";
                string val = m.TryGetProperty("value", out var vp) ? (vp.GetString() ?? "") : "";
                if (from is "human" or "user" && string.IsNullOrEmpty(u)) u = val;
                else if (from is "gpt" or "assistant") a = val;
            }
            if (!string.IsNullOrWhiteSpace(u) || !string.IsNullOrWhiteSpace(a))
            {
                rec = (srcName, "qa", u, "", a, null, new[] { "sharegpt" });
                return true;
            }
        }

        string inst = GetProp("instruction", "prompt", "question");
        string inp = GetProp("input", "context");
        string outp = GetProp("chosen", "output", "response", "answer", "completion", "text", "content");
        string rej = GetProp("rejected");

        if (string.IsNullOrWhiteSpace(inst) && string.IsNullOrWhiteSpace(outp)) return false;
        string mod = !string.IsNullOrWhiteSpace(rej) ? "dpo" : (!string.IsNullOrWhiteSpace(inst) ? "qa" : "text");
        rec = (srcName, mod, inst, inp, outp, string.IsNullOrWhiteSpace(rej) ? null : rej, new[] { mod });
        return true;
    }

    private static List<List<string>> ParseDelimited(string text, char sep)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuotes)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') inQuotes = false;
                else cell.Append(c);
            }
            else
            {
                if (c == '"') inQuotes = true;
                else if (c == sep) { row.Add(cell.ToString()); cell.Clear(); }
                else if (c == '\n')
                {
                    row.Add(cell.ToString()); cell.Clear();
                    if (row.Any(x => !string.IsNullOrWhiteSpace(x))) rows.Add(row);
                    row = new List<string>();
                }
                else if (c != '\r') cell.Append(c);
            }
        }
        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            if (row.Any(x => !string.IsNullOrWhiteSpace(x))) rows.Add(row);
        }
        return rows;
    }

    private static string BuildCombinedText(string inst, string inp, string outp, string? rej)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(inst)) sb.AppendLine(inst);
        if (!string.IsNullOrWhiteSpace(inp)) sb.AppendLine(inp);
        if (!string.IsNullOrWhiteSpace(outp)) sb.AppendLine(outp);
        if (!string.IsNullOrWhiteSpace(rej)) sb.AppendLine(rej);
        return sb.ToString().Trim();
    }

    private static string CleanWhitespace(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return Regex.Replace(s.Replace("\r\n", "\n"), @"[ \t]{2,}", " ").Trim();
    }

    private static string BuildDatasetCard(string ws, HygieneReport r, HygieneOptions opts) =>
        $"""
        # Sovereign Dataset Card — Data Forge v0.1.0

        - **Workspace**: `{Path.GetFullPath(ws)}`
        - **Generated UTC**: `{DateTime.UtcNow:O}`
        - **Raw Records Ingested**: `{r.InputCount:N0}`
        - **Clean Records Kept**: `{r.KeptCount:N0}`
        - **Estimated Token Budget**: `{r.TotalTokenEstimate:N0}` tokens
        - **Average Quality Score**: `{r.AverageQualityScore:F3}` / 1.000

        ## Hygiene & Privacy Scrubbing Summary
        | Filter / Check | Count |
        | --- | --- |
        | Exact SHA-256 Duplicates Removed | {r.ExactDuplicatesRemoved:N0} |
        | Near-Duplicate SimHash Removed (Hamming <= {opts.SimHashMaxHamming}) | {r.NearDuplicatesRemoved:N0} |
        | Length-Filtered Records | {r.LengthFilteredRemoved:N0} |
        | Low-Quality / Spam / Repetition Removed | {r.LowQualityRemoved:N0} |
        | PII & Secret Redactions Applied | {r.TotalPiiRedactions:N0} |
        """;
}
