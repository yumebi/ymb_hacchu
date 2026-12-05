using YmbHacchu;
using YmbHacchu.Core;

namespace YmbHacchu.Tests;

/// <summary>確認やメッセージを記録するだけの、試験用の画面。</summary>
internal sealed class FakeDialogs : IDialogs
{
    public List<string> Alerts { get; } = new();
    public bool ConfirmAnswer { get; set; } = true;
    public string? PdfPath { get; set; }
    public List<Recovery> Recoveries { get; } = new();

    public void Alert(string message) => Alerts.Add(message);
    public bool Confirm(string message) => ConfirmAnswer;
    public string? AskPdfPath(string suggestedFileName) => PdfPath;
    public void ShowRecovery(Recovery recovery) => Recoveries.Add(recovery);
}

public class MainViewModelTests
{
    private static (MainViewModel Vm, FakeDialogs Ui, TempDir Dir, DataStore Store) Make(string? initialJson = null)
    {
        var dir = new TempDir();
        if (initialJson is not null) File.WriteAllText(dir.File("data.json"), initialJson);
        var ui = new FakeDialogs();
        var store = new DataStore(dir.File("data.json"));
        var vm = new MainViewModel(store, ui);
        vm.Initialize();
        return (vm, ui, dir, store);
    }

    [Fact]
    public void 起動すると_番号は_lastNo_明細は1行()
    {
        var (vm, _, dir, _) = Make("""{"lastNo":12}""");
        using var _d = dir;
        Assert.Equal("12", vm.DocNo);
        Assert.Single(vm.Items);
        Assert.True(vm.HistoryEmpty);
    }

    [Fact]
    public void 数量と単価から金額が決まり_合計と消費税が出る()
    {
        var (vm, _, dir, _) = Make();
        using var _d = dir;
        vm.Items[0].Qty = "3";
        vm.Items[0].Price = "1000";
        Assert.Equal("3000", vm.Items[0].Amount);
        vm.AddItem();
        vm.Items[1].Amount = "105";
        Assert.Equal("3,105", vm.SubtotalText);
        Assert.Equal("310", vm.TaxText); // 310.5 → 310(切り捨て)
        Assert.Equal("3,415", vm.TotalText);
        Assert.Equal("¥3,105-", vm.SubtotalLine);
        vm.RemoveItem(vm.Items[1]);
        Assert.Equal("3,000", vm.SubtotalText);
    }

    [Fact]
    public void 発注元の_新規_編集_削除()
    {
        var (vm, ui, dir, store) = Make();
        using var _d = dir;
        vm.SenderNew();
        Assert.Contains("会社名を入力してください", ui.Alerts);

        vm.SenderName = "株式会社自社"; vm.SenderZip = "530-0001"; vm.SenderAddr = "大阪府";
        vm.SenderNew();
        Assert.Single(vm.Senders);
        Assert.Same(vm.Senders[0], vm.SelectedSender);
        Assert.Equal("株式会社自社", store.Load().Data.Senders[0].Name);

        vm.SenderName = "改名後";
        vm.SenderEdit();
        Assert.Equal("改名後", store.Load().Data.Senders[0].Name);

        vm.SenderDelete();
        Assert.Empty(vm.Senders);
        Assert.Null(vm.SelectedSender);
        Assert.Equal("", vm.SenderName);
        Assert.Empty(store.Load().Data.Senders);
    }

    [Fact]
    public void 宛先を選ぶと_フォームに入り_敬称の既定は御中()
    {
        var (vm, _, dir, _) = Make("""{"clients":[{"name":"A社","zip":"1","addr":"x","suffix":""},{"name":"B社","suffix":"様"}]}""");
        using var _d = dir;
        vm.SelectedClient = vm.Clients[0];
        Assert.Equal("A社", vm.ClientName);
        Assert.Equal("御中", vm.ClientSuffix);
        vm.SelectedClient = vm.Clients[1];
        Assert.Equal("様", vm.ClientSuffix);
        Assert.Equal("", vm.ClientZip);
    }

    [Fact]
    public void 保存すると履歴と月別集計に出て_番号が進む()
    {
        var (vm, ui, dir, store) = Make();
        using var _d = dir;
        vm.SaveOrder();
        Assert.Contains("宛先を入力してください", ui.Alerts);

        vm.ClientName = "サンプル株式会社";
        vm.DocNo = "7";
        vm.DocDate = new DateTime(2026, 12, 4);
        vm.Items[0].Name = "品"; vm.Items[0].Qty = "2"; vm.Items[0].Price = "500";
        vm.SaveOrder();
        Assert.Contains("履歴に保存しました", ui.Alerts);
        Assert.Single(vm.History);
        Assert.Equal("¥1,100", vm.History[0].Amount);
        Assert.Equal("No.7 2026-12-04", vm.History[0].Line1);
        Assert.Equal(8, store.Load().Data.LastNo);

        vm.SummaryYear = "2026";
        Assert.Single(vm.SummaryRows);
        Assert.Equal(12, vm.SummaryRows[0].Month);
        Assert.Equal("合計　1件　¥1,100", vm.SummaryTotalLine);

        // もう一度保存しても、同じ発注書は増えない
        vm.SaveOrder();
        Assert.Single(vm.History);
    }

    [Fact]
    public void 履歴を開く_削除する()
    {
        var (vm, ui, dir, store) = Make();
        using var _d = dir;
        vm.ClientName = "A社"; vm.DocNo = "1"; vm.Remarks = "備考A";
        vm.Items[0].Amount = "100";
        vm.SaveOrder();
        var id = vm.History[0].Id;

        vm.NewOrder();
        Assert.Equal("", vm.Remarks);
        vm.OpenOrder(id);
        Assert.Equal("A社", vm.ClientName);
        Assert.Equal("備考A", vm.Remarks);
        Assert.Equal("100", vm.Items[0].Amount);

        ui.ConfirmAnswer = false;
        vm.DeleteOrder(id);
        Assert.Single(vm.History);
        ui.ConfirmAnswer = true;
        vm.DeleteOrder(id);
        Assert.Empty(vm.History);
        Assert.Empty(store.Load().Data.Orders);
    }

    [Fact]
    public void テンプレートの_保存_読み込み_削除()
    {
        var (vm, ui, dir, store) = Make();
        using var _d = dir;
        vm.TemplateSave();
        Assert.Contains("テンプレート名を入力してください", ui.Alerts);

        vm.ClientName = "A社"; vm.Remarks = "毎月分";
        vm.Items[0].Name = "月額"; vm.Items[0].Amount = "300";
        vm.TemplateName = "毎月・A社";
        vm.TemplateSave();
        Assert.Single(vm.Templates);
        Assert.Equal("毎月・A社", store.Load().Data.Templates[0].Name);

        vm.ClientName = ""; vm.Remarks = ""; vm.NewOrder();
        vm.SelectedTemplate = vm.Templates[0];
        vm.TemplateLoad();
        Assert.Equal("A社", vm.ClientName);
        Assert.Equal("毎月分", vm.Remarks);
        Assert.Equal("月額", vm.Items[0].Name);

        vm.TemplateDelete();
        Assert.Empty(vm.Templates);
    }

    [Fact]
    public void 壊れたデータは_復元して知らせる()
    {
        var dir = new TempDir();
        using var _d = dir;
        var store = new DataStore(dir.File("data.json"));
        store.Save(new AppData { LastNo = 3 });
        store.Save(new AppData { LastNo = 9 });
        File.WriteAllText(dir.File("data.json"), "{ broken");
        var ui = new FakeDialogs();
        new MainViewModel(store, ui).Initialize();
        Assert.Single(ui.Recoveries);
        Assert.Equal(RecoveryKind.RestoredBackup, ui.Recoveries[0].Kind);
    }

    [Fact]
    public void PDF出力は_保存してから_指定の場所へ書く()
    {
        var (vm, ui, dir, _) = Make();
        using var _d = dir;
        vm.ClientName = "A社"; vm.DocNo = "2"; vm.DocDate = new DateTime(2026, 12, 4);
        vm.Items[0].Name = "品"; vm.Items[0].Amount = "100";

        ui.PdfPath = null; // 保存先の選択を取り消した
        vm.ExportPdf();
        Assert.Single(vm.History);
        Assert.False(File.Exists(dir.File("out.pdf")));

        ui.PdfPath = dir.File("out.pdf");
        vm.ExportPdf();
        Assert.True(File.Exists(dir.File("out.pdf")));
        Assert.Contains(ui.Alerts, a => a.StartsWith("PDFを保存しました"));
    }

    [Theory]
    [InlineData("発注書_No1.pdf", "発注書_No1")]
    [InlineData("C:\\Windows\\evil.PDF", "evil")]
    [InlineData("../../x/a:b*c.pdf", "a_b_c")]
    [InlineData("", "発注書")]
    [InlineData(".pdf", "発注書")]
    public void 保存名は_パスと拡張子と使えない文字を整える(string input, string expected) =>
        Assert.Equal(expected, FileNames.Clean(input));
}
