// Copyright (C) 2026 Daniel Elliott / Barrer Software. All rights reserved.
// SPDX-License-Identifier: AGPL-3.0-only OR LicenseRef-DataForge-Commercial

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DataForge.Core;

/// <summary>
/// Sovereign Multi-Format Dataset Exporter &amp; 1-Click Cross-Forge Studio Router.
/// Exports deterministic train/eval splits in ChatML, ShareGPT, Alpaca, DPO, Raw JSONL,
/// or zero-dependency POSIX ustar .tar shards, and routes directly into Ash Forge workspaces.
/// </summary>
public static class DatasetExporter
{
    public static readonly string[] SupportedFormats =
    [
        "chatml-jsonl", "sharegpt-jsonl", "alpaca-jsonl", "dpo-jsonl", "raw-jsonl", "posix-tar"
    ];

    public static readonly string[] AshForgeStudios =
    [
        "mind-forge", "diffusion-forge", "lora-forge", "vocal-forge", "musical-forge", "video-forge"
    ];

    public static ExportSummary Export(ExportOptions opts, Action<string>? log = null)
    {
        var records = MultiFormatIngestor.LoadCuratedRecords(opts.WorkspacePath);
        if (records.Count == 0)
        {
            MultiFormatIngestor.CurateWorkspace(opts.WorkspacePath, log: log);
            records = MultiFormatIngestor.LoadCuratedRecords(opts.WorkspacePath);
        }
        if (records.Count == 0)
            throw new InvalidOperationException("No clean curated records available to export.");

        string fmt = SupportedFormats.FirstOrDefault(f => f.Equals(opts.Format, StringComparison.OrdinalIgnoreCase)) ?? "chatml-jsonl";

        // Deterministic Fisher-Yates shuffle for reproducible train/eval splits
        var shuffled = new List<DatasetRecord>(records);
        var rng = new Random(opts.ShuffleSeed);
        for (int i = shuffled.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
        }

        double ratio = Math.Clamp(opts.TrainSplitRatio, 0.50, 0.98);
        int trainCount = shuffled.Count == 1 ? 1 : Math.Clamp((int)Math.Round(shuffled.Count * ratio), 1, shuffled.Count - 1);
        var trainSet = shuffled.Take(trainCount).ToList();
        var evalSet = shuffled.Skip(trainCount).ToList();

        string expDir = Path.Combine(Path.GetFullPath(opts.WorkspacePath), "exports", $"{fmt}_{DateTime.UtcNow:yyyyMMdd_HHmmss}");
        Directory.CreateDirectory(expDir);

        string lineFmt = fmt == "posix-tar" ? "chatml-jsonl" : fmt;
        string trainPath = Path.Combine(expDir, "train.jsonl");
        string evalPath = Path.Combine(expDir, "eval.jsonl");
        File.WriteAllLines(trainPath, trainSet.Select(r => FormatRecordLine(r, lineFmt)));
        File.WriteAllLines(evalPath, evalSet.Select(r => FormatRecordLine(r, lineFmt)));

        string srcCard = Path.Combine(opts.WorkspacePath, "curated", "dataset_card.md");
        string cardPath = Path.Combine(expDir, "dataset_card.md");
        if (File.Exists(srcCard)) File.Copy(srcCard, cardPath, overwrite: true);
        else File.WriteAllText(cardPath, $"# Exported Dataset ({fmt})\nTrain: {trainSet.Count}, Eval: {evalSet.Count}\n");

        string? tarPath = null;
        string primaryArtifact = trainPath;
        if (fmt == "posix-tar")
        {
            tarPath = Path.Combine(expDir, "data-forge-000000.tar");
            PackPosixTar(tarPath, new[]
            {
                ("train.jsonl", trainPath),
                ("eval.jsonl", evalPath),
                ("dataset_card.md", cardPath)
            });
            primaryArtifact = tarPath;
        }

        long totalBytes = new FileInfo(trainPath).Length + new FileInfo(evalPath).Length + (tarPath != null ? new FileInfo(tarPath).Length : 0);
        string sha;
        using (var fs = File.OpenRead(primaryArtifact))
            sha = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();

        string? routedPath = null;
        if (!string.IsNullOrWhiteSpace(opts.TargetForgeStudio) &&
            AshForgeStudios.Any(s => s.Equals(opts.TargetForgeStudio, StringComparison.OrdinalIgnoreCase)))
        {
            string studio = opts.TargetForgeStudio.Trim().ToLowerInvariant();
            string destDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "HavenSuite", "workspaces", studio, "datasets", "from_data_forge");
            Directory.CreateDirectory(destDir);
            File.Copy(trainPath, Path.Combine(destDir, "train.jsonl"), overwrite: true);
            File.Copy(evalPath, Path.Combine(destDir, "eval.jsonl"), overwrite: true);
            File.Copy(cardPath, Path.Combine(destDir, "dataset_card.md"), overwrite: true);
            if (tarPath != null)
                File.Copy(tarPath, Path.Combine(destDir, Path.GetFileName(tarPath)), overwrite: true);
            routedPath = destDir;
            log?.Invoke($"Routed clean dataset straight into Ash Forge studio workspace: {destDir}");
        }

        log?.Invoke($"Exported {fmt}: train={trainSet.Count}, eval={evalSet.Count} ({totalBytes:N0}B, SHA256={sha[..12]}...)");
        return new ExportSummary(fmt, expDir, trainPath, evalPath, tarPath, cardPath, trainSet.Count, evalSet.Count, totalBytes, sha, routedPath);
    }

    private static string FormatRecordLine(DatasetRecord r, string fmt)
    {
        string prompt = string.IsNullOrWhiteSpace(r.Input) ? r.Instruction : $"{r.Instruction}\n\n{r.Input}";
        if (string.IsNullOrWhiteSpace(prompt)) prompt = "Continue or summarize the following content:";

        return fmt switch
        {
            "sharegpt-jsonl" => JsonSerializer.Serialize(new
            {
                conversations = new[]
                {
                    new { from = "human", value = prompt },
                    new { from = "gpt", value = r.Output }
                }
            }),
            "alpaca-jsonl" => JsonSerializer.Serialize(new
            {
                instruction = r.Instruction,
                input = r.Input,
                output = r.Output
            }),
            "dpo-jsonl" => JsonSerializer.Serialize(new
            {
                prompt,
                chosen = r.Output,
                rejected = r.Rejected ?? "Unhelpful or incomplete answer."
            }),
            "raw-jsonl" => JsonSerializer.Serialize(new
            {
                text = r.CombinedText,
                quality = r.QualityScore,
                tokens = r.TokenEstimate
            }),
            _ => JsonSerializer.Serialize(new // chatml-jsonl
            {
                messages = new[]
                {
                    new { role = "user", content = prompt },
                    new { role = "assistant", content = r.Output }
                }
            })
        };
    }

    public static void PackPosixTar(string tarPath, IEnumerable<(string ArchiveName, string LocalPath)> entries)
    {
        using var fs = File.Create(tarPath);
        var pad = new byte[512];
        foreach (var (arcName, localPath) in entries)
        {
            if (!File.Exists(localPath)) continue;
            byte[] data = File.ReadAllBytes(localPath);
            byte[] hdr = BuildPosixUstarHeader(arcName, data.Length);
            fs.Write(hdr, 0, 512);
            fs.Write(data, 0, data.Length);
            int rem = data.Length % 512;
            if (rem != 0) fs.Write(pad, 0, 512 - rem);
        }
        fs.Write(pad, 0, 512);
        fs.Write(pad, 0, 512);
    }

    private static byte[] BuildPosixUstarHeader(string name, long size)
    {
        var h = new byte[512];
        string safe = name.Replace('\\', '/');
        if (safe.Length > 99) safe = safe[^99..];
        WriteAscii(h, 0, safe, 100);
        WriteAscii(h, 100, "0000644\0", 8);
        WriteAscii(h, 108, "0000000\0", 8);
        WriteAscii(h, 116, "0000000\0", 8);
        WriteAscii(h, 124, Convert.ToString(size, 8).PadLeft(11, '0') + "\0", 12);
        long unixSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        WriteAscii(h, 136, Convert.ToString(unixSec, 8).PadLeft(11, '0') + "\0", 12);
        for (int i = 148; i < 156; i++) h[i] = (byte)' ';
        h[156] = (byte)'0';
        WriteAscii(h, 257, "ustar\0", 6);
        WriteAscii(h, 263, "00", 2);
        WriteAscii(h, 265, "dataforge", 32);
        WriteAscii(h, 297, "ashforge", 32);

        int sum = 0;
        for (int i = 0; i < 512; i++) sum += h[i];
        WriteAscii(h, 148, Convert.ToString(sum, 8).PadLeft(6, '0') + "\0 ", 8);
        return h;
    }

    private static void WriteAscii(byte[] dst, int offset, string text, int maxLen)
    {
        byte[] b = Encoding.ASCII.GetBytes(text);
        Array.Copy(b, 0, dst, offset, Math.Min(b.Length, maxLen));
    }
}
