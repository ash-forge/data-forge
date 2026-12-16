// Copyright (C) 2026 Daniel Elliott / Barrer Software. All rights reserved.
// SPDX-License-Identifier: AGPL-3.0-only OR LicenseRef-DataForge-Commercial

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using DataForge.Core;
using Microsoft.Win32;
using IOPath = System.IO.Path;

namespace DataForge.App;

public partial class MainWindow : Window
{
    private readonly string _workspacePath;
    private DataForgeApiServer? _server;

    private const int WM_GETMINMAXINFO = 0x0024;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)][return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    public MainWindow()
    {
        InitializeComponent();
        _workspacePath = IOPath.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "HavenSuite", "workspaces", "data-forge");
        Directory.CreateDirectory(_workspacePath);

        SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(this) is HwndSource src) src.AddHook(WndProc);
        };

        Closing += async (_, _) =>
        {
            if (_server != null) await _server.DisposeAsync();
        };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_GETMINMAXINFO)
        {
            IntPtr mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            if (mon != IntPtr.Zero)
            {
                MONITORINFO mi = new() { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(mon, ref mi))
                {
                    MINMAXINFO mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                    mmi.ptMaxPosition.X = Math.Abs(mi.rcWork.Left - mi.rcMonitor.Left);
                    mmi.ptMaxPosition.Y = Math.Abs(mi.rcWork.Top - mi.rcMonitor.Top);
                    mmi.ptMaxSize.X = Math.Abs(mi.rcWork.Right - mi.rcWork.Left);
                    mmi.ptMaxSize.Y = Math.Abs(mi.rcWork.Bottom - mi.rcWork.Top);
                    Marshal.StructureToPtr(mmi, lParam, true);
                }
            }
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var work = SystemParameters.WorkArea;
        if (Width > work.Width - 24) Width = Math.Max(MinWidth, work.Width - 24);
        if (Height > work.Height - 24) Height = Math.Max(MinHeight, work.Height - 24);
        Left = work.Left + Math.Max(0, (work.Width - Width) / 2);
        Top = work.Top + Math.Max(0, (work.Height - Height) / 2);

        RuntimeSubtitle.Text = $".NET {Environment.Version}\n{Environment.ProcessorCount} CPU Threads\nSimHash64 · Luhn PII\n100% Local Sovereign";
        WorkspacePathBox.Text = _workspacePath;
        AuditFolderBox.Text = _workspacePath;

        SelectNav("overview");
        RefreshWorkspace();
        StartServer();
        Activate();
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized) { OuterFrame.CornerRadius = new CornerRadius(0); OuterFrame.BorderThickness = new Thickness(0); BtnMaxRestore.Content = "❐"; }
        else { OuterFrame.CornerRadius = new CornerRadius(10); OuterFrame.BorderThickness = new Thickness(1); BtnMaxRestore.Content = "☐"; }
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaxRestoreClick(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnNavClick(object sender, RoutedEventArgs e) { if (sender is Button b && b.Tag is string k) SelectNav(k); }

    private void SelectNav(string key)
    {
        PanelOverview.Visibility = key == "overview" ? Visibility.Visible : Visibility.Collapsed;
        PanelLab.Visibility = key == "lab" ? Visibility.Visible : Visibility.Collapsed;
        PanelSynth.Visibility = key == "synth" ? Visibility.Visible : Visibility.Collapsed;
        PanelAudit.Visibility = key == "audit" ? Visibility.Visible : Visibility.Collapsed;
        PanelExport.Visibility = key == "export" ? Visibility.Visible : Visibility.Collapsed;

        StyleNav(NavOverview, key == "overview");
        StyleNav(NavLab, key == "lab");
        StyleNav(NavSynth, key == "synth");
        StyleNav(NavAudit, key == "audit");
        StyleNav(NavExport, key == "export");
    }

    private static void StyleNav(Button btn, bool active)
    {
        if (active)
        {
            btn.Background = new LinearGradientBrush(Color.FromArgb(52, 20, 184, 166), Color.FromArgb(42, 56, 189, 248), new Point(0, 0), new Point(1, 1));
            btn.BorderBrush = new SolidColorBrush(Color.FromArgb(125, 20, 184, 166));
            btn.Foreground = Brushes.White;
        }
        else
        {
            btn.Background = Brushes.Transparent;
            btn.BorderBrush = Brushes.Transparent;
            btn.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
        }
    }

    private void StartServer()
    {
        try
        {
            _server = new DataForgeApiServer("127.0.0.1", 18970, _workspacePath);
            _server.Start();
            ServerStatusText.Text = $"Studio API: {_server.BaseUrl}";
            ServerStatusText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            AppendLog($"Embedded Web Workbench live at {_server.BaseUrl}");
        }
        catch (Exception ex)
        {
            ServerStatusText.Text = "Studio API: Port 18970 busy";
            ServerStatusText.Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36));
            AppendLog($"Embedded server note: {ex.Message}");
        }
    }

    private void OnOpenWebClick(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo { FileName = _server?.BaseUrl ?? "http://127.0.0.1:18970", UseShellExecute = true });

    private void OnOpenWorkspaceClick(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo { FileName = _workspacePath, UseShellExecute = true });

    private void OnRefreshClick(object sender, RoutedEventArgs e) => RefreshWorkspace();

    private void RefreshWorkspace()
    {
        var manifest = MultiFormatIngestor.TryLoadManifest(_workspacePath);
        if (manifest != null)
        {
            var r = manifest.Report;
            StatClean.Text = $"{r.KeptCount}/{r.InputCount}";
            StatTokens.Text = $"{r.TotalTokenEstimate:N0}";
            StatRemoved.Text = (r.ExactDuplicatesRemoved + r.NearDuplicatesRemoved + r.LowQualityRemoved + r.LengthFilteredRemoved).ToString();
            StatPii.Text = r.TotalPiiRedactions.ToString();
        }
        else
        {
            string rawDir = IOPath.Combine(_workspacePath, "raw");
            int rawCnt = Directory.Exists(rawDir) ? Directory.GetFiles(rawDir).Length : 0;
            StatClean.Text = $"{rawCnt} raw";
        }
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        ImportFiles(files);
    }

    private void OnImportClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Import Dataset Files", Filter = "Dataset Files (*.jsonl;*.ndjson;*.json;*.csv;*.tsv;*.md;*.txt;*.cs;*.cpp;*.py)|*.jsonl;*.ndjson;*.json;*.csv;*.tsv;*.md;*.txt;*.cs;*.cpp;*.py|All Files (*.*)|*.*", Multiselect = true };
        if (dlg.ShowDialog() == true) ImportFiles(dlg.FileNames);
    }

    private void ImportFiles(IEnumerable<string> files)
    {
        string rawDir = IOPath.Combine(_workspacePath, "raw");
        Directory.CreateDirectory(rawDir);
        foreach (var src in files)
        {
            if (!File.Exists(src)) continue;
            string dest = IOPath.Combine(rawDir, IOPath.GetFileName(src));
            if (!string.Equals(IOPath.GetFullPath(src), IOPath.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
                File.Copy(src, dest, overwrite: true);
            AppendLog($"Imported {IOPath.GetFileName(dest)} ({new FileInfo(dest).Length:N0} B)");
        }
        RefreshWorkspace();
    }

    private async void OnSeedClick(object sender, RoutedEventArgs e)
    {
        var r = await Task.Run(() => MultiFormatIngestor.SeedStarterWorkspace(_workspacePath));
        AppendLog($"Seeded {r.SeededFiles} starter dataset files (with duplicates, spam & fake PII test cases) into {r.WorkspacePath}");
        RefreshWorkspace();
    }

    private async void OnCurateClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var opts = new HygieneOptions(DeduplicateExact: ChkExact.IsChecked == true, DeduplicateNearSimHash: ChkSimHash.IsChecked == true, ScrubPiiAndSecrets: ChkPii.IsChecked == true);
            var m = await Task.Run(() => MultiFormatIngestor.CurateWorkspace(_workspacePath, opts, s => Dispatcher.BeginInvoke(() => AppendLog(s))));
            if (File.Exists(m.DatasetCardPath)) AppendLog("\n" + File.ReadAllText(m.DatasetCardPath));
            RefreshWorkspace();
        }
        catch (Exception ex) { AppendLog($"Curate error: {ex.Message}"); }
    }

    private void OnRunLabClick(object sender, RoutedEventArgs e)
    {
        var scrub = PiiSecretScrubber.Scrub(LabInputA.Text);
        var (q, ent, rep, tok, lang) = DatasetQualityEngine.Evaluate(scrub.ScrubbedText);
        ulong hA = DeduplicationEngine.ComputeSimHash64(scrub.ScrubbedText);
        string hamLine = "";
        if (!string.IsNullOrWhiteSpace(LabInputB.Text))
        {
            ulong hB = DeduplicationEngine.ComputeSimHash64(PiiSecretScrubber.Scrub(LabInputB.Text).ScrubbedText);
            hamLine = $"\nSimHash B:  {hB:X16} | Hamming Distance: {DeduplicationEngine.HammingDistance(hA, hB)} bits";
        }
        LabOutputBox.Text = $"SCRUBBED OUTPUT:\n{scrub.ScrubbedText}\n\nRedactions: {scrub.TotalRedactions} ({string.Join(", ", scrub.CategoryCounts.Select(kv => $"{kv.Key}={kv.Value}"))})\nQuality:    {q:F3} | Entropy: {ent:F2} bits | Repetition: {rep:P1} | Tokens: {tok} | Lang: {lang}\nSimHash A:  {hA:X16}{hamLine}";
    }

    private async void OnProbeLlmClick(object sender, RoutedEventArgs e)
    {
        var p = await SyntheticDataGenerator.ProbeLocalEndpointAsync(SynthEndpointBox.Text);
        SynthOutputBox.Text = p.Reachable ? $"✓ Live local LLM detected at {p.Endpoint}\nModels: {string.Join(", ", p.Models)}" : $"Local LLM offline at {p.Endpoint} — built-in deterministic offline synthesizer is ready.";
    }

    private async void OnSynthGenerateClick(object sender, RoutedEventArgs e)
    {
        BtnSynthRun.IsEnabled = false;
        try
        {
            string mode = (SynthModeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "qa";
            int count = int.TryParse(SynthCountBox.Text, out int c) ? Math.Clamp(c, 1, 40) : 6;
            var res = await SyntheticDataGenerator.GenerateAsync(new SyntheticGenRequest(_workspacePath, SynthTopicBox.Text, mode, count, SynthEndpointBox.Text));
            var sb = new StringBuilder();
            sb.AppendLine($"Generated {res.GeneratedCount} {res.Mode} records via {res.SourceEngine}");
            sb.AppendLine($"Saved to: {res.OutputFile}\n");
            foreach (var rec in res.PreviewRecords.Take(4))
                sb.AppendLine($"[{rec.Id}] Q={rec.QualityScore:F2} Tok={rec.TokenEstimate}\n  Prompt: {rec.Instruction}\n  Output: {rec.Output}\n");
            SynthOutputBox.Text = sb.ToString();
            AppendLog($"Synthesized {res.GeneratedCount} {res.Mode} records via {res.SourceEngine}");
            RefreshWorkspace();
        }
        catch (Exception ex) { SynthOutputBox.Text = $"Error: {ex.Message}"; }
        finally { BtnSynthRun.IsEnabled = true; }
    }

    private async void OnAuditFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            string folder = string.IsNullOrWhiteSpace(AuditFolderBox.Text) ? _workspacePath : AuditFolderBox.Text.Trim();
            var a = await Task.Run(() => MultiFormatIngestor.AuditMediaFolder(folder));
            var sb = new StringBuilder();
            sb.AppendLine($"Root: {a.RootFolder}");
            sb.AppendLine($"Total Files: {a.TotalFiles} ({a.TotalBytes / 1024.0:F1} KB) | Exact Dups: {a.ExactDuplicatesFound} | Uncaptioned Media: {a.MissingCaptionMediaCount}\n");
            sb.AppendLine("Recommended Ash Forge Studio Routing:");
            foreach (var kv in a.RecommendedStudioCounts) sb.AppendLine($"  -> {kv.Key}: {kv.Value} file(s)");
            sb.AppendLine("\nSample Audited Files:");
            foreach (var f in a.Files.Take(25)) sb.AppendLine($"  [{f.Modality,-5}] {f.RelativePath} ({f.Bytes / 1024.0:F1} KB){(f.IsExactDuplicate ? " [DUP]" : "")}");
            AuditOutputBox.Text = sb.ToString();
        }
        catch (Exception ex) { AuditOutputBox.Text = $"Audit error: {ex.Message}"; }
    }

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        try
        {
            string fmt = (ExpFormatCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "chatml-jsonl";
            double split = double.TryParse(ExpSplitBox.Text, out double s) ? Math.Clamp(s, 0.5, 0.98) : 0.90;
            string studio = (ExpStudioCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            var sum = await Task.Run(() => DatasetExporter.Export(new ExportOptions(_workspacePath, fmt, split, 2026, studio), msg => Dispatcher.BeginInvoke(() => AppendLog(msg))));
            ExportOutputBox.Text = $"Format:     {sum.Format}\nTrain:      {sum.TrainPath} ({sum.TrainCount} rows)\nEval:       {sum.EvalPath} ({sum.EvalCount} rows)\n" +
                (sum.TarPath != null ? $"POSIX TAR:  {sum.TarPath}\n" : "") +
                $"Total Size: {sum.TotalBytes:N0} bytes\nSHA-256:    {sum.Sha256}\n" +
                (sum.RoutedStudioPath != null ? $"Routed To:  {sum.RoutedStudioPath}" : "");
        }
        catch (Exception ex) { ExportOutputBox.Text = $"Export error: {ex.Message}"; }
    }

    private void AppendLog(string line) { LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}"); LogBox.ScrollToEnd(); }
}
