using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace RayanAfzarGameScanner;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

public sealed class MainForm : Form
{
    private readonly CheckedListBox drives = new() { CheckOnClick = true, Height = 95, Width = 420 };
    private readonly Button scanButton = new() { Text = "شروع اسکن", Width = 130, Height = 38 };
    private readonly Button cancelButton = new() { Text = "توقف", Width = 100, Height = 38, Enabled = false };
    private readonly Button openButton = new() { Text = "باز کردن پوشه خروجی", Width = 160, Height = 38 };
    private readonly ProgressBar progress = new() { Height = 18, Dock = DockStyle.Top, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 0 };
    private readonly Label status = new() { AutoSize = true, Text = "درایوهای موردنظر را انتخاب کنید." };
    private readonly DataGridView results = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect };
    private CancellationTokenSource? cts;
    private string outputDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    public MainForm()
    {
        Text = "اسکنر هوشمند بازی | رایان افزار";
        Width = 1050; Height = 720; MinimumSize = new Size(850, 580);
        RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        Font = new Font("Segoe UI", 9.5F);
        BackColor = Color.FromArgb(246, 249, 254);
        var top = new Panel { Dock = DockStyle.Top, Height = 205, Padding = new Padding(18), BackColor = Color.White };
        var title = new Label { Text = "اسکنر جامع بازی‌های پلی‌استیشن و ایکس‌باکس", Font = new Font("Segoe UI", 17, FontStyle.Bold), AutoSize = true, ForeColor = Color.FromArgb(18, 59, 112), Location = new Point(18, 12) };
        var hint = new Label { Text = "پوشه‌های تو در تو اسکن می‌شوند؛ فایل‌های چندتکه، آپدیت و DLC با شناسه بازی گروه‌بندی می‌شوند.", AutoSize = true, Location = new Point(20, 52), ForeColor = Color.FromArgb(80, 95, 115) };
        var driveLabel = new Label { Text = "درایوها:", AutoSize = true, Location = new Point(20, 88) };
        drives.Location = new Point(20, 110);
        foreach (var d in DriveInfo.GetDrives().Where(x => x.IsReady)) drives.Items.Add($"{d.Name}  ({d.DriveType})", false);
        scanButton.Location = new Point(465, 112); scanButton.BackColor = Color.FromArgb(23, 105, 224); scanButton.ForeColor = Color.White; scanButton.FlatStyle = FlatStyle.Flat;
        cancelButton.Location = new Point(605, 112);
        openButton.Location = new Point(715, 112);
        status.Location = new Point(20, 165);
        top.Controls.AddRange([title, hint, driveLabel, drives, scanButton, cancelButton, openButton, status]);
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(12), BackColor = Color.White };
        bottom.Controls.Add(progress);
        Controls.Add(results); Controls.Add(bottom); Controls.Add(top);
        results.Columns.Add("title", "عنوان بازی"); results.Columns.Add("platform", "پلتفرم"); results.Columns.Add("ids", "شناسه"); results.Columns.Add("files", "تعداد فایل"); results.Columns.Add("size", "حجم تقریبی");
        scanButton.Click += async (_, _) => await StartScan();
        cancelButton.Click += (_, _) => cts?.Cancel();
        openButton.Click += (_, _) => { Directory.CreateDirectory(outputDir); System.Diagnostics.Process.Start("explorer.exe", outputDir); };
    }

    private async Task StartScan()
    {
        var roots = drives.CheckedItems.Cast<string>().Select(x => x[..x.IndexOf("  (")]).ToArray();
        if (roots.Length == 0) { MessageBox.Show("حداقل یک درایو را انتخاب کنید."); return; }
        cts = new CancellationTokenSource(); scanButton.Enabled = false; cancelButton.Enabled = true;
        progress.Style = ProgressBarStyle.Marquee; progress.MarqueeAnimationSpeed = 28;
        results.Rows.Clear();
        var reporter = new Progress<ScanProgress>(p => status.Text = $"در حال بررسی: {p.Files:N0} فایل | بازی‌های شناسایی‌شده: {p.Games:N0} | {p.Current}");
        try
        {
            var data = await Task.Run(() => Scanner.Scan(roots, reporter, cts.Token), cts.Token);
            foreach (var g in data.Items.OrderBy(x => x.Platform).ThenBy(x => x.Title))
                results.Rows.Add(g.Title, g.Platform, string.Join(", ", g.Ids), g.Files.Count, FormatBytes(g.Bytes));
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var jsonPath = Path.Combine(outputDir, $"rayan-afzar-games-{stamp}.json");
            var csvPath = Path.Combine(outputDir, $"rayan-afzar-games-{stamp}.csv");
            var errPath = Path.Combine(outputDir, $"rayan-afzar-scan-errors-{stamp}.csv");
            var json = new { schema = "rayan-afzar-game-catalog-v2", created_at = DateTimeOffset.Now, source = roots, scanned_files = data.Scanned, unique_games = data.Items.Count, items = data.Items.Select(g => new { title = g.Title, platform = g.Platform, files = g.Files.Count, bytes = g.Bytes, ids = g.Ids, paths = g.Files.Select(f => f.Path).ToArray(), review = g.Review }) };
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), new UTF8Encoding(true));
            var csv = new StringBuilder("Title,Platform,IDs,FileCount,Bytes,Review,Paths\r\n");
            foreach (var g in data.Items) csv.AppendLine(string.Join(',', new[] { g.Title, g.Platform, string.Join(";", g.Ids), g.Files.Count.ToString(), g.Bytes.ToString(), g.Review, string.Join(";", g.Files.Select(f => f.Path)) }.Select(Csv)));
            File.WriteAllText(csvPath, csv.ToString(), new UTF8Encoding(true));
            File.WriteAllText(errPath, "Path,Error\r\n" + string.Join("\r\n", data.Errors.Select(e => Csv(e.Path) + "," + Csv(e.Error))), new UTF8Encoding(true));
            status.Text = $"پایان اسکن: {data.Scanned:N0} فایل بررسی شد؛ {data.Items.Count:N0} عنوان یکتا شناسایی شد.";
            MessageBox.Show($"اسکن تمام شد.\nتعداد فایل‌ها: {data.Scanned:N0}\nبازی‌های یکتا: {data.Items.Count:N0}\n\nخروجی‌ها روی دسکتاپ ذخیره شدند.", "رایان افزار", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (OperationCanceledException) { status.Text = "اسکن توسط کاربر متوقف شد."; }
        catch (Exception ex) { MessageBox.Show(ex.Message, "خطا", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally { progress.Style = ProgressBarStyle.Blocks; progress.MarqueeAnimationSpeed = 0; scanButton.Enabled = true; cancelButton.Enabled = false; cts?.Dispose(); cts = null; }
    }

    private static string Csv(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
    private static string FormatBytes(long b) => b >= 1024L*1024*1024 ? $"{b/1024d/1024/1024:0.0} GB" : $"{b/1024d/1024:0.0} MB";
}

record ScanProgress(long Files, int Games, string Current);
record ScanError(string Path, string Error);
sealed class GameGroup { public string Title="نامشخص"; public string Platform="نامشخص"; public HashSet<string> Ids=new(); public List<FileEntry> Files=new(); public long Bytes; public string Review=""; }
record FileEntry(string Path, long Bytes);
sealed class ScanResult { public long Scanned; public List<GameGroup> Items=new(); public List<ScanError> Errors=new(); }

static class Scanner
{
    static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".pkg", ".iso", ".zip", ".rar", ".7z", ".001", ".002", ".r00", ".r01", ".z01", ".part", ".bin", ".rap", ".pbp", ".cue", ".chd", ".wbfs", ".xci", ".nsp", ".wud", ".wua" };
    static readonly Regex IdRx = new(@"(?i)(PPSA\d{5}|CUSA\d{5}|NPUB\d{5}|NPEB\d{5}|BLUS\d{5}|BLES\d{5}|BCUS\d{5}|B (?:LES|LUS)\d{5})", RegexOptions.Compiled);
    static readonly Regex PartRx = new(@"(?i)(?:[_ .-](?:part)?\d{1,3}|\.\d{3}|\(\d+\))$");
    static readonly string[] Noise = ["UPDATE","PATCH","DLC","ADDON","ADD-ON","UNLOCK","FIX","BACKPORT","FW","PKG","GAME","PS4","PS5","PS3","PS2","XBOX","PART","DISC","DISK","COMPLETE","EDITION","SCENE","IRANISUB","ZIRNEVIS"];

    public static ScanResult Scan(string[] roots, IProgress<ScanProgress> progress, CancellationToken token)
    {
        var result = new ScanResult(); var groups = new Dictionary<string, GameGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var folder = pending.Pop();
                try
                {
                    foreach (var sub in Directory.EnumerateDirectories(folder)) pending.Push(sub);
                }
                catch (Exception ex) { result.Errors.Add(new(folder, ex.Message)); }
                IEnumerable<string> paths;
                try { paths = Directory.EnumerateFiles(folder); }
                catch (Exception ex) { result.Errors.Add(new(folder, ex.Message)); continue; }
                foreach (var path in paths)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var ext = Path.GetExtension(path);
                        if (!Extensions.Contains(ext)) continue;
                        var info = new FileInfo(path); result.Scanned++;
                        var all = path.Replace('/', '\\'); var ids = IdRx.Matches(all).Cast<Match>().Select(m => m.Value.Replace(" ", "").ToUpperInvariant()).Distinct().ToArray();
                        var platform = DetectPlatform(ids, all);
                        var title = GetTitle(path);
                        var key = ids.Length > 0 ? ids[0] : platform + "|" + Normalize(title);
                        if (!groups.TryGetValue(key, out var g)) { g = new GameGroup { Title = title, Platform = platform }; groups[key] = g; }
                        if (g.Title.Length < 3 || IsGeneric(g.Title)) g.Title = title;
                        foreach (var id in ids) g.Ids.Add(id);
                        if (g.Platform == "نامشخص" && platform != "نامشخص") g.Platform = platform;
                        g.Files.Add(new(path, info.Length)); g.Bytes += info.Length;
                        if (IsSidecar(path)) g.Review = "شامل فایل جانبی/آپدیت/DLC؛ با شناسه اصلی گروه‌بندی شده";
                    }
                    catch (Exception ex) { result.Errors.Add(new(path, ex.Message)); }
                    if (result.Scanned % 100 == 0) progress.Report(new(result.Scanned, groups.Count, path));
                }
            }
        }
        result.Items = groups.Values.OrderBy(g => g.Platform).ThenBy(g => g.Title).ToList();
        progress.Report(new(result.Scanned, result.Items.Count, "پایان")); return result;
    }

    static string DetectPlatform(string[] ids, string path)
    {
        var s = string.Join(" ", ids) + " " + path.ToUpperInvariant();
        if (s.Contains("PPSA") || s.Contains("PS5")) return "PS5";
        if (s.Contains("CUSA") || s.Contains("PS4")) return "PS4";
        if (s.Contains("NPUB") || s.Contains("NPEB") || s.Contains("BLUS") || s.Contains("BLES") || s.Contains("PS3")) return "PS3";
        if (s.Contains("PS2") || Path.GetExtension(path).Equals(".chd", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".wbfs", StringComparison.OrdinalIgnoreCase)) return "PS2 / کنسول دیگر";
        if (s.Contains("XBOX") || s.Contains("XCI") || s.Contains("NSP")) return "Xbox / کنسول دیگر";
        return "نامشخص";
    }
    static string GetTitle(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var id = IdRx.Match(path); if (id.Success) name = name.Replace(id.Value, " ", StringComparison.OrdinalIgnoreCase);
        name = Regex.Replace(name, @"(?i)\b(A\d{4,}|V\d{4,}|EP\d{4}|UP\d{4}|CUSA\d{5}|PPSA\d{5})\b", " ");
        name = Regex.Replace(name, @"(?i)\b(UPDATE|PATCH|DLC|UNLOCK|FIX|BACKPORT|PKG|GAME|PS[2345]|XBOX|IRANISUB|ZIRNEVIS|PART\d*|DISC\d*)\b", " ");
        name = PartRx.Replace(name, " "); name = Regex.Replace(name, @"[_ .-]+", " ").Trim();
        if (name.Length < 3 || IsGeneric(name))
        {
            var dirs = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Reverse().Skip(1);
            name = dirs.FirstOrDefault(x => x.Length > 2 && !IsGeneric(x)) ?? "عنوان نیازمند بررسی";
        }
        return name;
    }
    static bool IsGeneric(string s) => Regex.IsMatch(s, @"(?i)^(eboot|patch|update|dlc|game|ps4 games|files|pkg|part\d+|[0-9]+)$");
    static string Normalize(string s) => Regex.Replace(s.ToUpperInvariant(), @"[^A-Z0-9آ-ی]", "");
    static bool IsSidecar(string p) => Regex.IsMatch(p, @"(?i)(DLC|UPDATE|PATCH|UNLOCK|FIX|BACKPORT|PART\d|\.00\d$)");
}
