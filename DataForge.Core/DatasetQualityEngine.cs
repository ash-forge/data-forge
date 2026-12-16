// Copyright (C) 2026 Daniel Elliott / Barrer Software. All rights reserved.
// SPDX-License-Identifier: AGPL-3.0-only OR LicenseRef-DataForge-Commercial

namespace DataForge.Core;

/// <summary>
/// Clean-Room Dataset Quality, Entropy, Repetition &amp; Token-Budget Analyzer.
/// Flags degenerate LLM loops, boilerplate spam, empty/corrupt chunks, and estimates
/// BPE-calibrated token budgets prior to training.
/// </summary>
public static class DatasetQualityEngine
{
    public static (double QualityScore, double EntropyBits, double RepetitionRatio, int TokenEstimate, string LanguageHint) Evaluate(string text, string modality = "text")
    {
        if (string.IsNullOrWhiteSpace(text))
            return (0.0, 0.0, 1.0, 0, "empty");

        string trimmed = text.Trim();
        int len = trimmed.Length;
        double entropy = ComputeShannonEntropy(trimmed);
        double repRatio = ComputeLineAndTrigramRepetition(trimmed);
        int tokens = EstimateTokens(trimmed);
        string lang = DetectLanguageOrCode(trimmed, modality);

        // Score components:
        // 1. Healthy Shannon entropy (natural English/code sits around 3.6 - 5.2 bits/char)
        double entScore = entropy switch
        {
            < 2.2 => 0.15,
            < 3.0 => 0.55,
            <= 5.6 => 1.0,
            _ => 0.72 // random base64 / gibberish penalty
        };

        // 2. Non-repetition (catches stuck loops like "the the the..." or copy-pasted boilerplate)
        double repScore = Math.Clamp(1.0 - repRatio * 1.45, 0.0, 1.0);

        // 3. Printable / alphanumeric signal ratio
        int printable = 0, alnum = 0;
        foreach (char c in trimmed)
        {
            if (!char.IsControl(c) || c is '\n' or '\r' or '\t') printable++;
            if (char.IsLetterOrDigit(c)) alnum++;
        }
        double cleanRatio = (double)printable / len;
        double alnumRatio = (double)alnum / len;
        double structScore = cleanRatio < 0.95 ? 0.25 : (alnumRatio < 0.35 && modality != "code" ? 0.45 : 1.0);

        // 4. Length sanity (sweet spot >= 40 chars)
        double lenScore = len < 24 ? 0.25 : (len < 60 ? 0.75 : 1.0);

        double quality = Math.Clamp(0.32 * entScore + 0.34 * repScore + 0.20 * structScore + 0.14 * lenScore, 0.0, 1.0);
        // Hard multiplicative penalty for stuck repetition loops or severely degenerate low entropy
        if (repRatio > 0.45) quality *= Math.Clamp(1.0 - repRatio, 0.05, 1.0);
        if (entropy < 2.5) quality *= 0.45;
        return (Math.Round(quality, 3), Math.Round(entropy, 2), Math.Round(repRatio, 3), tokens, lang);
    }

    public static int EstimateTokens(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int words = 0;
        bool inWord = false;
        int punct = 0;
        foreach (char c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                if (!inWord) { words++; inWord = true; }
            }
            else
            {
                inWord = false;
                if (!char.IsWhiteSpace(c)) punct++;
            }
        }
        // Calibrated close to cl100k / Gemma SentencePiece tokenizers
        return Math.Max(1, (int)Math.Round(words * 1.28 + punct * 0.35));
    }

    public static double ComputeShannonEntropy(string text)
    {
        if (text.Length == 0) return 0.0;
        var freq = new Dictionary<char, int>();
        foreach (char c in text)
            freq[c] = freq.GetValueOrDefault(c) + 1;

        double inv = 1.0 / text.Length;
        double h = 0.0;
        foreach (int count in freq.Values)
        {
            double p = count * inv;
            h -= p * Math.Log2(p);
        }
        return h;
    }

    private static double ComputeLineAndTrigramRepetition(string text)
    {
        string[] words = text.ToLowerInvariant().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 6) return 0.0;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        int dupTrigrams = 0;
        int totalTrigrams = words.Length - 2;
        for (int i = 0; i < totalTrigrams; i++)
        {
            string tri = $"{words[i]} {words[i + 1]} {words[i + 2]}";
            if (!seen.Add(tri)) dupTrigrams++;
        }
        return (double)dupTrigrams / Math.Max(1, totalTrigrams);
    }

    private static string DetectLanguageOrCode(string text, string modality)
    {
        if (modality == "code") return "code";
        int codeSignals = 0;
        if (text.Contains("namespace ") || text.Contains("public static ") || text.Contains("using System")) codeSignals += 2;
        if (text.Contains("def ") || text.Contains("import torch") || text.Contains("return ")) codeSignals++;
        if (text.Contains("#include") || text.Contains("std::")) codeSignals += 2;
        if (text.Contains("function ") || text.Contains("const ") || text.Contains("=>")) codeSignals++;
        if (codeSignals >= 2) return "code";
        return "en-text";
    }
}
