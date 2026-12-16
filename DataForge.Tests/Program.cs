// Copyright (C) 2026 Daniel Elliott / Barrer Software. All rights reserved.
// Zero-NuGet Automated Test Suite for Data Forge v0.1.0

using System.Net.Http;
using System.Text;
using System.Text.Json;
using DataForge.Core;

int passed = 0;

void Check(bool cond, string label)
{
    if (!cond)
    {
        Console.Error.WriteLine($"FAIL: {label}");
        Environment.Exit(1);
    }
    Console.WriteLine($"PASS: {label}");
    passed++;
}

string tempRoot = Path.Combine(Path.GetTempPath(), "data_forge_tests_" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(tempRoot);

try
{
    // 1. PII & Secret Scrubber (emails, phones, SSNs, non-loopback IPs, Luhn cards, API keys, Bearer, PEM)
    string dirty = "Email dev@barrer.io, call 555-867-5309, SSN 123-45-6789, IP 10.20.30.40, loopback 127.0.0.1, " +
                   "key sk-testsecret1234567890abcdefgh, gh ghp_abcdefghijklmnopqrstuv1234, Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9abc.";
    var scrubbed = PiiSecretScrubber.Scrub(dirty);
    Check(scrubbed.TotalRedactions >= 7 &&
          scrubbed.ScrubbedText.Contains("[REDACTED_EMAIL]") &&
          scrubbed.ScrubbedText.Contains("[REDACTED_PHONE]") &&
          scrubbed.ScrubbedText.Contains("[REDACTED_SSN]") &&
          scrubbed.ScrubbedText.Contains("[REDACTED_IP]") &&
          scrubbed.ScrubbedText.Contains("127.0.0.1") &&
          scrubbed.ScrubbedText.Contains("[REDACTED_API_KEY]") &&
          scrubbed.ScrubbedText.Contains("[REDACTED_TOKEN]"),
        $"PII & Secret Scrubber caught {scrubbed.TotalRedactions} secrets/PII while preserving loopback 127.0.0.1");

    // 2. 64-bit SimHash near-duplicate detection & perceptual image dHash
    string s1 = "Using MemoryMappedFiles lets Mind Forge map 400GB GGUF headers and tensor slices directly without loading everything into RAM.";
    string s2 = "Using MemoryMappedFiles lets Mind Forge map 400GB GGUF models and tensor slices directly without loading everything into RAM.";
    string s3 = "Quantum chromodynamics describes strong nuclear interactions between quarks and gluons at subatomic energy scales.";
    ulong h1 = DeduplicationEngine.ComputeSimHash64(s1);
    ulong h2 = DeduplicationEngine.ComputeSimHash64(s2);
    ulong h3 = DeduplicationEngine.ComputeSimHash64(s3);
    int dNear = DeduplicationEngine.HammingDistance(h1, h2);
    int dFar = DeduplicationEngine.HammingDistance(h1, h3);
    Check(dNear <= 8 && dFar >= 18, $"64-bit SimHash separated near-dup (Hamming={dNear}) from distinct text (Hamming={dFar})");

    var imgA = new byte[16 * 16 * 3];
    var imgB = new byte[16 * 16 * 3];
    for (int y = 0; y < 16; y++)
        for (int x = 0; x < 16; x++)
        {
            byte v = (byte)(x * 16);
            int o = (y * 16 + x) * 3;
            imgA[o] = v; imgA[o + 1] = v; imgA[o + 2] = v;
            imgB[o] = (byte)Math.Clamp(v + 3, 0, 255); imgB[o + 1] = imgB[o]; imgB[o + 2] = imgB[o];
        }
    ulong dhA = DeduplicationEngine.ComputeImageDHash64(imgA, 16, 16);
    ulong dhB = DeduplicationEngine.ComputeImageDHash64(imgB, 16, 16);
    Check(DeduplicationEngine.HammingDistance(dhA, dhB) <= 2, $"Perceptual 64-bit image dHash matched visually identical images (Hamming={DeduplicationEngine.HammingDistance(dhA, dhB)})");

    // 3. Quality & Repetition Spam Scorer
    var goodEval = DatasetQualityEngine.Evaluate(s1, "text");
    var spamEval = DatasetQualityEngine.Evaluate("spam spam spam spam spam spam spam spam spam spam spam spam spam spam spam spam", "text");
    Check(goodEval.QualityScore >= 0.75 && spamEval.QualityScore < 0.35 && goodEval.TokenEstimate >= 15,
        $"Quality engine scored clean text={goodEval.QualityScore:F2} ({goodEval.TokenEstimate} tok) vs spam={spamEval.QualityScore:F2}");

    // 4. Starter Workspace Seed + Full Hygiene Pipeline (JSONL + CSV + Markdown + Dedup + PII + Spam filter)
    string ws = Path.Combine(tempRoot, "ws");
    var seeded = MultiFormatIngestor.SeedStarterWorkspace(ws);
    Check(seeded.SeededFiles == 3, $"Seeded starter mixed workspace ({seeded.SeededFiles} files)");

    var manifest = MultiFormatIngestor.CurateWorkspace(ws, new HygieneOptions(SimHashMaxHamming: 8));
    var r = manifest.Report;
    Check(r.InputCount >= 10 && r.KeptCount >= 6 &&
          r.ExactDuplicatesRemoved >= 1 && r.NearDuplicatesRemoved >= 1 &&
          r.LowQualityRemoved >= 1 && r.TotalPiiRedactions >= 4 &&
          File.Exists(manifest.CuratedJsonlPath) && File.Exists(manifest.DatasetCardPath),
        $"Hygiene pipeline: {r.InputCount} -> {r.KeptCount} clean (-{r.ExactDuplicatesRemoved} exact, -{r.NearDuplicatesRemoved} near, -{r.LowQualityRemoved} spam, {r.TotalPiiRedactions} PII scrubbed)");

    // 5. Synthetic Data Foundry (offline deterministic Q&A + DPO generation)
    var synQa = await SyntheticDataGenerator.GenerateAsync(new SyntheticGenRequest(ws, "Zero-NuGet .NET 10 DSP", "qa", 4, "http://127.0.0.1:19999/v1/chat/completions", AllowOfflineFallback: true));
    var synDpo = await SyntheticDataGenerator.GenerateAsync(new SyntheticGenRequest(ws, "Bare-metal C++20 SIMD", "dpo", 4, "http://127.0.0.1:19999/v1/chat/completions", AllowOfflineFallback: true));
    Check(synQa.GeneratedCount == 4 && File.Exists(synQa.OutputFile) &&
          synDpo.GeneratedCount == 4 && synDpo.PreviewRecords.All(x => !string.IsNullOrWhiteSpace(x.Rejected)),
        $"Synthetic Data Foundry generated {synQa.GeneratedCount} Q&A + {synDpo.GeneratedCount} DPO preference pairs");

    // Re-curate with synthetic files included
    manifest = MultiFormatIngestor.CurateWorkspace(ws);
    Check(manifest.Report.KeptCount >= 12, $"Re-curated dataset with synthetic records ({manifest.Report.KeptCount} clean records, {manifest.Report.TotalTokenEstimate:N0} tokens)");

    // 6. Multi-Format Export (ChatML, ShareGPT, Alpaca, DPO, POSIX ustar .tar)
    var expChat = DatasetExporter.Export(new ExportOptions(ws, "chatml-jsonl", 0.85, 2026));
    var expDpo = DatasetExporter.Export(new ExportOptions(ws, "dpo-jsonl", 0.85, 2026));
    var expTar = DatasetExporter.Export(new ExportOptions(ws, "posix-tar", 0.85, 2026));
    byte[] tarHead = File.ReadAllBytes(expTar.TarPath!);
    Check(expChat.TrainCount > 0 && expChat.EvalCount > 0 && File.ReadAllText(expChat.TrainPath).Contains("\"messages\"") &&
          File.ReadAllText(expDpo.TrainPath).Contains("\"rejected\"") &&
          Encoding.ASCII.GetString(tarHead, 257, 5) == "ustar",
        $"Exported ChatML (train={expChat.TrainCount}/eval={expChat.EvalCount}), DPO & POSIX ustar .tar ({new FileInfo(expTar.TarPath!).Length:N0}B)");

    // 7. Multi-Modal Folder Auditor (images + audio + code + duplicate detection + missing caption detection)
    string mediaDir = Path.Combine(tempRoot, "mixed_media");
    Directory.CreateDirectory(mediaDir);
    File.WriteAllBytes(Path.Combine(mediaDir, "photo1.png"), new byte[] { 137, 80, 78, 71, 1, 2, 3, 4 });
    File.WriteAllBytes(Path.Combine(mediaDir, "photo1_copy.png"), new byte[] { 137, 80, 78, 71, 1, 2, 3, 4 }); // Exact dup!
    File.WriteAllBytes(Path.Combine(mediaDir, "beat.mp3"), new byte[] { 73, 68, 51, 3, 0, 0, 0, 1 });
    File.WriteAllText(Path.Combine(mediaDir, "beat.txt"), "104 bpm funk drum groove");
    File.WriteAllText(Path.Combine(mediaDir, "kernel.cs"), "public static class Kernel { public static int Run() => 42; }");
    var audit = MultiFormatIngestor.AuditMediaFolder(mediaDir);
    Check(audit.TotalFiles == 5 && audit.ExactDuplicatesFound == 1 && audit.MissingCaptionMediaCount == 2 &&
          audit.ModalityCounts["image"] == 2 && audit.ModalityCounts["audio"] == 1 && audit.ModalityCounts["code"] == 1,
        $"Multi-Modal Folder Auditor detected {audit.TotalFiles} files, {audit.ExactDuplicatesFound} exact dup, {audit.MissingCaptionMediaCount} uncaptioned media");

    // 8. Live Embedded HTTP API Studio Server Smoke Test (ephemeral loopback port 18979)
    await using var server = new DataForgeApiServer("127.0.0.1", 18979, ws);
    server.Start();
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };

    string healthJson = await http.GetStringAsync("http://127.0.0.1:18979/api/health");
    string htmlUi = await http.GetStringAsync("http://127.0.0.1:18979/");
    Check(healthJson.Contains("\"service\":\"data-forge\"") && htmlUi.Contains("Data Forge") && htmlUi.Contains("#14b8a6") && htmlUi.Contains("<aside>"),
        $"HTTP GET /api/health & GET / served Ash Forge Teal Studio Workbench ({htmlUi.Length:N0}B)");

    using var labResp = await http.PostAsync("http://127.0.0.1:18979/api/hygiene/test",
        new StringContent("{\"text\":\"Email bob@test.org key sk-12345678901234567890abcd\",\"compareText\":\"Email bob@test.org key sk-12345678901234567890abcd\"}", Encoding.UTF8, "application/json"));
    string labJson = await labResp.Content.ReadAsStringAsync();
    using var badUp = await http.PostAsync("http://127.0.0.1:18979/api/upload",
        new StringContent("{\"filename\":\"virus.exe\",\"base64\":\"AAAA\"}", Encoding.UTF8, "application/json"));
    using var expHttp = await http.PostAsync("http://127.0.0.1:18979/api/export",
        new StringContent("{\"format\":\"sharegpt-jsonl\",\"trainSplitRatio\":0.85}", Encoding.UTF8, "application/json"));
    string expHttpJson = await expHttp.Content.ReadAsStringAsync();
    string recsJson = await http.GetStringAsync("http://127.0.0.1:18979/api/records");
    Check(labResp.IsSuccessStatusCode && labJson.Contains("[REDACTED_EMAIL]") && labJson.Contains("\"hamming_distance\":0") &&
          !badUp.IsSuccessStatusCode && expHttp.IsSuccessStatusCode && expHttpJson.Contains("sharegpt-jsonl") && recsJson.Contains("\"records\""),
        "HTTP POST /api/hygiene/test, /api/upload ext guard, /api/export & GET /api/records verified");

    Console.WriteLine($"\nALL_{passed}_DATA_FORGE_TESTS_PASSED");
    return 0;
}
finally
{
    try { Directory.Delete(tempRoot, recursive: true); } catch { }
}
