using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using YmbHacchu.Core;

namespace YmbHacchu.WinForms;

/// <summary>発注くんの画面(WinForms)。ロジックは、Core の MainViewModel をそのまま使う。</summary>
public sealed class MainForm : Form, IDialogs
{
    private const string AppTitle = "YMB 発注くん";
    private static readonly Color Accent = Color.FromArgb(0xC3, 0x00, 0x2F);
    private static readonly Color AccentHover = Color.FromArgb(0xA3, 0x00, 0x27);

    /// <summary>ダーク表示か。切り替えは、画面の部品の色を、その場で付け替える(作り直さない)。</summary>
    private static bool Dark => Theme == "dark";

    /// <summary>色の役割。表(Pal)の並びと、同じ順にする。</summary>
    private enum R { Muted, Ink, Line, Hover, Page, Card, Gap, BtnBg, BtnBorder, BtnHover, Danger, Input }

    // (ライト, ダーク)。入力欄(Input)以外は、ライト同士・ダーク同士で、重ならないこと(色の付け替えに使うため)
    private static readonly (int L, int D)[] Pal =
    {
        (0x666B75, 0x9AA0AB), // Muted   薄い文字
        (0x1F2430, 0xE6E8EC), // Ink     文字
        (0xDDE0E6, 0x454A57), // Line    線
        (0xECEEF2, 0x3A3F4B), // Hover
        (0xF5F6F8, 0x1E2026), // Page    画面の背景
        (0xFFFFFF, 0x2A2E37), // Card    カード
        (0xE6E8ED, 0x14161A), // Gap     仕切り
        (0xE3E6EC, 0x3E4452), // BtnBg   ボタン(背景から、はっきり見分けられる色)
        (0xB4BAC6, 0x6A7283), // BtnBorder
        (0xD2D6DF, 0x50586A), // BtnHover
        (0xB3261E, 0xFF8A80), // Danger  削除など
        (0xFFFFFF, 0x1B1D23), // Input   入力欄
    };

    private static Color Col(R r, bool? dark = null) => Color.FromArgb(unchecked((int)0xFF000000) | ((dark ?? Dark) ? Pal[(int)r].D : Pal[(int)r].L));
    private static Color Muted => Col(R.Muted);
    private static Color Ink => Col(R.Ink);
    private static Color Line => Col(R.Line);
    private static Color Hover => Col(R.Hover);
    private static Color Page => Col(R.Page);
    private static Color Card => Col(R.Card);
    private static Color Gap => Col(R.Gap);
    private static Color ButtonBg => Col(R.BtnBg);
    private static Color ButtonBorder => Col(R.BtnBorder);
    private static Color ButtonHover => Col(R.BtnHover);
    // 発注書(紙)の色。ダークでも、白いまま
    private static readonly Color PaperInk = Color.FromArgb(0x1F, 0x24, 0x30);
    private static readonly Color PaperMuted = Color.FromArgb(0x66, 0x6B, 0x75);
    private static readonly Color PaperBand = Color.FromArgb(0xF0, 0xF2, 0xF5);
    private static readonly Color PaperFoot = Color.FromArgb(0xF5, 0xF6, 0xF8);
    private static readonly Font Bold = new("Yu Gothic UI", 9.5f, FontStyle.Bold);

    private readonly MainViewModel _vm;
    private readonly string _dataDir;

    private readonly Panel _banner = new();
    private readonly Label _bannerText = new();
    private readonly TableLayoutPanel _itemsTable = new();
    private readonly FlowLayoutPanel _historyList = new();
    private readonly FlowLayoutPanel _summaryList = new();
    private readonly Label _historyEmpty = new();
    private readonly Label _summaryEmpty = new();

    // 発注書(右)の中身。ウインドウの幅に合わせて、横幅を変える。
    private readonly List<Control> _sheetWide = new();
    private readonly List<Label> _addrLabels = new();
    private Panel? _sheet;
    private SplitContainer? _split;
    private Panel? _right;
    private Panel? _left;
    private int _savedSplitter;
    private FlowLayoutPanel? _sheetColumn;
    private TextBox? _remarksBox;
    private const int SheetMaxInner = 696;
    private const int SheetMinInner = 480;

    public MainForm()
    {
        Text = AppTitle;
        Font = new Font("Yu Gothic UI", 9.5f);
        ClientSize = new Size(1200, 880);
        MinimumSize = new Size(1040, 600);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? Icon;
        BackColor = Page;
        AutoScaleMode = AutoScaleMode.Dpi;
        Opacity = 0; // 組み立て中の途中の姿は見せない(読み込み中の窓を出している)

        _dataDir = DataDir();
        _vm = new MainViewModel(new DataStore(Path.Combine(_dataDir, "data.json")), this)
        {
            VersionText = "v" + AppVersion(),
        };

        ForeColor = Ink;
        BuildLayout();
        Recolor(this, new Dictionary<int, Color>()); // 入力欄の色(ダークなら、暗い色)
        RestoreWindowState();
        FormClosing += (_, _) => SaveWindowState();
        Shown += async (_, _) =>
        {
            // 画面の組み立てを、まとめて1回で済ませる(部品を足すたびに配置し直すと、遅い)
            ApplyNativeTheme(this);
            SuspendAll(this);
            _vm.Initialize();
            SetSplitter(_savedSplitter > 0 ? _savedSplitter : 400);
            ResumeAll(this);
            Opacity = 1;
            Splash.Stop();
            await CheckUpdateAsync();
#if DEBUG
            if (Environment.GetEnvironmentVariable("YMB_HACCHU_SCREENSHOT") is { Length: > 0 } shot)
            {
                if (Environment.GetEnvironmentVariable("YMB_SHOT_FILL") == "1")
                {
                    // 見た目の確認用: 長い宛名・住所・明細を入れる
                    _vm.ClientZip = "100-0001";
                    _vm.ClientAddr = "東京都千代田区千代田1-1-1\n超長い名前のビルディング東館 42階 第三営業部気付";
                    _vm.ClientName = "サンプル株式会社　営業本部　第一営業部　山田太郎";
                    _vm.Remarks = "納期は月末です。\n分納は不可です。\n請求書は別途お送りください。";
                    _vm.Items.Clear();
                    for (var i = 1; i <= 7; i++)
                        _vm.AddItem(new Item { Name = i % 2 == 0 ? $"品名{i}（かなり長い名前の商品で、列の幅に収まらない場合の折り返しを確認する）" : $"品名{i}", Qty = (i * 3).ToString(), Unit = "個", Price = (i * 1234).ToString(), Amount = (i * 3 * i * 1234).ToString() });
                }
                if (Environment.GetEnvironmentVariable("YMB_SHOT_SIZE") is { Length: > 0 } size && size.Split('x') is [var sw, var sh])
                    ClientSize = new Size(int.Parse(sw), int.Parse(sh));
                if (Environment.GetEnvironmentVariable("YMB_SHOT_TOGGLE") == "1")
                {
                    // 見た目の確認用: テーマを切り替えて、かかった時間を書き出す
                    var swt = System.Diagnostics.Stopwatch.StartNew();
                    ToggleTheme();
                    File.WriteAllText(shot + ".txt", swt.ElapsedMilliseconds + "ms");
                }
                await Task.Delay(800);
                using var bmp = new Bitmap(Width, Height);
                DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                bmp.Save(shot, System.Drawing.Imaging.ImageFormat.Png);
                Close();
            }
#endif
        };
    }

    private readonly HashSet<string> _pending = new();

    /// <summary>
    /// 一覧の作り直しを、まとめて1回にする。一覧は、「空にしてから1件ずつ足す」ので、1件ごとに作り直すと、
    /// 左の欄の高さが何度も縮み、スクロールの位置が先頭に戻ってしまう。作り直しの前後で、位置も保つ。
    /// </summary>
    private void Defer(string key, Action rebuild, Panel? host)
    {
        if (!_pending.Add(key)) return;
        BeginInvoke(() =>
        {
            _pending.Remove(key);
            var pos = host is null ? Point.Empty : new Point(-host.AutoScrollPosition.X, -host.AutoScrollPosition.Y);
            rebuild();
            if (host is not null)
            {
                host.PerformLayout();
                host.AutoScrollPosition = pos;
            }
        });
    }

    /// <summary>入れ子の部品すべての配置を止める。値を入れるたびに、外側まで配置し直すと、遅い。</summary>
    private static void SuspendAll(Control c)
    {
        c.SuspendLayout();
        foreach (Control child in c.Controls) SuspendAll(child);
    }

    /// <summary>内側から順に、配置を1回ずつ行う。</summary>
    private static void ResumeAll(Control c)
    {
        foreach (Control child in c.Controls) ResumeAll(child);
        c.ResumeLayout(true);
    }

    /// <summary>仕切りの位置を、許される範囲に収めて設定する。</summary>
    private void SetSplitter(int distance)
    {
        if (_split is null || _right is null) return;
        // 最小の幅は、画面の幅が決まってからでないと、設定できない
        _split.Panel1MinSize = 340;
        _split.Panel2MinSize = 520;
        var max = _split.Width - _split.Panel2MinSize - _split.SplitterWidth;
        _split.SplitterDistance = Math.Clamp(distance, _split.Panel1MinSize, Math.Max(_split.Panel1MinSize, max));
        FitSheet(_right);
    }

    // ---- ウインドウの位置・大きさ・最大化(Electron 版と同じ形式のファイル) ----
    private string WindowStateFile => Path.Combine(_dataDir, "window-state.json");

    /// <summary>データを置くフォルダ(環境変数で変えられる。試験用)。</summary>
    internal static string DataDir() =>
        Environment.GetEnvironmentVariable("YMB_HACCHU_DATA_DIR") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "YMB 発注くん");

    /// <summary>"light" または "dark"。画面を作る前に、Program が読む。</summary>
    internal static string Theme { get; set; } = "light";

    /// <summary>窓の位置と大きさ。作り直しのとき、そのまま引き継ぐ。</summary>
    internal static void LoadTheme()
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(DataDir(), "window-state.json")));
            if (doc.RootElement.TryGetProperty("theme", out var t) && t.GetString() == "dark") Theme = "dark";
        }
        catch (Exception)
        {
            // 初回、または読めない場合は、明るい表示
        }
    }

    private Button? _themeBtn;

    /// <summary>前回、PDFを保存したフォルダ(次回は、ここから開く)。</summary>
    private string? _pdfDir;

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string? subAppName, string? subIdList);

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hWnd, int attr, ref int value, int size);

    private void ToggleTheme()
    {
        var from = Dark;
        Theme = from ? "light" : "dark";
        SaveWindowState();
        ApplyTheme(from);
    }

    /// <summary>画面の部品の色を、その場で付け替える。発注書(紙)は、白いままなので、触らない。</summary>
    private void ApplyTheme(bool fromDark)
    {
        SuspendLayout();
        var map = new Dictionary<int, Color>();
        foreach (var r in Enum.GetValues<R>())
            if (r != R.Input) map[Col(r, fromDark).ToArgb()] = Col(r);
        Recolor(this, map);
        ApplyNativeTheme(this);
        if (_themeBtn is not null) _themeBtn.Text = Dark ? "☀ ライト" : "🌙 ダーク";
        ResumeLayout(true);
        Invalidate(true);
    }

    private void Recolor(Control c, Dictionary<int, Color> map)
    {
        if (ReferenceEquals(c, _sheet)) return;
        if (c is Button && c.BackColor == Accent) return; // 赤いボタン(白い文字)は、どちらの色でも同じ
        Color M(Color x) => map.TryGetValue(x.ToArgb(), out var y) ? y : x;
        if (c is TextBox or ComboBox)
        {
            c.BackColor = Col(R.Input);
            c.ForeColor = Ink;
        }
        else
        {
            var bg = M(c.BackColor); if (bg != c.BackColor) c.BackColor = bg;
            var fg = M(c.ForeColor); if (fg != c.ForeColor) c.ForeColor = fg;
        }
        if (c is Button { FlatStyle: FlatStyle.Flat } b)
        {
            b.FlatAppearance.BorderColor = M(b.FlatAppearance.BorderColor);
            b.FlatAppearance.MouseOverBackColor = M(b.FlatAppearance.MouseOverBackColor);
            b.FlatAppearance.MouseDownBackColor = M(b.FlatAppearance.MouseDownBackColor);
        }
        foreach (Control child in c.Controls) Recolor(child, map);
    }

    /// <summary>スクロールバー、入力欄、ドロップダウン、タイトルバーを、ダーク/ライトの見た目にする。</summary>
    private void ApplyNativeTheme(Control c)
    {
        if (ReferenceEquals(c, _sheet)) return;
        if (c.IsHandleCreated)
        {
            if (c is TextBox or ComboBox) SetWindowTheme(c.Handle, Dark ? "DarkMode_CFD" : null, null);
            else if (c is ScrollableControl { AutoScroll: true }) SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : null, null);
            if (c is Form f)
            {
                var v = Dark ? 1 : 0;
                _ = DwmSetWindowAttribute(f.Handle, 20, ref v, sizeof(int)); // 20 = タイトルバーをダークにする
            }
        }
        foreach (Control child in c.Controls) ApplyNativeTheme(child);
    }

    private void RestoreWindowState()
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(WindowStateFile));
            var r = doc.RootElement;
            int Num(string n, int d) => r.TryGetProperty(n, out var v) && v.TryGetInt32(out var x) ? x : d;
            var area = SystemInformation.VirtualScreen;
            var width = Math.Clamp(Num("width", Width), MinimumSize.Width, area.Width);
            var height = Math.Clamp(Num("height", Height), MinimumSize.Height, area.Height);
            int x = Num("x", int.MinValue), y = Num("y", int.MinValue);
            // タイトルバー付近がつかめる程度に見えていなければ、画面の中へ寄せる
            var strip = new Rectangle(x, y, Math.Min(width, 160), 40);
            if (x == int.MinValue || y == int.MinValue || !Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(strip)))
            {
                var wa = Screen.PrimaryScreen?.WorkingArea ?? area;
                x = wa.Left + Math.Max(0, (wa.Width - width) / 2);
                y = wa.Top + Math.Max(0, (wa.Height - height) / 2);
            }
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(x, y, width, height);
            if (r.TryGetProperty("isMaximized", out var m) && m.ValueKind == JsonValueKind.True) WindowState = FormWindowState.Maximized;
            _savedSplitter = Num("splitter", 0);
            if (r.TryGetProperty("pdfDir", out var pd) && pd.ValueKind == JsonValueKind.String) _pdfDir = pd.GetString();
        }
        catch (Exception)
        {
            // 初回、または読めない場合は、既定の位置
        }
    }

    private void SaveWindowState()
    {
        try
        {
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            var json = JsonSerializer.Serialize(new { x = b.X, y = b.Y, width = b.Width, height = b.Height, isMaximized = WindowState == FormWindowState.Maximized, splitter = _split?.SplitterDistance ?? 0, theme = Theme, pdfDir = _pdfDir });
            DataStore.AtomicWrite(WindowStateFile, json);
        }
        catch (Exception)
        {
            // 保存できなくても、終了は妨げない
        }
    }

    private static string AppVersion() =>
        typeof(MainForm).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    // ---- 部品づくり ----
    private static Label Caption(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = Muted, Font = new Font("Yu Gothic UI", 8.5f), Margin = new Padding(0, 6, 0, 2),
    };

    private TextBox Field(string prop, bool multiline = false, int height = 0)
    {
        var t = new TextBox { Width = 330, Multiline = multiline, AcceptsReturn = multiline, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None };
        if (height > 0) t.Height = height;
        var binding = t.DataBindings.Add("Text", _vm, prop, false, DataSourceUpdateMode.OnPropertyChanged);
        if (multiline)
        {
            // データの改行は LF。複数行のテキストボックスは CRLF でないと改行されない
            binding.Format += (_, e) => e.Value = ToCrLf((string?)e.Value);
            binding.Parse += (_, e) => e.Value = ToLf((string?)e.Value);
        }
        return t;
    }

    private static string ToCrLf(string? s) => (s ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
    private static string ToLf(string? s) => (s ?? "").Replace("\r\n", "\n");

    private static Button Btn(string text, EventHandler click, bool danger = false, bool primary = false)
    {
        // 枠の薄い、平らなボタン。マウスを乗せると、色が変わる
        var b = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 3, 6, 3),
            MinimumSize = new Size(0, 30), Padding = new Padding(8, 0, 8, 0), Cursor = Cursors.Hand,
            BackColor = ButtonBg, ForeColor = danger ? Col(R.Danger) : Ink, UseVisualStyleBackColor = false,
        };
        b.FlatAppearance.BorderColor = ButtonBorder;
        b.FlatAppearance.BorderSize = 1;
        b.FlatAppearance.MouseOverBackColor = ButtonHover;
        b.FlatAppearance.MouseDownBackColor = ButtonBorder;
        if (primary)
        {
            b.BackColor = Accent; b.ForeColor = Color.White; b.Font = Bold; b.FlatAppearance.BorderColor = Accent;
            b.FlatAppearance.MouseOverBackColor = AccentHover; b.FlatAppearance.MouseDownBackColor = AccentHover;
        }
        b.Click += click;
        return b;
    }

    private static FlowLayoutPanel Stack(int width) => new()
    {
        FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Width = width,
    };

    /// <summary>白い面(カード)。薄い枠と、見出しの左の赤い線で、区切る。</summary>
    private static Panel Group(string title, Control content)
    {
        var g = new Panel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 14, 14),
            Margin = new Padding(0, 0, 0, 12), BackColor = Card, MinimumSize = new Size(372, 0),
        };
        var head = new Label { Text = title, AutoSize = true, Font = Bold, ForeColor = Ink, Location = new Point(24, 12) };
        content.Dock = DockStyle.None;
        content.Location = new Point(14, 40);
        g.Controls.Add(head);
        g.Controls.Add(content);
        g.Resize += (_, _) => g.Invalidate();
        g.Paint += (_, e) =>
        {
            using var pen = new Pen(Line);
            e.Graphics.DrawRectangle(pen, 0, 0, g.Width - 1, g.Height - 1);
            using var bar = new SolidBrush(Accent);
            e.Graphics.FillRectangle(bar, 14, 14, 3, 14);
        };
        return g;
    }

    /// <summary>コンボボックスを、一覧と選択中の項目に、つなぐ。</summary>
    private void Link<T>(ComboBox combo, ObservableCollection<T> list, string selectedProp, Func<T?> get, Action<T?> set, string display = "Name") where T : class
    {
        combo.DropDownStyle = ComboBoxStyle.DropDownList;
        combo.DisplayMember = display;
        combo.Width = 330;
        var guard = false;
        void Fill()
        {
            guard = true;
            combo.BeginUpdate();
            combo.Items.Clear();
            foreach (var x in list) combo.Items.Add(x);
            combo.SelectedItem = get();
            combo.EndUpdate();
            guard = false;
        }
        list.CollectionChanged += (_, _) => Fill();
        combo.SelectedIndexChanged += (_, _) => { if (!guard) set(combo.SelectedItem as T); };
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != selectedProp) return;
            guard = true; combo.SelectedItem = get(); guard = false;
        };
    }

    // ---- 画面全体 ----
    private void BuildLayout()
    {
        // 更新の案内
        _banner.Dock = DockStyle.Top; _banner.Height = 40; _banner.Visible = false; _banner.BackColor = Color.FromArgb(0xFF, 0xF3, 0xCD); _banner.Padding = new Padding(12, 8, 12, 8);
        _bannerText.AutoSize = true; _bannerText.ForeColor = Color.FromArgb(0x7A, 0x5C, 0x00); _bannerText.Dock = DockStyle.Left;
        var open = Btn("ダウンロードページを開く", (_, _) =>
        {
            if (UpdateCheck.IsAllowedUrl(_vm.UpdateUrl, MainViewModel.UpdateRepo))
                Process.Start(new ProcessStartInfo(_vm.UpdateUrl) { UseShellExecute = true });
        });
        open.Dock = DockStyle.Right;
        _banner.Controls.Add(open);
        _banner.Controls.Add(_bannerText);
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.UpdateVisible) or nameof(MainViewModel.UpdateText))
            {
                _banner.Visible = _vm.UpdateVisible;
                _bannerText.Text = _vm.UpdateText;
            }
        };

        // 左(操作)と右(発注書)の間の仕切り。ドラッグで動かせる。
        _split = new SplitContainer
        {
            Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 6,
            BackColor = Gap,
        };
        var left = new ScrollPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(12), BackColor = BackColor };
        var right = new ScrollPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(12), BackColor = BackColor };
        _left = left;
        _split.Panel1.Controls.Add(left);
        _split.Panel2.Controls.Add(right);
        Controls.Add(_split);
        Controls.Add(_banner);
        BuildLeft(left);
        BuildSheet(right);
        // 仕切りを動かしたら、発注書の幅と位置を、合わせ直す
        _split.SplitterMoved += (_, _) => FitSheet(right);
        _right = right;
    }

    private void BuildLeft(Panel host)
    {
        var s = Stack(360);

        var head = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 0, 0, 8) };
        head.Controls.Add(new Label { Text = "YMB 発注くん", AutoSize = true, Font = new Font("Yu Gothic UI", 15f, FontStyle.Bold), ForeColor = Ink });
        var ver = new Label { AutoSize = true, ForeColor = Muted, Margin = new Padding(8, 12, 0, 0) };
        ver.DataBindings.Add("Text", _vm, nameof(MainViewModel.VersionText));
        head.Controls.Add(ver);
        _themeBtn = Btn(Dark ? "☀ ライト" : "🌙 ダーク", (_, _) => ToggleTheme());
        _themeBtn.Margin = new Padding(12, 8, 0, 0);
        head.Controls.Add(_themeBtn);
        s.Controls.Add(head);

        var actions = new FlowLayoutPanel
        {
            AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Width = 360, Margin = new Padding(0, 0, 0, 10),
        };
        actions.Controls.Add(Btn("新規発注書", (_, _) => _vm.NewOrder()));
        actions.Controls.Add(Btn("履歴に保存", (_, _) => _vm.SaveOrder()));
        actions.Controls.Add(Btn("保存してPDF出力", (_, _) => ExportPdf(), primary: true));
        s.Controls.Add(actions);

        // 発注元
        var sender = Stack(340);
        sender.Controls.Add(Caption("登録済みから選択"));
        var senderCombo = new ComboBox();
        Link(senderCombo, _vm.Senders, nameof(MainViewModel.SelectedSender), () => _vm.SelectedSender, v => _vm.SelectedSender = v);
        sender.Controls.Add(senderCombo);
        var sb = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        sb.Controls.Add(Btn("新規", (_, _) => _vm.SenderNew()));
        sb.Controls.Add(Btn("編集保存", (_, _) => _vm.SenderEdit()));
        sb.Controls.Add(Btn("削除", (_, _) => _vm.SenderDelete(), danger: true));
        sender.Controls.Add(sb);
        sender.Controls.Add(Caption("郵便番号")); sender.Controls.Add(Field(nameof(MainViewModel.SenderZip)));
        sender.Controls.Add(Caption("住所")); sender.Controls.Add(Field(nameof(MainViewModel.SenderAddr), true, 52));
        sender.Controls.Add(Caption("会社名")); sender.Controls.Add(Field(nameof(MainViewModel.SenderName)));
        s.Controls.Add(Group("発注元(自社)", sender));

        // 宛先
        var client = Stack(340);
        client.Controls.Add(Caption("登録済みから選択"));
        var clientCombo = new ComboBox();
        Link(clientCombo, _vm.Clients, nameof(MainViewModel.SelectedClient), () => _vm.SelectedClient, v => _vm.SelectedClient = v);
        client.Controls.Add(clientCombo);
        var cb = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        cb.Controls.Add(Btn("新規", (_, _) => _vm.ClientNew()));
        cb.Controls.Add(Btn("編集保存", (_, _) => _vm.ClientEdit()));
        cb.Controls.Add(Btn("削除", (_, _) => _vm.ClientDelete(), danger: true));
        client.Controls.Add(cb);
        client.Controls.Add(Caption("郵便番号")); client.Controls.Add(Field(nameof(MainViewModel.ClientZip)));
        client.Controls.Add(Caption("住所")); client.Controls.Add(Field(nameof(MainViewModel.ClientAddr), true, 52));
        client.Controls.Add(Caption("宛名(会社名・担当者名)")); client.Controls.Add(Field(nameof(MainViewModel.ClientName)));
        client.Controls.Add(Caption("敬称"));
        var suffix = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
        suffix.Items.AddRange(new object[] { "御中", "様", "なし" });
        var guard = false;
        void ShowSuffix() { guard = true; suffix.SelectedItem = _vm.ClientSuffix.Length == 0 ? "なし" : _vm.ClientSuffix; guard = false; }
        suffix.SelectedIndexChanged += (_, _) => { if (!guard) _vm.ClientSuffix = suffix.SelectedItem as string == "なし" ? "" : (suffix.SelectedItem as string ?? "御中"); };
        _vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.ClientSuffix)) ShowSuffix(); };
        ShowSuffix();
        client.Controls.Add(suffix);
        s.Controls.Add(Group("宛先(取引先)", client));

        s.Controls.Add(Btn("明細行を追加", (_, _) => _vm.AddItem()));
        s.Controls.Add(new Label { Height = 8 });

        // テンプレート
        var tpl = Stack(340);
        tpl.Controls.Add(Caption("登録済みから選択"));
        var tplCombo = new ComboBox();
        Link(tplCombo, _vm.Templates, nameof(MainViewModel.SelectedTemplate), () => _vm.SelectedTemplate, v => _vm.SelectedTemplate = v);
        tpl.Controls.Add(tplCombo);
        var tb = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        tb.Controls.Add(Btn("読み込み", (_, _) => _vm.TemplateLoad()));
        tb.Controls.Add(Btn("削除", (_, _) => _vm.TemplateDelete(), danger: true));
        tpl.Controls.Add(tb);
        tpl.Controls.Add(Caption("新しいテンプレート名")); tpl.Controls.Add(Field(nameof(MainViewModel.TemplateName)));
        tpl.Controls.Add(Btn("現在の内容をテンプレート保存", (_, _) => _vm.TemplateSave()));
        s.Controls.Add(Group("テンプレート", tpl));

        // 月別集計
        var sum = Stack(340);
        var years = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        var yGuard = false;
        _vm.SummaryYears.CollectionChanged += (_, _) =>
        {
            yGuard = true; years.Items.Clear(); foreach (var y in _vm.SummaryYears) years.Items.Add(y); years.SelectedItem = _vm.SummaryYear; yGuard = false;
        };
        years.SelectedIndexChanged += (_, _) => { if (!yGuard && years.SelectedItem is string y) _vm.SummaryYear = y; };
        sum.Controls.Add(years);
        _summaryList.FlowDirection = FlowDirection.TopDown; _summaryList.WrapContents = false; _summaryList.AutoSize = true; _summaryList.Margin = new Padding(0, 6, 0, 0);
        sum.Controls.Add(_summaryList);
        _summaryEmpty.Text = "この年の発注はありません"; _summaryEmpty.AutoSize = true; _summaryEmpty.ForeColor = Muted;
        sum.Controls.Add(_summaryEmpty);
        _vm.SummaryRows.CollectionChanged += (_, _) => Defer("summary", RebuildSummary, _left);
        _vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.SummaryEmpty)) _summaryEmpty.Visible = _vm.SummaryEmpty; };
        s.Controls.Add(Group("月別集計", sum));

        // 履歴
        var hist = Stack(340);
        _historyEmpty.Text = "履歴はありません"; _historyEmpty.AutoSize = true; _historyEmpty.ForeColor = Muted;
        hist.Controls.Add(_historyEmpty);
        _historyList.FlowDirection = FlowDirection.TopDown; _historyList.WrapContents = false; _historyList.AutoSize = true;
        hist.Controls.Add(_historyList);
        _vm.History.CollectionChanged += (_, _) => Defer("history", RebuildHistory, _left);
        s.Controls.Add(Group("発注履歴", hist));

        // AutoScroll のパネルは、Padding を、ドッキングしていない部品に使わない。余白は、位置で付ける
        s.Location = new Point(host.Padding.Left, host.Padding.Top);
        host.AutoScrollMargin = new Size(0, host.Padding.Bottom);
        host.Controls.Add(s);
    }

    private void RebuildSummary()
    {
        _summaryList.SuspendLayout();
        _summaryList.Controls.Clear();
        if (_vm.SummaryRows.Count > 0)
        {
            // 月・件数・金額の列を、そろえる(数字は右揃え)。いちばん下に、合計も同じ列で出す
            var table = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Margin = new Padding(0) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            void Row(string a, string b, string c, bool bold)
            {
                var font = bold ? Bold : Font;
                table.Controls.Add(new Label { Text = a, AutoSize = true, Font = font, Margin = new Padding(0, 2, 0, 2) });
                table.Controls.Add(new Label { Text = b, AutoSize = true, Font = font, Anchor = AnchorStyles.Right, Margin = new Padding(0, 2, 0, 2) });
                table.Controls.Add(new Label { Text = c, AutoSize = true, Font = font, Anchor = AnchorStyles.Right, Margin = new Padding(0, 2, 0, 2) });
            }
            foreach (var r in _vm.SummaryRows) Row($"{r.Month}月", $"{r.Count}件", $"¥{Calc.Yen(r.Total)}", false);
            Row("合計", $"{_vm.SummaryRows.Sum(r => r.Count)}件", $"¥{Calc.Yen(_vm.SummaryRows.Sum(r => r.Total))}", true);
            _summaryList.Controls.Add(table);
        }
        _summaryList.ResumeLayout();
    }

    private void RebuildHistory()
    {
        _historyEmpty.Visible = _vm.History.Count == 0;
        _historyList.SuspendLayout();
        _historyList.Controls.Clear();
        foreach (var h in _vm.History)
        {
            // 文字の下に、ボタンを横に並べる(横に並べて置くと、幅が足りず、右が切れる)
            var row = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Width = 330, Margin = new Padding(0, 0, 0, 8) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var info = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
            info.Controls.Add(new Label { Text = h.Line1, AutoSize = true, ForeColor = Muted, Font = new Font("Yu Gothic UI", 8.5f) });
            info.Controls.Add(new Label { Text = h.Line2, AutoSize = true, MaximumSize = new Size(220, 0) });
            info.Controls.Add(new Label { Text = h.Amount, AutoSize = true, Font = Bold });
            // 「開く」「削除」は、横に並べる(縦に並べると、行の高さに収まらず、切れる)
            var btns = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Anchor = AnchorStyles.Left };
            var id = h.Id;
            btns.Controls.Add(Btn("開く", (_, _) => _vm.OpenOrder(id)));
            btns.Controls.Add(Btn("削除", (_, _) => _vm.DeleteOrder(id), danger: true));
            row.Controls.Add(info, 0, 0);
            row.Controls.Add(btns, 0, 1);
            _historyList.Controls.Add(row);
        }
        _historyList.ResumeLayout();
    }

    // ---- 発注書(右) ----
    private Label View(string prop, Font? font = null, ContentAlignment align = ContentAlignment.MiddleLeft)
    {
        var l = new Label { AutoSize = true, TextAlign = align, MaximumSize = new Size(330, 0) };
        if (font is not null) l.Font = font;
        l.DataBindings.Add("Text", _vm, prop);
        return l;
    }

    /// <summary>宛先・発注元の表示。折り返しの幅は、発注書の幅に合わせて変える。</summary>
    private Label AddrView(string prop, Font? font = null)
    {
        var l = View(prop, font);
        _addrLabels.Add(l);
        return l;
    }

    private void BuildSheet(Panel host)
    {
        var sheet = new Panel { Width = 760, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Color.White, ForeColor = PaperInk, Padding = new Padding(32, 28, 32, 28), BorderStyle = BorderStyle.None, Location = new Point(0, host.Padding.Top) };
        sheet.Resize += (_, _) => sheet.Invalidate();
        sheet.Paint += (_, e) =>
        {
            using var pen = new Pen(Line);
            e.Graphics.DrawRectangle(pen, 0, 0, sheet.Width - 1, sheet.Height - 1);
            using var top = new SolidBrush(Accent);
            e.Graphics.FillRectangle(top, 0, 0, sheet.Width, 3);
        };
        var col = Stack(690);

        var title = new TableLayoutPanel { Width = 690, Height = 44, ColumnCount = 2, AutoSize = false };
        title.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        title.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        title.Controls.Add(new Label { Text = "発　　注　　書", Font = new Font("Yu Gothic UI", 17f, FontStyle.Bold), AutoSize = true, Anchor = AnchorStyles.None }, 0, 0);
        var no = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
        no.Controls.Add(new Label { Text = "No.", Font = Bold, AutoSize = true, Margin = new Padding(0, 6, 4, 0) });
        var noBox = new TextBox { Width = 90 };
        noBox.DataBindings.Add("Text", _vm, nameof(MainViewModel.DocNo), false, DataSourceUpdateMode.OnPropertyChanged);
        no.Controls.Add(noBox);
        title.Controls.Add(no, 1, 0);
        col.Controls.Add(title);

        var dateWrap = new TableLayoutPanel { Width = 690, AutoSize = true, ColumnCount = 1, Margin = new Padding(0, 6, 0, 0) };
        dateWrap.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var dateRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Anchor = AnchorStyles.Right };
        dateRow.Controls.Add(View(nameof(MainViewModel.Wareki)));
        var date = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy/MM/dd", Width = 110, Margin = new Padding(8, 0, 0, 0) };
        var dGuard = false;
        date.Value = _vm.DocDate ?? DateTime.Today;
        date.ValueChanged += (_, _) => { if (!dGuard) _vm.DocDate = date.Value.Date; };
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.DocDate) && _vm.DocDate is { } d) { dGuard = true; date.Value = d; dGuard = false; }
        };
        dateRow.Controls.Add(date);
        dateWrap.Controls.Add(dateRow, 0, 0);
        col.Controls.Add(dateWrap);

        var addr = new TableLayoutPanel { Width = 690, MaximumSize = new Size(690, 0), AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 16, 0, 0) };
        addr.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        addr.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var cl = Stack(330);
        cl.Controls.Add(AddrView(nameof(MainViewModel.ClientZipView), new Font("Yu Gothic UI", 9f)));
        cl.Controls.Add(AddrView(nameof(MainViewModel.ClientAddrView)));
        var cn = AddrView(nameof(MainViewModel.ClientNameLine), new Font("Yu Gothic UI", 11.5f));
        cn.Margin = new Padding(0, 6, 0, 0);
        cl.Controls.Add(cn);
        var sd = Stack(330);
        sd.Controls.Add(AddrView(nameof(MainViewModel.SenderZipView), new Font("Yu Gothic UI", 9f)));
        sd.Controls.Add(AddrView(nameof(MainViewModel.SenderAddrView)));
        var sn = AddrView(nameof(MainViewModel.SenderName), Bold); sn.Margin = new Padding(0, 6, 0, 0);
        sd.Controls.Add(sn);
        addr.Controls.Add(cl, 0, 0);
        addr.Controls.Add(sd, 1, 0);
        col.Controls.Add(addr);

        col.Controls.Add(new Label { Text = "下記の通り御発注申し上げます。", AutoSize = true, Margin = new Padding(0, 16, 0, 6), Font = new Font("Yu Gothic UI", 9f) });
        var totalWrap = new TableLayoutPanel { Width = 690, AutoSize = true, ColumnCount = 1, Margin = new Padding(0, 0, 0, 8) };
        totalWrap.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var total = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.None };
        total.Controls.Add(new Label { Text = "合計金額　", AutoSize = true, Font = new Font("Yu Gothic UI", 14f, FontStyle.Bold) });
        total.Controls.Add(View(nameof(MainViewModel.SubtotalLine), new Font("Yu Gothic UI", 14f, FontStyle.Bold)));
        total.Controls.Add(new Label { Text = "（消費税別）", AutoSize = true, Margin = new Padding(0, 10, 0, 0), Font = new Font("Yu Gothic UI", 9f) });
        totalWrap.Controls.Add(total, 0, 0);
        col.Controls.Add(totalWrap);

        // 明細
        _itemsTable.ColumnCount = 6;
        _itemsTable.AutoSize = true;
        _itemsTable.Width = 690;
        _itemsTable.MaximumSize = new Size(690, 0);
        _itemsTable.MinimumSize = new Size(690, 0);
        foreach (var w in new float[] { 26, 38, 10, 8, 16, 22 })
            _itemsTable.ColumnStyles.Add(w == 26 ? new ColumnStyle(SizeType.Absolute, 26) : new ColumnStyle(SizeType.Percent, w));
        _vm.Items.CollectionChanged += (_, _) => Defer("items", RebuildItems, _right);
        col.Controls.Add(_itemsTable);

        var foot = new TableLayoutPanel { Width = 690, MaximumSize = new Size(690, 0), MinimumSize = new Size(690, 0), AutoSize = true, ColumnCount = 3, BackColor = PaperFoot, Margin = new Padding(0, 4, 0, 0) };
        foot.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 26));
        foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72));
        foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22));
        void FootRow(string label, string prop)
        {
            foot.Controls.Add(new Label { Text = "" });
            foot.Controls.Add(new Label { Text = label, Font = Bold, AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0, 3, 8, 3) });
            var v = View(prop, Bold); v.Anchor = AnchorStyles.Right; v.Margin = new Padding(0, 3, 6, 3);
            foot.Controls.Add(v);
        }
        FootRow("小　　計　(10％対象)", nameof(MainViewModel.SubtotalText));
        FootRow("消 費 税 等 (10％)", nameof(MainViewModel.TaxText));
        FootRow("合　　　計", nameof(MainViewModel.TotalText));
        foreach (Control c in foot.Controls) if (c.Font.Bold) c.ForeColor = PaperInk;
        col.Controls.Add(foot);

        col.Controls.Add(new Label { Text = "備考：", AutoSize = true, Margin = new Padding(0, 12, 0, 2) });
        var remarks = new TextBox { Width = 686, Height = 80, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical };
        var rb = remarks.DataBindings.Add("Text", _vm, nameof(MainViewModel.Remarks), false, DataSourceUpdateMode.OnPropertyChanged);
        rb.Format += (_, e) => e.Value = ToCrLf((string?)e.Value);
        rb.Parse += (_, e) => e.Value = ToLf((string?)e.Value);
        col.Controls.Add(remarks);

        col.Location = new Point(sheet.Padding.Left, sheet.Padding.Top); // Padding は、位置を決めない部品には、効かない
        sheet.Controls.Add(col);
        host.AutoScrollMargin = new Size(0, host.Padding.Bottom);
        host.Controls.Add(sheet);

        ForPaper(sheet);
        _sheet = sheet;
        _sheetColumn = col;
        _remarksBox = remarks;
        _sheetWide.AddRange(new Control[] { title, addr, _itemsTable, foot, dateWrap, totalWrap });
        host.SizeChanged += (_, _) => FitSheet(host);
        sheet.SizeChanged += (_, _) => FitSheet(host);
        FitSheet(host);
    }

    /// <summary>発注書の幅を、右側の領域に収まるように決める(縦のスクロールバーの分も引く)。</summary>
    private void FitSheet(Panel host)
    {
        if (_sheet is null || _sheetColumn is null || _remarksBox is null) return;
        var available = host.ClientSize.Width - host.Padding.Horizontal - 4; // 縦のスクロールバーは、ClientSize に含まれない
        var inner = Math.Clamp(available - _sheet.Padding.Horizontal - 2, SheetMinInner, SheetMaxInner);
        _sheet.SuspendLayout();
        _sheet.Width = inner + _sheet.Padding.Horizontal + 2;
        _sheetColumn.Width = inner;
        foreach (var c in _sheetWide)
        {
            c.Width = inner;
            c.MinimumSize = new Size(inner, 0);
            if (c.MaximumSize.Width != 0) c.MaximumSize = new Size(inner, 0);
        }
        _remarksBox.Width = inner - 4;
        foreach (var l in _addrLabels) l.MaximumSize = new Size((inner - 24) / 2, 0);
        _sheet.ResumeLayout(true);

        // 右の領域(スクロールバーを除いた部分)の、真ん中に置く。横にスクロールしているときは、その分もずらす
        var room = host.ClientSize.Width - _sheet.Width;
        _sheet.Left = Math.Max(host.Padding.Left, room / 2) + host.AutoScrollPosition.X;
        // 上下も、真ん中に置く(発注書が領域より高いときは、上に付けて、スクロールする)
        var hbar = host.HorizontalScroll.Visible ? SystemInformation.HorizontalScrollBarHeight : 0;
        var roomY = host.ClientSize.Height - hbar - _sheet.Height;
        _sheet.Top = Math.Max(host.Padding.Top, roomY / 2) + host.AutoScrollPosition.Y;
    }

    private void RebuildItems()
    {
        _itemsTable.SuspendLayout();
        _itemsTable.Controls.Clear();
        _itemsTable.RowStyles.Clear();
        _itemsTable.RowCount = 0;

        void Head(string text, int c) => _itemsTable.Controls.Add(new Label { Text = text, Font = Bold, ForeColor = PaperMuted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, BackColor = PaperBand }, c, 0);
        Head("", 0); Head("品　　名", 1); Head("数量", 2); Head("単位", 3); Head("単価", 4); Head("金　額", 5);

        var row = 1;
        foreach (var it in _vm.Items)
        {
            var del = new Button { Text = "✕", FlatStyle = FlatStyle.Flat, ForeColor = PaperMuted, BackColor = Color.White, Size = new Size(24, 24), Margin = new Padding(0), Cursor = Cursors.Hand };
            del.FlatAppearance.BorderSize = 0;
            del.FlatAppearance.MouseOverBackColor = Color.FromArgb(0xFB, 0xE4, 0xE4);
            del.MouseEnter += (_, _) => del.ForeColor = Color.FromArgb(0xB3, 0x26, 0x1E);
            del.MouseLeave += (_, _) => del.ForeColor = PaperMuted;
            var captured = it;
            del.Click += (_, _) => _vm.RemoveItem(captured);
            _itemsTable.Controls.Add(del, 0, row);
            _itemsTable.Controls.Add(Cell(it, nameof(ItemVM.Name), HorizontalAlignment.Left, true), 1, row);
            _itemsTable.Controls.Add(Cell(it, nameof(ItemVM.Qty), HorizontalAlignment.Right), 2, row);
            _itemsTable.Controls.Add(Cell(it, nameof(ItemVM.Unit), HorizontalAlignment.Center), 3, row);
            _itemsTable.Controls.Add(Cell(it, nameof(ItemVM.Price), HorizontalAlignment.Right), 4, row);
            _itemsTable.Controls.Add(Cell(it, nameof(ItemVM.Amount), HorizontalAlignment.Right), 5, row);
            row++;
        }
        ForPaper(_itemsTable);
        _itemsTable.ResumeLayout();
    }

    /// <summary>発注書の中の入力欄を、白地に黒文字にそろえる。</summary>
    private static void ForPaper(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c is TextBox or DateTimePicker) { c.BackColor = Color.White; c.ForeColor = PaperInk; }
            ForPaper(c);
        }
    }

    private static TextBox Cell(ItemVM it, string prop, HorizontalAlignment align, bool multiline = false)
    {
        // 1行の欄も、複数行用の入力欄にして、行の高さいっぱいに伸ばす(1行用のままだと、高さが揃わない)
        var t = new TextBox { Dock = DockStyle.Fill, TextAlign = align, Multiline = true, AcceptsReturn = multiline, WordWrap = multiline, ScrollBars = ScrollBars.None, MinimumSize = new Size(0, 26), Margin = new Padding(0) };
        var binding = t.DataBindings.Add("Text", it, prop, false, DataSourceUpdateMode.OnPropertyChanged);
        if (multiline)
        {
            binding.Format += (_, e) => e.Value = ToCrLf((string?)e.Value);
            binding.Parse += (_, e) => e.Value = ToLf((string?)e.Value);
            t.Height = 26;
            var fitting = false;
            void Fit()
            {
                if (fitting || t.ClientSize.Width <= 8) return;
                fitting = true;
                var h = TextRenderer.MeasureText(t.Text + " ", t.Font, new Size(t.ClientSize.Width - 4, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height + 8;
                t.Height = Math.Max(26, h);
                fitting = false;
            }
            t.TextChanged += (_, _) => Fit();
            t.SizeChanged += (_, _) => Fit();
            t.HandleCreated += (_, _) => Fit();
        }
        return t;
    }

    // ---- 更新確認、PDF、ダイアログ ----
    private static bool _updateChecked;

    private async Task CheckUpdateAsync()
    {
        if (_updateChecked) return;
        _updateChecked = true;
        using var http = new HttpClient();
        var release = await UpdateCheck.FetchLatestAsync(MainViewModel.UpdateRepo, http);
        var current = AppVersion();
        if (release is not null && UpdateCheck.IsNewer(release.Version, current))
        {
            var url = release.Url.Length > 0 ? release.Url : $"https://github.com/{MainViewModel.UpdateRepo}/releases/latest";
            _vm.ShowUpdate(release.Version, current, url);
        }
    }

    private void ExportPdf()
    {
        try { _vm.ExportPdf(); }
        catch (Exception ex) { MessageBox.Show(this, "PDFの書き出しに失敗しました。\n" + ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    public void Alert(string message) => MessageBox.Show(this, message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);

    public bool Confirm(string message) => MessageBox.Show(this, message, AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    public string? AskPdfPath(string suggestedFileName)
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("YMB_HACCHU_TEST_PDF_PATH") is { Length: > 0 } fixedPath) return fixedPath;
#endif
        using var dlg = new SaveFileDialog { Title = "PDFとして保存", FileName = suggestedFileName, Filter = "PDF (*.pdf)|*.pdf", DefaultExt = "pdf" };
        if (_pdfDir is { Length: > 0 } && Directory.Exists(_pdfDir)) dlg.InitialDirectory = _pdfDir;
        if (dlg.ShowDialog(this) != DialogResult.OK) return null;
        _pdfDir = Path.GetDirectoryName(dlg.FileName);
        SaveWindowState(); // 選んだフォルダを、すぐ記憶する(次回起動でも使う)
        return dlg.FileName;
    }

    public void ShowRecovery(Recovery r)
    {
        var (message, detail) = r.Kind switch
        {
            RecoveryKind.RestoredBackup => (
                "データファイルが壊れていたため、バックアップから復元しました。",
                $"壊れたファイルは、次の場所に退避してあります。\n{r.CorruptPath}\n\n復元に使ったバックアップ:\n{r.From}\n\n直前の保存より少し前の状態に戻っている可能性があります。"),
            RecoveryKind.Empty => (
                "データファイルが壊れていて、使えるバックアップも見つかりませんでした。空の状態で起動します。",
                $"壊れたファイルは、次の場所に退避してあります(削除しないでください)。\n{r.CorruptPath}\n\nこのファイルがあれば、内容を取り出せる可能性があります。"),
            _ => (
                "データファイルが見つからなかったため、バックアップから復元しました。",
                $"復元に使ったバックアップ:\n{r.From}"),
        };
        MessageBox.Show(this, message + "\n\n" + detail, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}

/// <summary>
/// ボタンを押したときに、押された部品を見える位置へ、勝手にスクロールしない欄。
/// (ボタンを押すと、フォーカスが移り、通常の欄は、その部品を表示しようとして、スクロールする。キー操作の移動は、そのまま。)
/// </summary>
internal sealed class ScrollPanel : Panel
{
    protected override Point ScrollToControl(Control activeControl) =>
        activeControl is Button ? DisplayRectangle.Location : base.ScrollToControl(activeControl);
}
