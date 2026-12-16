// Copyright (C) 2026 Daniel Elliott / Barrer Software. All rights reserved.
// SPDX-License-Identifier: AGPL-3.0-only OR LicenseRef-DataForge-Commercial

using System.Text.RegularExpressions;

namespace DataForge.Core;

/// <summary>
/// Clean-Room Zero-NuGet PII &amp; Secret Scrubber for Sovereign Dataset Hygiene.
/// Redacts emails, phone numbers, US SSNs, non-loopback IPv4s, Luhn-verified credit cards,
/// cloud API keys (OpenAI, GitHub, Google, AWS, Bearer tokens), and PEM private key blocks.
/// </summary>
public static partial class PiiSecretScrubber
{
    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----", RegexOptions.Compiled)]
    private static partial Regex PemKeyRegex();

    [GeneratedRegex(@"\b(?:sk-[A-Za-z0-9_-]{20,}|gh[pousr]_[A-Za-z0-9]{20,}|AIza[0-9A-Za-z_-]{30,}|AKIA[0-9A-Z]{16})\b", RegexOptions.Compiled)]
    private static partial Regex ApiKeyRegex();

    [GeneratedRegex(@"\bBearer\s+[A-Za-z0-9\-._~+/]{20,}=*", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\b", RegexOptions.Compiled)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b(?!000|666|9\d\d)\d{3}-(?!00)\d{2}-(?!0000)\d{4}\b", RegexOptions.Compiled)]
    private static partial Regex SsnRegex();

    [GeneratedRegex(@"(?<!\d)(?:\+?1[-.\s]?)?\(?\d{3}\)?[-.\s]\d{3}[-.\s]\d{4}(?!\d)", RegexOptions.Compiled)]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b", RegexOptions.Compiled)]
    private static partial Regex Ipv4Regex();

    [GeneratedRegex(@"(?<!\d)(?:\d[ -]?){13,19}(?!\d)", RegexOptions.Compiled)]
    private static partial Regex CreditCardCandidateRegex();

    public static PiiScrubResult Scrub(string text, bool preserveLoopbackIps = true)
    {
        if (string.IsNullOrEmpty(text))
            return new PiiScrubResult(text ?? "", 0, new Dictionary<string, int>());

        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int total = 0;

        string ReplaceCounted(string input, Regex rx, string category, string replacement)
        {
            return rx.Replace(input, m =>
            {
                counts[category] = counts.GetValueOrDefault(category) + 1;
                total++;
                return replacement;
            });
        }

        string s = text;
        s = ReplaceCounted(s, PemKeyRegex(), "private_key", "[REDACTED_PRIVATE_KEY]");
        s = ReplaceCounted(s, ApiKeyRegex(), "api_key", "[REDACTED_API_KEY]");
        s = ReplaceCounted(s, BearerRegex(), "bearer_token", "Bearer [REDACTED_TOKEN]");
        s = ReplaceCounted(s, EmailRegex(), "email", "[REDACTED_EMAIL]");
        s = ReplaceCounted(s, SsnRegex(), "ssn", "[REDACTED_SSN]");

        // Luhn-verified credit cards (avoids false positives on timestamps/IDs)
        s = CreditCardCandidateRegex().Replace(s, m =>
        {
            string digits = new string(m.Value.Where(char.IsDigit).ToArray());
            if (digits.Length is >= 13 and <= 19 && PassesLuhn(digits))
            {
                counts["credit_card"] = counts.GetValueOrDefault("credit_card") + 1;
                total++;
                return "[REDACTED_CARD]";
            }
            return m.Value;
        });

        s = ReplaceCounted(s, PhoneRegex(), "phone", "[REDACTED_PHONE]");

        s = Ipv4Regex().Replace(s, m =>
        {
            string ip = m.Value;
            if (preserveLoopbackIps && (ip == "127.0.0.1" || ip == "0.0.0.0" || ip.StartsWith("127.", StringComparison.Ordinal)))
                return ip;
            counts["ipv4"] = counts.GetValueOrDefault("ipv4") + 1;
            total++;
            return "[REDACTED_IP]";
        });

        return new PiiScrubResult(s, total, counts);
    }

    private static bool PassesLuhn(string digits)
    {
        int sum = 0;
        bool alt = false;
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            int d = digits[i] - '0';
            if (alt)
            {
                d *= 2;
                if (d > 9) d -= 9;
            }
            sum += d;
            alt = !alt;
        }
        return sum > 0 && (sum % 10 == 0);
    }
}
