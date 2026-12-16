// Copyright (C) 2026 Daniel Elliott / Barrer Software. All rights reserved.
// SPDX-License-Identifier: AGPL-3.0-only OR LicenseRef-DataForge-Commercial

namespace DataForge.Core;

public sealed record DatasetRecord(
    string Id,
    string SourceFile,
    string Modality,          // "qa", "dpo", "text", "code", "caption"
    string Instruction,
    string Input,
    string Output,
    string? Rejected,
    string CombinedText,
    string[] Tags,
    int TokenEstimate,
    double QualityScore,
    double EntropyBits,
    double RepetitionRatio,
    string LanguageHint,
    int PiiRedactions,
    string ExactSha256,
    ulong SimHash64);

public sealed record HygieneOptions(
    bool DeduplicateExact = true,
    bool DeduplicateNearSimHash = true,
    int SimHashMaxHamming = 8,
    bool ScrubPiiAndSecrets = true,
    int MinChars = 24,
    int MaxChars = 65536,
    double MinQualityScore = 0.35,
    bool NormalizeWhitespace = true);

public sealed record PiiScrubResult(
    string ScrubbedText,
    int TotalRedactions,
    Dictionary<string, int> CategoryCounts);

public sealed record HygieneReport(
    int InputCount,
    int KeptCount,
    int ExactDuplicatesRemoved,
    int NearDuplicatesRemoved,
    int LengthFilteredRemoved,
    int LowQualityRemoved,
    int TotalPiiRedactions,
    Dictionary<string, int> PiiBreakdown,
    long TotalTokenEstimate,
    double AverageQualityScore,
    Dictionary<string, int> ModalityCounts,
    Dictionary<string, int> LanguageCounts);

public sealed record CuratedDatasetManifest(
    string WorkspacePath,
    DateTime CreatedUtc,
    HygieneOptions Options,
    HygieneReport Report,
    string CuratedJsonlPath,
    string DatasetCardPath,
    int SamplePreviewCount);

public sealed record MediaAuditFile(
    string RelativePath,
    string Modality,           // "image", "audio", "video", "text", "code"
    string RecommendedStudio,  // "diffusion-forge", "lora-forge", "vocal-forge", "musical-forge", "video-forge", "mind-forge"
    long Bytes,
    string Sha256,
    bool HasSiblingCaption,
    bool IsExactDuplicate);

public sealed record MediaFolderAuditReport(
    string RootFolder,
    int TotalFiles,
    long TotalBytes,
    int ExactDuplicatesFound,
    int MissingCaptionMediaCount,
    Dictionary<string, int> ModalityCounts,
    Dictionary<string, int> RecommendedStudioCounts,
    IReadOnlyList<MediaAuditFile> Files);

public sealed record SyntheticGenRequest(
    string WorkspacePath,
    string Topic = "Systems programming in .NET 10 and C++20",
    string Mode = "qa",  // "qa", "dpo", "code", "caption"
    int Count = 6,
    string EndpointUrl = "http://127.0.0.1:11436/v1/chat/completions",
    string Model = "default",
    bool AllowOfflineFallback = true);

public sealed record SyntheticGenResult(
    string OutputFile,
    string Mode,
    string SourceEngine,
    int GeneratedCount,
    IReadOnlyList<DatasetRecord> PreviewRecords);

public sealed record ExportOptions(
    string WorkspacePath,
    string Format = "chatml-jsonl", // "chatml-jsonl", "sharegpt-jsonl", "alpaca-jsonl", "dpo-jsonl", "raw-jsonl", "posix-tar"
    double TrainSplitRatio = 0.90,
    int ShuffleSeed = 2026,
    string? TargetForgeStudio = null);

public sealed record ExportSummary(
    string Format,
    string OutputDirectory,
    string TrainPath,
    string EvalPath,
    string? TarPath,
    string DatasetCardPath,
    int TrainCount,
    int EvalCount,
    long TotalBytes,
    string Sha256,
    string? RoutedStudioPath);
