using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace RayanAfzarGameScanner;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

public sealed class MainForm : Form
{
    private readonly ListBox rootsList = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly CheckedListBox driveList = new() { Dock = DockStyle.Fill, CheckOnClick = true, BorderStyle = BorderStyle.FixedSingle };
    private readonly TextBox networkPath = new() { Width = 290, PlaceholderText = @"\\192.168.1.13\share\folder", RightToLeft = RightToLeft.No };
    private readonly TextBox searchBox = new() { Width = 240, PlaceholderText = "جست‌وجو در نتایج..." };
    private readonly Button scanButton = new() { Text = "▶  شروع اسکن", Width = 132, Height = 40 };
    private readonly Button pauseButton = new() { Text = "Ⅱ  مکث", Width = 100, Height = 40, Enabled = false };
    private readonly Button stopButton = new() { Text = "■  توقف", Width = 100, Height = 40, Enabled = false };
    private readonly Button addPathButton = new() { Text = "افزودن مسیر شبکه", Width = 130, Height = 34 };
    private readonly Button addFolderButton = new() { Text = "انتخاب پوشه...", Width = 125, Height = 34 };
    private readonly Button addDrivesButton = new() { Text = "افزودن درایوهای انتخابی", Width = 180, Height = 34 };
    private readonly Button removeRootButton = new() { Text = "حذف مسیر انتخابی", Width = 130, Height = 34 };
    private readonly Button outputButton = new() { Text = "محل ذخیره گزارش", Width = 145, Height = 34 };
    private readonly Button openOutputButton = new() { Text = "باز کردن خروجی", Width = 130, Height = 34 };
    private readonly ProgressBar progress = new() { Dock = DockStyle.Fill, Height = 12, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 0 };
    private readonly Label status = new() { AutoSize = true, Text = "برای شروع، یک یا چند درایو یا مسیر پوشه اضافه کنید." };
    private readonly Label filesValue = new() { Text = "۰", AutoSize = true };
    private readonly Label gamesValue = new() { Text = "۰", AutoSize = true };
    private readonly Label errorsValue = new() { Text = "۰", AutoSize = true };
    private readonly Label currentPath = new() { Text = "آماده", AutoEllipsis = true, Dock = DockStyle.Fill };
    private readonly DataGridView results = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
        AllowUserToDeleteRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        BackgroundColor = Color.White, BorderStyle = BorderStyle.None,
        EnableHeadersVisualStyles = false, MultiSelect = false
    };

    private CancellationTokenSource? cts;
    private ManualResetEventSlim? pauseGate;
    private string outputDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    private List<GameGroup> lastItems = new();
    private bool paused;

    private static readonly Color Navy = Color.FromArgb(18, 59, 112);
    private static readonly Color Blue = Color.FromArgb(23, 105, 224);
    private static readonly Color Pale = Color.FromArgb(239, 246, 255);
    private static readonly Color Ink = Color.FromArgb(32, 48, 70);
    private static readonly Color Muted = Color.FromArgb(105, 121, 142);

    public MainForm()
    {
        Text = "Rayan Afzar | Game Scanner";
        Width = 1220; Height = 820; MinimumSize = new Size(980, 680);
        StartPosition = FormStartPosition.CenterScreen;
        RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        Font = new Font("Segoe UI", 9.5F);
        BackColor = Color.FromArgb(245, 248, 253);

        BuildLayout();
        LoadDrives();

        scanButton.Click += async (_, _) => await StartScan();
        pauseButton.Click += (_, _) => TogglePause();
        stopButton.Click += (_, _) => cts?.Cancel();
        addPathButton.Click += (_, _) => AddNetworkPath();
        addFolderButton.Click += (_, _) => AddFolder();
        addDrivesButton.Click += (_, _) => AddCheckedDrives();
        removeRootButton.Click += (_, _) => { if (rootsList.SelectedIndex >= 0) rootsList.Items.RemoveAt(rootsList.SelectedIndex); };
        outputButton.Click += (_, _) => ChooseOutput();
        openOutputButton.Click += (_, _) => OpenOutput();
        searchBox.TextChanged += (_, _) => FilterResults();
    }

    private void BuildLayout()
    {
        var header = new Panel { Dock = DockStyle.Top, Height = 104, BackColor = Navy, Padding = new Padding(26, 17, 26, 12) };
        var title = new Label { Text = "اسکنر هوشمند بازی‌های رایان افزار", ForeColor = Color.White, Font = new Font("Segoe UI", 19, FontStyle.Bold), AutoSize = true, Location = new Point(24, 14) };
        var subtitle = new Label { Text = "اسکن عمیق هاردها و مسیرهای شبکه‌ای • تشخیص شناسه‌های بازی • گزارش دقیق فایل‌ها", ForeColor = Color.FromArgb(211, 227, 249), AutoSize = true, Location = new Point(27, 56) };
        header.Controls.AddRange([title, subtitle]);

        var rootPanel = CardPanel();
        rootPanel.Dock = DockStyle.Right; rootPanel.Width = 360; rootPanel.Padding = new Padding(16);
        var rootTitle = SectionTitle("منابع اسکن");
        var driveTitle = SmallLabel("درایوهای قابل دسترس");
        var driveButtons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        addDrivesButton.Width = 180; addDrivesButton.Height = 32;
        driveButtons.Controls.Add(addDrivesButton);
        var pathTitle = SmallLabel("مسیر شبکه یا پوشه");
        var pathRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        addPathButton.Height = 32; pathRow.Controls.Add(addPathButton);
        var rootActions = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        addFolderButton.Height = 32; removeRootButton.Height = 32;
        rootActions.Controls.Add(addFolderButton); rootActions.Controls.Add(removeRootButton);
        var rootLabel = SmallLabel("مسیرهای انتخاب‌شده");
        rootsList.Height = 130; rootsList.Dock = DockStyle.Top; rootsList.HorizontalScrollbar = true;
        var driveContainer = new Panel { Dock = DockStyle.Top, Height = 112 };
        driveContainer.Controls.Add(driveList);
        rootPanel.Controls.Add(rootsList);
        rootPanel.Controls.Add(rootLabel);
        rootPanel.Controls.Add(rootActions);
        rootPanel.Controls.Add(pathRow);
        rootPanel.Controls.Add(networkPath);
        rootPanel.Controls.Add(pathTitle);
        rootPanel.Controls.Add(driveButtons);
        rootPanel.Controls.Add(driveTitle);
        rootPanel.Controls.Add(driveContainer);
        rootPanel.Controls.Add(rootTitle);

        var main = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 16, 12, 16) };
        var cards = new TableLayoutPanel { Dock = DockStyle.Top, Height = 94, ColumnCount = 3, RowCount = 1, BackColor = Color.Transparent };
        cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
        cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
        cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
        cards.Controls.Add(MetricCard("فایل‌های بررسی‌شده", filesValue, Blue), 0, 0);
        cards.Controls.Add(MetricCard("گروه‌های شناسایی‌شده", gamesValue, Navy), 1, 0);
        cards.Controls.Add(MetricCard("خطاهای دسترسی", errorsValue, Color.FromArgb(190, 105, 32)), 2, 0);

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 58, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 8, 0, 0) };
        StylePrimary(scanButton);
        StyleSecondary(pauseButton); StyleSecondary(stopButton);
        toolbar.Controls.Add(scanButton); toolbar.Controls.Add(pauseButton); toolbar.Controls.Add(stopButton);
        toolbar.Controls.Add(outputButton); toolbar.Controls.Add(openOutputButton);

        var searchRow = new Panel { Dock = DockStyle.Top, Height = 44 };
        searchRow.Controls.Add(searchBox);
        searchBox.Location = new Point(0, 5);

        var statusPanel = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(8), BackColor = Color.White };
        var progressPanel = new Panel { Dock = DockStyle.Bottom, Height = 18 };
        progressPanel.Controls.Add(progress);
        statusPanel.Controls.Add(currentPath);
        statusPanel.Controls.Add(status);
        status.Location = new Point(8, 8);
        currentPath.Location = new Point(8, 32);
        statusPanel.Controls.Add(progressPanel);

        results.Columns.Add("title", "عنوان تقریبی");
        results.Columns.Add("platform", "پلتفرم");
        results.Columns.Add("ids", "شناسه بازی");
        results.Columns.Add("files", "تعداد فایل");
        results.Columns.Add("size", "حجم مجموع");
        results.Columns["ids"]!.FillWeight = 130;
        results.ColumnHeadersDefaultCellStyle.BackColor = Pale;
        results.ColumnHeadersDefaultCellStyle.ForeColor = Navy;
        results.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        results.DefaultCellStyle.ForeColor = Ink;
        results.DefaultCellStyle.SelectionBackColor = Color.FromArgb(220, 235, 255);
        results.DefaultCellStyle.SelectionForeColor = Ink;
        results.RowTemplate.Height = 32;

        main.Controls.Add(results);
        main.Controls.Add(searchRow);
        main.Controls.Add(toolbar);
        main.Controls.Add(cards);
        main.Controls.Add(statusPanel);

        Controls.Add(main);
        Controls.Add(rootPanel);
        Controls.Add(header);
    }

    private static Panel CardPanel() => new() { BackColor = Color.White, Margin = new Padding(0), Padding = new Padding(12) };
    private static Label SectionTitle(string text) => new() { Text = text, Dock = DockStyle.Top, Height = 34, Font = new Font("Segoe UI", 12, FontStyle.Bold), ForeColor = Navy, TextAlign = ContentAlignment.MiddleRight };
    private static Label SmallLabel(string text) => new() { Text = text, Dock = DockStyle.Top, Height = 26, Font = new Font("Segoe UI", 9, FontStyle.Bold), ForeColor = Ink, TextAlign = ContentAlignment.MiddleRight };

    private static Control MetricCard(string caption, Label value, Color accent)
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = new Padding(4, 0, 4, 0), Padding = new Padding(12) };
        var stripe = new Panel { Dock = DockStyle.Right, Width = 5, BackColor = accent };
        var title = new Label { Text = caption, Dock = DockStyle.Top, Height = 27, ForeColor = Muted, TextAlign = ContentAlignment.MiddleRight };
        value.Dock = DockStyle.Fill; value.Font = new Font("Segoe UI", 19, FontStyle.Bold); value.ForeColor = accent; value.TextAlign = ContentAlignment.MiddleRight;
        panel.Controls.Add(value); panel.Controls.Add(title); panel.Controls.Add(stripe);
        return panel;
    }

    private static void StylePrimary(Button b)
    {
        b.BackColor = Blue; b.ForeColor = Color.White; b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0; b.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        b.Cursor = Cursors.Hand;
    }
    private static void StyleSecondary(Button b)
    {
        b.BackColor = Pale; b.ForeColor = Navy; b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 246); b.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        b.Cursor = Cursors.Hand;
    }

    private void LoadDrives()
    {
        foreach (var d in DriveInfo.GetDrives())
        {
            try { if (d.IsReady) driveList.Items.Add($"{d.Name}  ({d.DriveType})"); }
            catch { }
        }
    }

    private void AddCheckedDrives()
    {
        foreach (var item in driveList.CheckedItems)
        {
            var root = item.ToString()!.Split("  (")[0];
            AddRoot(root);
        }
    }

    private void AddFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "پوشه یا مسیر شبکه را انتخاب کنید", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) AddRoot(dialog.SelectedPath);
    }

    private void AddNetworkPath()
    {
        var path = networkPath.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!path.StartsWith(@"\\", StringComparison.Ordinal) && !Path.IsPathRooted(path))
        {
            MessageBox.Show("مسیر باید یک مسیر معتبر ویندوز یا UNC باشد؛ مانند \\\\192.168.1.13\\share\\folder", "مسیر نامعتبر");
            return;
        }
        AddRoot(path);
        networkPath.Clear();
    }

    private void AddRoot(string path)
    {
        if (rootsList.Items.Cast<object>().Any(x => string.Equals(x.ToString(), path, StringComparison.OrdinalIgnoreCase))) return;
        rootsList.Items.Add(path);
    }

    private void ChooseOutput()
    {
        using var dialog = new FolderBrowserDialog { Description = "محل ذخیره گزارش‌های JSON و CSV را انتخاب کنید", UseDescriptionForTitle = true, SelectedPath = outputDir };
        if (dialog.ShowDialog(this) == DialogResult.OK) outputDir = dialog.SelectedPath;
    }

    private void OpenOutput()
    {
        try { Directory.CreateDirectory(outputDir); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", outputDir) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "خطا"); }
    }

    private async Task StartScan()
    {
        var roots = rootsList.Items.Cast<string>().ToArray();
        if (roots.Length == 0) { MessageBox.Show("ابتدا حداقل یک درایو یا مسیر پوشه اضافه کنید."); return; }
        cts = new CancellationTokenSource();
        pauseGate = new ManualResetEventSlim(true);
        paused = false;
        scanButton.Enabled = false; pauseButton.Enabled = true; stopButton.Enabled = true;
        pauseButton.Text = "Ⅱ  مکث";
        progress.Style = ProgressBarStyle.Marquee; progress.MarqueeAnimationSpeed = 24;
        results.Rows.Clear(); filesValue.Text = "۰"; gamesValue.Text = "۰"; errorsValue.Text = "۰";
        var reporter = new Progress<ScanProgress>(p =>
        {
            filesValue.Text = p.Files.ToString("N0");
            gamesValue.Text = p.Games.ToString("N0");
            errorsValue.Text = p.Errors.ToString("N0");
            status.Text = $"در حال اسکن • {p.Files:N0} فایل بررسی شده • {p.Games:N0} گروه";
            currentPath.Text = p.Current;
        });
        try
        {
            var data = await Task.Run(() => Scanner.Scan(roots, reporter, cts.Token, pauseGate));
            lastItems = data.Items;
            PopulateResults(lastItems);
            SaveReports(data, roots);
            status.Text = $"اسکن پایان یافت • {data.Scanned:N0} فایل • {data.Items.Count:N0} گروه • {data.Errors.Count:N0} خطا";
            currentPath.Text = "گزارش‌ها در مسیر انتخاب‌شده ذخیره شدند.";
            MessageBox.Show($"اسکن تمام شد.\nفایل‌های بررسی‌شده: {data.Scanned:N0}\nگروه‌های شناسایی‌شده: {data.Items.Count:N0}\nخطاها: {data.Errors.Count:N0}\n\nمحل ذخیره: {outputDir}", "رایان افزار", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (OperationCanceledException) { status.Text = "اسکن توسط کاربر متوقف شد."; currentPath.Text = "عملیات متوقف شد."; }
        catch (Exception ex) { MessageBox.Show(ex.Message, "خطا", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally
        {
            progress.Style = ProgressBarStyle.Blocks; progress.MarqueeAnimationSpeed = 0;
            scanButton.Enabled = true; pauseButton.Enabled = false; stopButton.Enabled = false;
            cts?.Dispose(); cts = null; pauseGate?.Dispose(); pauseGate = null; paused = false;
        }
    }

    private void TogglePause()
    {
        if (pauseGate == null) return;
        if (!paused) { paused = true; pauseGate.Reset(); pauseButton.Text = "▶  ادامه"; status.Text = "اسکن مکث شده است."; }
        else { paused = false; pauseGate.Set(); pauseButton.Text = "Ⅱ  مکث"; }
    }

    private void PopulateResults(IEnumerable<GameGroup> items)
    {
        results.Rows.Clear();
        foreach (var g in items.OrderBy(x => x.Platform).ThenBy(x => x.Title))
            results.Rows.Add(g.Title, g.Platform, string.Join(", ", g.Ids), g.Files.Count, FormatBytes(g.Bytes));
    }

    private void FilterResults()
    {
        if (lastItems.Count == 0) return;
        var q = searchBox.Text.Trim();
        PopulateResults(lastItems.Where(g => string.IsNullOrEmpty(q) ||
            g.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            g.Platform.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            g.Ids.Any(id => id.Contains(q, StringComparison.OrdinalIgnoreCase))));
    }

    private void SaveReports(ScanResult data, string[] roots)
    {
        Directory.CreateDirectory(outputDir);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var jsonPath = Path.Combine(outputDir, $"rayan-afzar-games-{stamp}.json");
        var csvPath = Path.Combine(outputDir, $"rayan-afzar-games-{stamp}.csv");
        var errPath = Path.Combine(outputDir, $"rayan-afzar-scan-errors-{stamp}.csv");
        var json = new
        {
            schema = "rayan-afzar-game-scan-v3",
            created_at = DateTimeOffset.Now,
            source = roots,
            scanned_files = data.Scanned,
            unique_groups = data.Items.Count,
            errors = data.Errors.Count,
            items = data.Items.Select(g => new
            {
                title = g.Title, platform = g.Platform, files = g.Files.Count, bytes = g.Bytes,
                ids = g.Ids.OrderBy(x => x).ToArray(),
                paths = g.Files.Select(f => new { path = f.Path, bytes = f.Bytes }).ToArray(),
                review = g.Review
            })
        };
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(json, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }), new UTF8Encoding(true));

        var csv = new StringBuilder("Title,Platform,IDs,FileCount,Bytes,Review,Paths\r\n");
        foreach (var g in data.Items)
            csv.AppendLine(string.Join(',', new[] { g.Title, g.Platform, string.Join(";", g.Ids), g.Files.Count.ToString(), g.Bytes.ToString(), g.Review, string.Join(";", g.Files.Select(f => f.Path)) }.Select(Csv)));
        File.WriteAllText(csvPath, csv.ToString(), new UTF8Encoding(true));
        File.WriteAllText(errPath, "Path,Error\r\n" + string.Join("\r\n", data.Errors.Select(e => Csv(e.Path) + "," + Csv(e.Error))), new UTF8Encoding(true));
    }

    private static string Csv(string? s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
    private static string FormatBytes(long b) => b >= 1024L * 1024 * 1024 ? $"{b / 1024d / 1024 / 1024:0.0} GB" : $"{b / 1024d / 1024:0.0} MB";
}

record ScanProgress(long Files, int Games, int Errors, string Current);
record ScanError(string Path, string Error);
record FileEntry(string Path, long Bytes);
sealed class GameGroup
{
    public string Title = "نامشخص";
    public string Platform = "نامشخص";
    public HashSet<string> Ids = new(StringComparer.OrdinalIgnoreCase);
    public List<FileEntry> Files = new();
    public long Bytes;
    public string Review = "";
}
sealed class ScanResult { public long Scanned; public List<GameGroup> Items = new(); public List<ScanError> Errors = new(); }

static class Scanner
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pkg", ".ffpfsc", ".ffpkg", ".iso", ".zip", ".rar", ".7z", ".001", ".002", ".r00", ".r01", ".z01",
        ".part", ".bin", ".rap", ".pbp", ".cue", ".chd", ".wbfs", ".xci", ".nsp", ".wud", ".wua"
    };
    private static readonly Regex IdRx = new(@"(?i)(PPSA\d{5}|CUSA\d{5}|NPUB\d{5}|NPEB\d{5}|BLUS\d{5}|BLES\d{5}|BCUS\d{5}|B(?:LES|LUS)\d{5})", RegexOptions.Compiled);
    private static readonly Regex PartRx = new(@"(?i)(?:[_ .-](?:part)?\d{1,3}|\.0\d{2}|\(\d+\))$");
    private static readonly Regex SidecarRx = new(@"(?i)(DLC|UPDATE|PATCH|UNLOCK|FIX|BACKPORT|PART\d|\.00\d$)");

    public static ScanResult Scan(string[] roots, IProgress<ScanProgress> progress, CancellationToken token, ManualResetEventSlim pauseGate)
    {
        var result = new ScanResult();
        var groups = new Dictionary<string, GameGroup>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                pauseGate.Wait(token);
                var folder = pending.Pop();
                try
                {
                    var full = Path.GetFullPath(folder);
                    if (!visited.Add(full)) continue;
                }
                catch { }
                try
                {
                    foreach (var sub in Directory.EnumerateDirectories(folder))
                    {
                        token.ThrowIfCancellationRequested();
                        pending.Push(sub);
                    }
                }
                catch (Exception ex) { result.Errors.Add(new(folder, ex.Message)); }

                IEnumerable<string> paths;
                try { paths = Directory.EnumerateFiles(folder); }
                catch (Exception ex) { result.Errors.Add(new(folder, ex.Message)); continue; }

                foreach (var path in paths)
                {
                    token.ThrowIfCancellationRequested();
                    pauseGate.Wait(token);
                    try
                    {
                        var ext = Path.GetExtension(path);
                        var all = path.Replace('/', '\\');
                        var ids = IdRx.Matches(all).Cast<Match>().Select(m => m.Value.ToUpperInvariant()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                        if (!Extensions.Contains(ext) && ids.Length == 0) continue;

                        var info = new FileInfo(path);
                        result.Scanned++;
                        var platform = DetectPlatform(ids, all);
                        var title = GetTitle(path);
                        var key = ids.Length > 0 ? ids[0] : platform + "|" + Normalize(title);
                        if (!groups.TryGetValue(key, out var g))
                        {
                            g = new GameGroup { Title = title, Platform = platform };
                            groups[key] = g;
                        }
                        if (g.Title.Length < 3 || IsGeneric(g.Title)) g.Title = title;
                        foreach (var id in ids) g.Ids.Add(id);
                        if (g.Platform == "نامشخص" && platform != "نامشخص") g.Platform = platform;
                        g.Files.Add(new(path, info.Length));
                        g.Bytes += info.Length;
                        if (SidecarRx.IsMatch(path)) g.Review = "شامل فایل جانبی، آپدیت یا پارت";
                    }
                    catch (Exception ex) { result.Errors.Add(new(path, ex.Message)); }
                    if (result.Scanned % 100 == 0)
                        progress.Report(new(result.Scanned, groups.Count, result.Errors.Count, path));
                }
            }
        }
        result.Items = groups.Values.OrderBy(g => g.Platform).ThenBy(g => g.Title).ToList();
        progress.Report(new(result.Scanned, result.Items.Count, result.Errors.Count, "پایان اسکن"));
        return result;
    }

    private static string DetectPlatform(string[] ids, string path)
    {
        var s = string.Join(" ", ids) + " " + path.ToUpperInvariant();
        if (s.Contains("PPSA") || s.Contains("PS5")) return "PS5";
        if (s.Contains("CUSA") || s.Contains("PS4")) return "PS4";
        if (s.Contains("NPUB") || s.Contains("NPEB") || s.Contains("BLUS") || s.Contains("BLES") || s.Contains("PS3")) return "PS3";
        if (s.Contains("PS2") || Path.GetExtension(path).Equals(".chd", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".wbfs", StringComparison.OrdinalIgnoreCase)) return "PS2 / سایر";
        if (s.Contains("XBOX") || s.Contains(".XCI") || s.Contains(".NSP")) return "Xbox / سایر";
        return "نامشخص";
    }

    private static string GetTitle(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var id = IdRx.Match(path);
        if (id.Success) name = name.Replace(id.Value, " ", StringComparison.OrdinalIgnoreCase);
        name = Regex.Replace(name, @"(?i)\b(A\d{4,}|V\d{4,}|EP\d{4}|UP\d{4}|CUSA\d{5}|PPSA\d{5})\b", " ");
        name = Regex.Replace(name, @"(?i)\b(UPDATE|PATCH|DLC|UNLOCK|FIX|BACKPORT|PKG|GAME|PS[2345]|XBOX|PART\d*|DISC\d*)\b", " ");
        name = PartRx.Replace(name, " ");
        name = Regex.Replace(name, @"[_ .-]+", " ").Trim();
        if (name.Length < 3 || IsGeneric(name))
        {
            var dirs = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Reverse().Skip(1);
            name = dirs.FirstOrDefault(x => x.Length > 2 && !IsGeneric(x)) ?? "عنوان نیازمند بررسی";
        }
        return name;
    }

    private static bool IsGeneric(string s) => Regex.IsMatch(s, @"(?i)^(eboot|patch|update|dlc|game|files|pkg|part\d+|[0-9]+)$");
    private static string Normalize(string s) => Regex.Replace(s.ToUpperInvariant(), @"[^A-Z0-9آ-ی]", "");
}
