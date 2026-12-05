using System.Collections.ObjectModel;
using System.Globalization;
using YmbHacchu.Core;

namespace YmbHacchu;

/// <summary>画面からの確認(メッセージ、確認、保存先)。画面側で実装する。</summary>
public interface IDialogs
{
    void Alert(string message);
    bool Confirm(string message);
    string? AskPdfPath(string suggestedFileName);
    void ShowRecovery(Recovery recovery);
}

public sealed class MainViewModel : Bindable
{
    public const string UpdateRepo = "yumebi/ymb_hacchu";
    public static readonly string[] Suffixes = { "御中", "様", "" };

    private readonly DataStore _store;
    private readonly IDialogs _ui;
    private AppData _data = new();
    private string _currentOrderId = Guid.NewGuid().ToString();

    public MainViewModel(DataStore store, IDialogs ui)
    {
        _store = store;
        _ui = ui;
        Items.CollectionChanged += (_, _) => RecalcTotals();
    }

    // ---- 一覧 ----
    public ObservableCollection<Sender> Senders { get; } = new();
    public ObservableCollection<Client> Clients { get; } = new();
    public ObservableCollection<Template> Templates { get; } = new();
    public ObservableCollection<HistoryRow> History { get; } = new();
    public ObservableCollection<MonthRow> SummaryRows { get; } = new();
    public ObservableCollection<string> SummaryYears { get; } = new();
    public ObservableCollection<ItemVM> Items { get; } = new();

    // ---- 発注元 ----
    private Sender? _selectedSender;
    private string _senderZip = "", _senderAddr = "", _senderName = "";
    public Sender? SelectedSender
    {
        get => _selectedSender;
        set
        {
            if (!Set(ref _selectedSender, value)) return;
            SenderZip = value?.Zip ?? ""; SenderAddr = value?.Addr ?? ""; SenderName = value?.Name ?? "";
        }
    }
    public string SenderZip { get => _senderZip; set { if (Set(ref _senderZip, value)) { Raise(nameof(SenderZipView)); } } }
    public string SenderAddr { get => _senderAddr; set { if (Set(ref _senderAddr, value)) Raise(nameof(SenderAddrView)); } }
    public string SenderName { get => _senderName; set => Set(ref _senderName, value); }
    public string SenderZipView => SenderZip.Length > 0 ? "〒" + SenderZip : "";
    public string SenderAddrView => SenderAddr;

    // ---- 宛先 ----
    private Client? _selectedClient;
    private string _clientZip = "", _clientAddr = "", _clientName = "", _clientSuffix = "御中";
    public Client? SelectedClient
    {
        get => _selectedClient;
        set
        {
            if (!Set(ref _selectedClient, value)) return;
            ClientZip = value?.Zip ?? ""; ClientAddr = value?.Addr ?? ""; ClientName = value?.Name ?? "";
            ClientSuffix = value is null ? "御中" : (string.IsNullOrEmpty(value.Suffix) ? "御中" : value.Suffix);
        }
    }
    public string ClientZip { get => _clientZip; set { if (Set(ref _clientZip, value)) Raise(nameof(ClientZipView)); } }
    public string ClientAddr { get => _clientAddr; set { if (Set(ref _clientAddr, value)) Raise(nameof(ClientAddrView)); } }
    public string ClientName { get => _clientName; set { if (Set(ref _clientName, value)) Raise(nameof(ClientNameLine)); } }
    public string ClientSuffix { get => _clientSuffix; set { if (Set(ref _clientSuffix, value)) Raise(nameof(ClientNameLine)); } }
    /// <summary>発注書に出す、宛名と敬称(敬称が空なら宛名だけ)。</summary>
    public string ClientNameLine => ClientSuffix.Length > 0 ? $"{ClientName}　{ClientSuffix}" : ClientName;
    public string ClientZipView => ClientZip.Length > 0 ? "〒" + ClientZip : "";
    public string ClientAddrView => ClientAddr;

    // ---- 発注書 ----
    private string _docNo = "1", _remarks = "";
    private DateTime? _docDate = DateTime.Today;
    public string DocNo { get => _docNo; set => Set(ref _docNo, value); }
    public DateTime? DocDate
    {
        get => _docDate;
        set { if (Set(ref _docDate, value)) Raise(nameof(Wareki)); }
    }
    public string DocDateText => DocDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    public string Wareki => Calc.Wareki(DocDateText);
    public string Remarks { get => _remarks; set => Set(ref _remarks, value); }

    // ---- 金額 ----
    private double _subtotal, _tax, _total;
    public string SubtotalLine => $"¥{Calc.Yen(_subtotal)}-";
    public string SubtotalText => Calc.Yen(_subtotal);
    public string TaxText => Calc.Yen(_tax);
    public string TotalText => Calc.Yen(_total);

    private void RecalcTotals()
    {
        (_subtotal, _tax, _total) = Calc.Totals(Items.Select(i => i.ToItem()));
        Raise(nameof(SubtotalLine)); Raise(nameof(SubtotalText)); Raise(nameof(TaxText)); Raise(nameof(TotalText));
    }

    // ---- 更新の案内 ----
    private bool _updateVisible;
    private string _updateText = "";
    private string _updateUrl = "";
    public bool UpdateVisible { get => _updateVisible; private set => Set(ref _updateVisible, value); }
    public string UpdateText { get => _updateText; private set => Set(ref _updateText, value); }
    public string UpdateUrl => _updateUrl;
    public string VersionText { get; set; } = "";

    public void ShowUpdate(string latest, string current, string url)
    {
        UpdateText = $"新しいバージョン v{latest} が公開されています(現在: v{current})";
        _updateUrl = url;
        UpdateVisible = true;
    }

    // ---- 初期化 ----
    public void Initialize()
    {
        Reload();
        if (Senders.Count > 0) SelectedSender = Senders[0];
        DocNo = _data.LastNo.ToString(CultureInfo.InvariantCulture);
        DocDate = DateTime.Today;
        AddItem();
        RefreshSummary();
    }

    /// <summary>ファイルから読み直す。復元が起きたときは、利用者へ知らせる。</summary>
    private void Reload()
    {
        var (data, recovery) = _store.Load();
        _data = data;
        if (recovery is not null) _ui.ShowRecovery(recovery);
        Replace(Senders, _data.Senders);
        Replace(Clients, _data.Clients);
        Replace(Templates, _data.Templates);
        RefreshHistory();
    }

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> source)
    {
        target.Clear();
        foreach (var x in source) target.Add(x);
    }

    // ---- 明細 ----
    public void AddItem(Item? from = null)
    {
        var vm = new ItemVM(from ?? new Item());
        vm.Changed += RecalcTotals;
        Items.Add(vm);
    }

    public void RemoveItem(ItemVM it) => Items.Remove(it);

    private void SetItems(IEnumerable<Item> items)
    {
        Items.Clear();
        foreach (var it in items) AddItem(it.Clone());
        if (Items.Count == 0) AddItem();
    }

    // ---- 発注元 ----
    public void SenderNew()
    {
        if (string.IsNullOrWhiteSpace(SenderName)) { _ui.Alert("会社名を入力してください"); return; }
        _data.Senders.Add(new Sender { Zip = SenderZip, Addr = SenderAddr, Name = SenderName });
        _store.Save(_data);
        Replace(Senders, _data.Senders);
        _selectedSender = Senders[^1];
        Raise(nameof(SelectedSender));
    }

    public void SenderEdit()
    {
        if (SelectedSender is null) { _ui.Alert("編集する登録先を選択してください"); return; }
        var i = _data.Senders.IndexOf(SelectedSender);
        if (i < 0) return;
        _data.Senders[i] = new Sender { Zip = SenderZip, Addr = SenderAddr, Name = SenderName };
        _store.Save(_data);
        Replace(Senders, _data.Senders);
        _selectedSender = Senders[i];
        Raise(nameof(SelectedSender));
    }

    public void SenderDelete()
    {
        if (SelectedSender is null) return;
        _data.Senders.Remove(SelectedSender);
        _store.Save(_data);
        Replace(Senders, _data.Senders);
        SelectedSender = null;
    }

    // ---- 宛先 ----
    public void ClientNew()
    {
        if (string.IsNullOrWhiteSpace(ClientName)) { _ui.Alert("宛名を入力してください"); return; }
        _data.Clients.Add(new Client { Zip = ClientZip, Addr = ClientAddr, Name = ClientName, Suffix = ClientSuffix });
        _store.Save(_data);
        Replace(Clients, _data.Clients);
        _selectedClient = Clients[^1];
        Raise(nameof(SelectedClient));
    }

    public void ClientEdit()
    {
        if (SelectedClient is null) { _ui.Alert("編集する登録先を選択してください"); return; }
        var i = _data.Clients.IndexOf(SelectedClient);
        if (i < 0) return;
        _data.Clients[i] = new Client { Zip = ClientZip, Addr = ClientAddr, Name = ClientName, Suffix = ClientSuffix };
        _store.Save(_data);
        Replace(Clients, _data.Clients);
        _selectedClient = Clients[i];
        Raise(nameof(SelectedClient));
    }

    public void ClientDelete()
    {
        if (SelectedClient is null) return;
        _data.Clients.Remove(SelectedClient);
        _store.Save(_data);
        Replace(Clients, _data.Clients);
        SelectedClient = null;
    }

    // ---- テンプレート ----
    private Template? _selectedTemplate;
    private string _templateName = "";
    public Template? SelectedTemplate { get => _selectedTemplate; set => Set(ref _selectedTemplate, value); }
    public string TemplateName { get => _templateName; set => Set(ref _templateName, value); }

    public void TemplateSave()
    {
        var name = TemplateName.Trim();
        if (name.Length == 0) name = ClientName.Trim();
        if (name.Length == 0) { _ui.Alert("テンプレート名を入力してください"); return; }
        var existing = SelectedTemplate is not null ? _data.Templates.IndexOf(SelectedTemplate) : -1;
        var tpl = new Template
        {
            Id = existing >= 0 ? _data.Templates[existing].Id : Guid.NewGuid().ToString(),
            Name = name,
            ClientZip = ClientZip, ClientAddr = ClientAddr, ClientName = ClientName, ClientSuffix = ClientSuffix,
            Items = Items.Select(i => i.ToItem()).ToList(),
            Remarks = Remarks,
        };
        if (existing >= 0) _data.Templates[existing] = tpl; else _data.Templates.Add(tpl);
        _store.Save(_data);
        Replace(Templates, _data.Templates);
        SelectedTemplate = Templates[existing >= 0 ? existing : ^1];
        TemplateName = "";
        _ui.Alert("テンプレートを保存しました");
    }

    public void TemplateLoad()
    {
        if (SelectedTemplate is not { } t) { _ui.Alert("読み込むテンプレートを選択してください"); return; }
        _selectedClient = null; Raise(nameof(SelectedClient));
        ClientZip = t.ClientZip; ClientAddr = t.ClientAddr; ClientName = t.ClientName;
        ClientSuffix = string.IsNullOrEmpty(t.ClientSuffix) ? "御中" : t.ClientSuffix;
        Remarks = t.Remarks;
        SetItems(t.Items);
    }

    public void TemplateDelete()
    {
        if (SelectedTemplate is not { } t) return;
        if (!_ui.Confirm($"テンプレート「{t.Name}」を削除しますか?")) return;
        _data.Templates.Remove(t);
        _store.Save(_data);
        Replace(Templates, _data.Templates);
        SelectedTemplate = null;
    }

    // ---- 月別集計と履歴 ----
    private string _summaryYear = DateTime.Today.Year.ToString(CultureInfo.InvariantCulture);
    public string SummaryYear
    {
        get => _summaryYear;
        set { if (value is not null && Set(ref _summaryYear, value)) DrawSummary(); }
    }
    public string SummaryTotalLine { get; private set; } = "";
    public bool SummaryEmpty => SummaryRows.Count == 0;

    private void RefreshSummary()
    {
        var years = Summary.Years(_data.Orders, DateTime.Today.Year.ToString(CultureInfo.InvariantCulture));
        Replace(SummaryYears, years);
        DrawSummary();
    }

    private void DrawSummary()
    {
        var rows = Summary.ByMonth(_data.Orders, SummaryYear);
        Replace(SummaryRows, rows);
        SummaryTotalLine = $"合計　{rows.Sum(r => r.Count)}件　¥{Calc.Yen(rows.Sum(r => r.Total))}";
        Raise(nameof(SummaryTotalLine)); Raise(nameof(SummaryEmpty));
    }

    private void RefreshHistory()
    {
        var sorted = _data.Orders.OrderByDescending(o => o.UpdatedAt ?? "", StringComparer.Ordinal)
            .Select(o => new HistoryRow(o.Id, $"No.{o.No} {o.Date}", string.IsNullOrEmpty(o.ClientName) ? "(宛先未設定)" : o.ClientName, $"¥{Calc.Yen(o.Total)}"));
        Replace(History, sorted);
        Raise(nameof(HistoryEmpty));
    }
    public bool HistoryEmpty => History.Count == 0;

    public void OpenOrder(string id)
    {
        var o = _data.Orders.Find(x => x.Id == id);
        if (o is null) return;
        _currentOrderId = o.Id;
        DocNo = o.No;
        DocDate = DateTime.TryParseExact(o.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        _selectedSender = null; Raise(nameof(SelectedSender));
        SenderZip = o.SenderZip; SenderAddr = o.SenderAddr; SenderName = o.SenderName;
        _selectedClient = null; Raise(nameof(SelectedClient));
        ClientZip = o.ClientZip; ClientAddr = o.ClientAddr; ClientName = o.ClientName;
        ClientSuffix = string.IsNullOrEmpty(o.ClientSuffix) ? "御中" : o.ClientSuffix;
        Remarks = o.Remarks;
        SetItems(o.Items);
    }

    public void DeleteOrder(string id)
    {
        if (!_ui.Confirm("この履歴を削除しますか?")) return;
        OrderService.Delete(_data, id);
        _store.Save(_data);
        RefreshHistory();
        RefreshSummary();
    }

    public void NewOrder()
    {
        _currentOrderId = Guid.NewGuid().ToString();
        DocNo = _data.LastNo.ToString(CultureInfo.InvariantCulture);
        DocDate = DateTime.Today;
        Remarks = "";
        Items.Clear();
        AddItem();
    }

    // ---- 保存と PDF ----
    private Order BuildOrder()
    {
        RecalcTotals();
        return new Order
        {
            Id = _currentOrderId, No = DocNo, Date = DocDateText,
            SenderName = SenderName, SenderZip = SenderZip, SenderAddr = SenderAddr,
            ClientName = ClientName, ClientZip = ClientZip, ClientAddr = ClientAddr, ClientSuffix = ClientSuffix,
            Items = Items.Select(i => i.ToItem()).ToList(),
            Remarks = Remarks, Subtotal = _subtotal, Tax = _tax, Total = _total,
        };
    }

    private Order? SaveCurrentOrder()
    {
        if (string.IsNullOrWhiteSpace(DocNo)) { _ui.Alert("発注書No.を入力してください"); return null; }
        if (string.IsNullOrWhiteSpace(ClientName)) { _ui.Alert("宛先を入力してください"); return null; }
        var order = BuildOrder();
        // 画面を開いている間に、ほかで書き換えられていても失わないよう、保存の直前に読み直す
        var (fresh, _) = _store.Load();
        OrderService.Upsert(fresh, order);
        _store.Save(fresh);
        _data = fresh;
        RefreshHistory();
        RefreshSummary();
        return order;
    }

    public void SaveOrder()
    {
        if (SaveCurrentOrder() is not null) _ui.Alert("履歴に保存しました");
    }

    public void ExportPdf()
    {
        if (SaveCurrentOrder() is not { } order) return;
        var path = _ui.AskPdfPath(FileNames.Clean($"発注書_No{order.No}.pdf") + ".pdf");
        if (path is null) return;
        OrderPdf.Generate(path, order);
        _ui.Alert("PDFを保存しました:\n" + path);
    }
}

public sealed record HistoryRow(string Id, string Line1, string Line2, string Amount);
