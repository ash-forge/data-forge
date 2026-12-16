// Copyright (C) 2026 Daniel Elliott / Barrer Software. All rights reserved.
// SPDX-License-Identifier: AGPL-3.0-only OR LicenseRef-DataForge-Commercial

using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace DataForge.Core;

/// <summary>
/// Clean-Room Exact &amp; Near-Duplicate Detection Engine:
/// - Exact normalized UTF-8 SHA-256 hashing.
/// - 64-bit FNV-1a SimHash with word/3-gram shingling &amp; hardware POPCNT Hamming distance.
/// - 64-bit perceptual gradient dHash for 9x8 grayscale images.
/// </summary>
public static class DeduplicationEngine
{
    public static string ComputeNormalizedSha256(string text)
    {
        string norm = NormalizeForHash(text);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(norm))).ToLowerInvariant();
    }

    public static string ComputeFileSha256(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    public static ulong ComputeSimHash64(string text)
    {
        string norm = NormalizeForHash(text);
        if (norm.Length == 0) return 0ul;

        Span<int> weights = stackalloc int[64];
        string[] words = norm.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (words.Length >= 5)
        {
            // Pure word unigrams maximize cosine stability against single-word edits (Charikar SimHash)
            for (int i = 0; i < words.Length; i++)
                AddTokenHash(HashToken64(words[i]), words[i].Length >= 4 ? 2 : 1, weights);
        }
        else
        {
            // Character 3-grams for very short strings
            for (int i = 0; i <= Math.Max(0, norm.Length - 3); i++)
            {
                string g = norm.Length >= 3 ? norm.Substring(i, 3) : norm;
                AddTokenHash(HashToken64(g), 1, weights);
            }
        }

        ulong fp = 0ul;
        for (int b = 0; b < 64; b++)
            if (weights[b] > 0) fp |= 1ul << b;
        return fp;
    }

    public static int HammingDistance(ulong a, ulong b) => BitOperations.PopCount(a ^ b);

    /// <summary>
    /// Computes a 64-bit perceptual difference hash (dHash) over an RGB24 buffer.
    /// </summary>
    public static ulong ComputeImageDHash64(byte[] rgb24, int width, int height)
    {
        if (width < 2 || height < 2 || rgb24.Length < width * height * 3) return 0ul;
        const int gw = 9, gh = 8;
        Span<double> gray = stackalloc double[gw * gh];

        for (int y = 0; y < gh; y++)
        {
            int sy = Math.Clamp((int)((y + 0.5) * height / gh), 0, height - 1);
            for (int x = 0; x < gw; x++)
            {
                int sx = Math.Clamp((int)((x + 0.5) * width / gw), 0, width - 1);
                int off = (sy * width + sx) * 3;
                gray[y * gw + x] = 0.299 * rgb24[off] + 0.587 * rgb24[off + 1] + 0.114 * rgb24[off + 2];
            }
        }

        ulong hash = 0ul;
        int bit = 0;
        for (int y = 0; y < gh; y++)
            for (int x = 0; x < 8; x++)
            {
                if (gray[y * gw + x] > gray[y * gw + x + 1])
                    hash |= 1ul << bit;
                bit++;
            }
        return hash;
    }

    private static void AddTokenHash(ulong h, int w, Span<int> acc)
    {
        for (int b = 0; b < 64; b++)
            acc[b] += ((h >> b) & 1ul) != 0 ? w : -w;
    }

    private static ulong HashToken64(string s)
    {
        ulong h = 14695981039346656037ul;
        foreach (char c in s)
        {
            h ^= c;
            h *= 1099511628211ul;
        }
        // SplitMix64 avalanche finalizer for uniform 64-bit SimHash distribution
        h ^= h >> 30;
        h *= 0xbf58476d1ce4e5b9ul;
        h ^= h >> 27;
        h *= 0x94d049bb133111ebul;
        h ^= h >> 31;
        return h;
    }

    private static string NormalizeForHash(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(text.Length);
        bool prevSpace = true;
        foreach (char ch in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
                prevSpace = false;
            }
            else if (!prevSpace)
            {
                sb.Append(' ');
                prevSpace = true;
            }
        }
        return sb.ToString().Trim();
    }
}
