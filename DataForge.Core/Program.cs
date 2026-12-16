// Copyright (C) 2026 Daniel Elliott / Barrer Software. All rights reserved.
// SPDX-License-Identifier: AGPL-3.0-only OR LicenseRef-DataForge-Commercial

using DataForge.Core;

string cmd = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "serve";

static string GetArg(string[] a, string name, string def = "")
{
    for (int i = 0; i < a.Length - 1; i++)
        if (a[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return a[i + 1];
    return def;
}

if (cmd is "--help" or "-h" or "help")
{
    Console.WriteLine("""
    Data Forge v0.1.0 — Zero-NuGet .NET 10 Universal Sovereign Dataset & Synthetic Data Foundry
    Commands:
      serve [--host 127.0.0.1] [--port 18970] [--workspace <dir>]    Start Web Studio Workbench
      seed --workspace <dir>                                         Seed starter dataset (JSONL/CSV/MD + hygiene test cases)
      curate --workspace <dir> [--hamming 4] [--min-quality 0.35]    Run PII scrubbing, SHA-256 + SimHash dedup & quality filter
      synth --workspace <dir> --topic "<topic>" [--mode qa|dpo|code] Generate synthetic pairs via local LLM (:11436) or offline
      audit-folder --folder <dir>                                    Audit mixed multi-modal folder for duplicates & Forge routing
      export --workspace <dir> [--format chatml-jsonl|dpo-jsonl|posix-tar] [--to mind-forge]
    """);
    return 0;
}

string workspace = GetArg(args, "--workspace",
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "HavenSuite", "workspaces", "data-forge"));

switch (cmd)
{
    case "seed":
    {
        var r = MultiFormatIngestor.SeedStarterWorkspace(workspace);
        Console.WriteLine($"[data-forge] Seeded {r.SeededFiles} starter dataset files into {r.WorkspacePath}");
        return 0;
    }
    case "curate":
    {
        int ham = int.TryParse(GetArg(args, "--hamming", "4"), out var h) ? h : 4;
        double minQ = double.TryParse(GetArg(args, "--min-quality", "0.35"), out var q) ? q : 0.35;
        var m = MultiFormatIngestor.CurateWorkspace(workspace, new HygieneOptions(SimHashMaxHamming: ham, MinQualityScore: minQ), Console.WriteLine);
        Console.WriteLine($"[data-forge] Clean={m.Report.KeptCount}/{m.Report.InputCount} | Tokens={m.Report.TotalTokenEstimate:N0} | PII={m.Report.TotalPiiRedactions}");
        return 0;
    }
    case "synth":
    {
        string topic = GetArg(args, "--topic", "Sovereign .NET 10 and C++20 systems");
        string mode = GetArg(args, "--mode", "qa");
        int count = int.TryParse(GetArg(args, "--count", "6"), out var c) ? c : 6;
        string ep = GetArg(args, "--endpoint", "http://127.0.0.1:11436/v1/chat/completions");
        var res = await SyntheticDataGenerator.GenerateAsync(new SyntheticGenRequest(workspace, topic, mode, count, ep));
        Console.WriteLine($"[data-forge] Generated {res.GeneratedCount} {res.Mode} records via {res.SourceEngine} -> {res.OutputFile}");
        return 0;
    }
    case "audit-folder":
    {
        string folder = GetArg(args, "--folder", workspace);
        var a = MultiFormatIngestor.AuditMediaFolder(folder);
        Console.WriteLine($"[data-forge] Audited {a.TotalFiles} files ({a.TotalBytes / 1024.0:F1} KB) | Exact Dups={a.ExactDuplicatesFound} | Missing Captions={a.MissingCaptionMediaCount}");
        foreach (var kv in a.RecommendedStudioCounts) Console.WriteLine($"  -> {kv.Key}: {kv.Value} file(s)");
        return 0;
    }
    case "export":
    {
        string fmt = GetArg(args, "--format", "chatml-jsonl");
        string to = GetArg(args, "--to", "");
        var sum = DatasetExporter.Export(new ExportOptions(workspace, fmt, TargetForgeStudio: to), Console.WriteLine);
        Console.WriteLine($"[data-forge] Exported {sum.Format} -> train={sum.TrainCount}, eval={sum.EvalCount}, SHA256={sum.Sha256[..12]}...");
        return 0;
    }
    default:
    {
        string host = GetArg(args, "--host", "127.0.0.1");
        int port = int.TryParse(GetArg(args, "--port", "18970"), out var p) ? p : 18970;
        await using var server = new DataForgeApiServer(host, port, workspace);
        server.Start();
        Console.WriteLine("======================================================================");
        Console.WriteLine("  DATA FORGE v0.1.0 — ASH FORGE UNIVERSAL DATASET & SYNTHETIC FOUNDRY");
        Console.WriteLine($"  Web Studio : {server.BaseUrl}");
        Console.WriteLine($"  Workspace  : {Path.GetFullPath(workspace)}");
        Console.WriteLine("  Engine     : Zero-NuGet .NET 10 · SimHash + PII Scrubber + Local LLM");
        Console.WriteLine("======================================================================");

        var done = new TaskCompletionSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.TrySetResult(); };
        await done.Task;
        return 0;
    }
}
