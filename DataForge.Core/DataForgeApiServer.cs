// Copyright (C) 2026 Daniel Elliott / Barrer Software. All rights reserved.
// SPDX-License-Identifier: AGPL-3.0-only OR LicenseRef-DataForge-Commercial

using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace DataForge.Core;

/// <summary>
/// Zero-NuGet embedded TcpListener HTTP/1.1 REST server and dark-mode Studio Workbench
/// for Data Forge (default port 18970, matching ash-forge/catalog.json).
/// </summary>
public sealed class DataForgeApiServer : IAsyncDisposable
{
    private const int MaxBodyBytes = 32 * 1024 * 1024;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly string _workspacePath;
    private readonly string _htmlUi;
    private Task? _acceptLoop;

    public string Host { get; }
    public int Port { get; }
    public string BaseUrl => $"http://{Host}:{Port}";

    public DataForgeApiServer(string host = "127.0.0.1", int port = 18970, string? workspacePath = null)
    {
        Host = string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host.Trim();
        Port = port > 0 ? port : 18970;
        _workspacePath = Path.GetFullPath(string.IsNullOrWhiteSpace(workspacePath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "HavenSuite", "workspaces", "data-forge")
            : workspacePath);
        Directory.CreateDirectory(_workspacePath);

        _htmlUi = LoadEmbeddedUi();
        var ip = Host == "0.0.0.0" ? IPAddress.Any : (IPAddress.TryParse(Host, out var parsed) ? parsed : IPAddress.Loopback);
        _listener = new TcpListener(ip, Port);
    }

    public void Start()
    {
        _listener.Start();
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        if (_acceptLoop != null) { try { await _acceptLoop; } catch { } }
        _cts.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(ct); }
            catch { break; }
            _ = Task.Run(() => HandleClientAsync(client, ct), ct);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        await using (var stream = client.GetStream())
        {
            client.ReceiveTimeout = 20000;
            client.SendTimeout = 20000;
            var req = await ReadHttpRequestAsync(stream, ct);
            if (req == null) return;
            try
            {
                if (req.Method == "OPTIONS")
                {
                    await SendResponseAsync(stream, 204, "No Content", "text/plain", Array.Empty<byte>(), ct);
                    return;
                }
                await RouteRequestAsync(stream, req, ct);
            }
            catch (Exception ex)
            {
                await SendJsonAsync(stream, 500, "Internal Server Error", new { ok = false, error = ex.Message }, ct);
            }
        }
    }

    private async Task RouteRequestAsync(NetworkStream stream, ParsedRequest req, CancellationToken ct)
    {
        string path = req.Path;

        if (req.Method == "GET" && (path == "/" || path == "/index.html"))
        {
            await SendResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(_htmlUi), ct);
            return;
        }

        if (req.Method == "GET" && (path == "/api/health" || path == "/health"))
        {
            await SendJsonAsync(stream, 200, "OK", new
            {
                ok = true,
                service = "data-forge",
                version = "0.1.0",
                runtime = "zero-nuget-dotnet10",
                supported_formats = DatasetExporter.SupportedFormats,
                ash_forge_studios = DatasetExporter.AshForgeStudios,
                workspace = _workspacePath
            }, ct);
            return;
        }

        if (req.Method == "GET" && path == "/api/workspace")
        {
            string rawDir = Path.Combine(_workspacePath, "raw");
            string expDir = Path.Combine(_workspacePath, "exports");
            var rawFiles = Directory.Exists(rawDir)
                ? Directory.GetFiles(rawDir).Select(p => new { name = Path.GetFileName(p), bytes = new FileInfo(p).Length }).OrderBy(x => x.name).ToArray()
                : Array.Empty<object>();
            var exports = Directory.Exists(expDir)
                ? Directory.GetDirectories(expDir).Select(d => new { name = Path.GetFileName(d), files = Directory.GetFiles(d).Length }).OrderByDescending(x => x.name).ToArray()
                : Array.Empty<object>();
            var manifest = MultiFormatIngestor.TryLoadManifest(_workspacePath);
            string card = manifest != null && File.Exists(manifest.DatasetCardPath) ? File.ReadAllText(manifest.DatasetCardPath) : "";

            await SendJsonAsync(stream, 200, "OK", new
            {
                ok = true,
                workspace = _workspacePath,
                raw_files = rawFiles,
                manifest,
                dataset_card = card,
                exports
            }, ct);
            return;
        }

        if (req.Method == "GET" && path == "/api/records")
        {
            var recs = MultiFormatIngestor.LoadCuratedRecords(_workspacePath, maxCount: 200);
            await SendJsonAsync(stream, 200, "OK", new { ok = true, count = recs.Count, records = recs }, ct);
            return;
        }

        if (req.Method == "POST" && path == "/api/demo/seed")
        {
            var r = MultiFormatIngestor.SeedStarterWorkspace(_workspacePath);
            await SendJsonAsync(stream, 200, "OK", new
            {
                ok = true,
                workspace = r.WorkspacePath,
                seeded_files = r.SeededFiles,
                message = $"Seeded {r.SeededFiles} starter datasets (JSONL + CSV + Markdown with planted duplicates, spam & fake PII) into '{r.WorkspacePath}'."
            }, ct);
            return;
        }

        if (req.Method == "POST" && path == "/api/upload")
        {
            using var doc = ParseJsonBody(req.Body);
            string rawName = Path.GetFileName(GetString(doc, "filename", ""));
            string b64 = GetString(doc, "base64", "");
            string ext = Path.GetExtension(rawName).ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(rawName) || !MultiFormatIngestor.SupportedTextExtensions.Contains(ext))
            {
                await SendJsonAsync(stream, 400, "Bad Request", new { ok = false, error = "Supported uploads: .jsonl, .ndjson, .json, .csv, .tsv, .txt, .md, and source code files." }, ct);
                return;
            }
            byte[] bytes;
            try { bytes = Convert.FromBase64String(b64); }
            catch { await SendJsonAsync(stream, 400, "Bad Request", new { ok = false, error = "Invalid base64 payload." }, ct); return; }

            if (bytes.Length == 0 || bytes.Length > 20 * 1024 * 1024)
            {
                await SendJsonAsync(stream, 400, "Bad Request", new { ok = false, error = "Upload must be between 1 byte and 20 MB." }, ct);
                return;
            }

            string stem = Path.GetFileNameWithoutExtension(rawName);
            string safeStem = string.Concat(stem.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
            if (string.IsNullOrWhiteSpace(safeStem)) safeStem = $"upload_{DateTime.UtcNow:yyyyMMdd_HHmmss}";
            string rawDir = Path.Combine(_workspacePath, "raw");
            Directory.CreateDirectory(rawDir);
            string outPath = Path.Combine(rawDir, safeStem + ext);
            File.WriteAllBytes(outPath, bytes);
            await SendJsonAsync(stream, 200, "OK", new { ok = true, filename = Path.GetFileName(outPath), bytes = bytes.Length }, ct);
            return;
        }

        if (req.Method == "POST" && path == "/api/curate")
        {
            using var doc = ParseJsonBody(req.Body);
            var opts = new HygieneOptions(
                DeduplicateExact: GetBool(doc, "deduplicateExact", true),
                DeduplicateNearSimHash: GetBool(doc, "deduplicateNearSimHash", true),
                SimHashMaxHamming: Math.Clamp((int)GetDouble(doc, "simHashMaxHamming", 8), 0, 14),
                ScrubPiiAndSecrets: GetBool(doc, "scrubPiiAndSecrets", true),
                MinChars: Math.Clamp((int)GetDouble(doc, "minChars", 24), 4, 2000),
                MinQualityScore: Math.Clamp(GetDouble(doc, "minQualityScore", 0.35), 0.0, 0.95));

            var logs = new List<string>();
            var manifest = MultiFormatIngestor.CurateWorkspace(_workspacePath, opts, logs.Add);
            await SendJsonAsync(stream, 200, "OK", new { ok = true, manifest, logs }, ct);
            return;
        }

        if (req.Method == "POST" && path == "/api/hygiene/test")
        {
            using var doc = ParseJsonBody(req.Body);
            string textA = GetString(doc, "text", "");
            string textB = GetString(doc, "compareText", "");
            var scrub = PiiSecretScrubber.Scrub(textA);
            var (q, ent, rep, tok, lang) = DatasetQualityEngine.Evaluate(scrub.ScrubbedText);
            ulong hA = DeduplicationEngine.ComputeSimHash64(scrub.ScrubbedText);
            int? hamming = null;
            if (!string.IsNullOrWhiteSpace(textB))
                hamming = DeduplicationEngine.HammingDistance(hA, DeduplicationEngine.ComputeSimHash64(PiiSecretScrubber.Scrub(textB).ScrubbedText));

            await SendJsonAsync(stream, 200, "OK", new
            {
                ok = true,
                scrub,
                quality_score = q,
                entropy_bits = ent,
                repetition_ratio = rep,
                token_estimate = tok,
                language = lang,
                simhash_hex = $"{hA:X16}",
                hamming_distance = hamming
            }, ct);
            return;
        }

        if (req.Method == "POST" && path == "/api/synth/probe")
        {
            using var doc = ParseJsonBody(req.Body);
            string endpoint = GetString(doc, "endpointUrl", "http://127.0.0.1:11436/v1/chat/completions");
            var p = await SyntheticDataGenerator.ProbeLocalEndpointAsync(endpoint);
            await SendJsonAsync(stream, 200, "OK", new { ok = true, reachable = p.Reachable, endpoint = p.Endpoint, models = p.Models }, ct);
            return;
        }

        if (req.Method == "POST" && path == "/api/synth/generate")
        {
            using var doc = ParseJsonBody(req.Body);
            var sreq = new SyntheticGenRequest(
                WorkspacePath: _workspacePath,
                Topic: GetString(doc, "topic", "Sovereign .NET 10 and C++20 AI engineering"),
                Mode: GetString(doc, "mode", "qa"),
                Count: (int)GetDouble(doc, "count", 6),
                EndpointUrl: GetString(doc, "endpointUrl", "http://127.0.0.1:11436/v1/chat/completions"),
                Model: GetString(doc, "model", "default"),
                AllowOfflineFallback: GetBool(doc, "allowOfflineFallback", true));
            var res = await SyntheticDataGenerator.GenerateAsync(sreq, ct);
            await SendJsonAsync(stream, 200, "OK", new { ok = true, result = res }, ct);
            return;
        }

        if (req.Method == "POST" && path == "/api/audit/folder")
        {
            using var doc = ParseJsonBody(req.Body);
            string folder = GetString(doc, "folderPath", _workspacePath);
            if (string.IsNullOrWhiteSpace(folder)) folder = _workspacePath;
            var audit = MultiFormatIngestor.AuditMediaFolder(folder);
            await SendJsonAsync(stream, 200, "OK", new { ok = true, audit }, ct);
            return;
        }

        if (req.Method == "POST" && path == "/api/export")
        {
            using var doc = ParseJsonBody(req.Body);
            var eopts = new ExportOptions(
                WorkspacePath: _workspacePath,
                Format: GetString(doc, "format", "chatml-jsonl"),
                TrainSplitRatio: GetDouble(doc, "trainSplitRatio", 0.90),
                ShuffleSeed: (int)GetDouble(doc, "shuffleSeed", 2026),
                TargetForgeStudio: GetString(doc, "targetForgeStudio", ""));
            var logs = new List<string>();
            var summary = DatasetExporter.Export(eopts, logs.Add);
            await SendJsonAsync(stream, 200, "OK", new { ok = true, summary, logs }, ct);
            return;
        }

        await SendJsonAsync(stream, 404, "Not Found", new { ok = false, error = $"Unknown endpoint: {path}" }, ct);
    }

    private static string LoadEmbeddedUi()
    {
        var asm = Assembly.GetExecutingAssembly();
        using var s = asm.GetManifestResourceStream("DataForge.Core.WebUi.index.html");
        if (s == null) return "<html><body><h1>Data Forge Studio</h1></body></html>";
        using var sr = new StreamReader(s, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    private sealed record ParsedRequest(string Method, string Path, string Body);

    private static async Task<ParsedRequest?> ReadHttpRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        var buf = new byte[8192];
        using var ms = new MemoryStream();
        int headerEnd = -1;
        while (headerEnd < 0)
        {
            int n = await stream.ReadAsync(buf, ct);
            if (n <= 0) return null;
            ms.Write(buf, 0, n);
            if (ms.Length > 65536) return null;
            headerEnd = FindHeaderEnd(ms.GetBuffer(), (int)ms.Length);
        }

        string headerText = Encoding.ASCII.GetString(ms.GetBuffer(), 0, headerEnd);
        string[] lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return null;
        string[] reqLine = lines[0].Split(' ');
        if (reqLine.Length < 2) return null;
        string method = reqLine[0].ToUpperInvariant();
        string fullPath = reqLine[1];
        int qIdx = fullPath.IndexOf('?');
        string path = qIdx >= 0 ? fullPath[..qIdx] : fullPath;

        int contentLen = 0;
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon > 0 && lines[i][..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                int.TryParse(lines[i][(colon + 1)..].Trim(), out contentLen);
        }
        contentLen = Math.Clamp(contentLen, 0, MaxBodyBytes);

        int bodyStart = headerEnd + 4;
        int alreadyHave = (int)ms.Length - bodyStart;
        var bodyBytes = new byte[contentLen];
        if (alreadyHave > 0 && contentLen > 0)
            Buffer.BlockCopy(ms.GetBuffer(), bodyStart, bodyBytes, 0, Math.Min(alreadyHave, contentLen));

        int got = Math.Min(alreadyHave, contentLen);
        while (got < contentLen)
        {
            int n = await stream.ReadAsync(bodyBytes.AsMemory(got, contentLen - got), ct);
            if (n <= 0) break;
            got += n;
        }
        return new ParsedRequest(method, path, contentLen > 0 ? Encoding.UTF8.GetString(bodyBytes, 0, got) : "");
    }

    private static int FindHeaderEnd(byte[] data, int len)
    {
        for (int i = 0; i <= len - 4; i++)
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n') return i;
        return -1;
    }

    private static JsonDocument? ParseJsonBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try { return JsonDocument.Parse(body); } catch { return null; }
    }

    private static string GetString(JsonDocument? doc, string name, string def) =>
        doc != null && doc.RootElement.ValueKind == JsonValueKind.Object &&
        doc.RootElement.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String
            ? (p.GetString() ?? def) : def;

    private static double GetDouble(JsonDocument? doc, string name, double def) =>
        doc != null && doc.RootElement.ValueKind == JsonValueKind.Object &&
        doc.RootElement.TryGetProperty(name, out var p) && p.TryGetDouble(out double v) ? v : def;

    private static bool GetBool(JsonDocument? doc, string name, bool def) =>
        doc != null && doc.RootElement.ValueKind == JsonValueKind.Object &&
        doc.RootElement.TryGetProperty(name, out var p) && (p.ValueKind is JsonValueKind.True or JsonValueKind.False)
            ? p.GetBoolean() : def;

    private static async Task SendJsonAsync(NetworkStream stream, int code, string reason, object payload, CancellationToken ct) =>
        await SendResponseAsync(stream, code, reason, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(payload), ct);

    private static async Task SendResponseAsync(NetworkStream stream, int code, string reason, string contentType, byte[] body, CancellationToken ct)
    {
        string hdr =
            $"HTTP/1.1 {code} {reason}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Access-Control-Allow-Origin: *\r\n" +
            "Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n" +
            "Access-Control-Allow-Headers: Content-Type\r\n" +
            "Cache-Control: no-store\r\n" +
            "Connection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(hdr), ct);
        if (body.Length > 0) await stream.WriteAsync(body, ct);
        await stream.FlushAsync(ct);
    }
}
