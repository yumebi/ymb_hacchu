using YmbHacchu.Core;

namespace YmbHacchu.Tests;

public class CalcTests
{
    [Theory]
    [InlineData("12abc", 12)]
    [InlineData("  3.5kg", 3.5)]
    [InlineData("-7", -7)]
    [InlineData(".5", 0.5)]
    [InlineData("1e3", 1000)]
    public void ParseFloat_は_javascript_と同じ(string s, double expected) => Assert.Equal(expected, Calc.ParseFloat(s));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData(null)]
    public void ParseFloat_は_読めなければ_NaN(string? s) => Assert.True(double.IsNaN(Calc.ParseFloat(s)));

    [Fact]
    public void 金額は_数量と単価の積_どちらかが読めなければ_null()
    {
        Assert.Equal("200", Calc.AutoAmount("2", "100"));
        Assert.Equal("0.30000000000000004", Calc.AutoAmount("3", "0.1"));
        Assert.Null(Calc.AutoAmount("", "100"));
        Assert.Null(Calc.AutoAmount("2", "x"));
    }

    [Fact]
    public void 消費税は_10パーセントを切り捨てる()
    {
        var items = new[] { new Item { Amount = "105" }, new Item { Amount = "abc" }, new Item { Amount = "" } };
        var (sub, tax, total) = Calc.Totals(items);
        Assert.Equal(105, sub);
        Assert.Equal(10, tax); // 10.5 → 10
        Assert.Equal(115, total);
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(1234567, "1,234,567")]
    [InlineData(2.5, "3")]
    [InlineData(2.4, "2")]
    [InlineData(-2.5, "-2")] // JavaScript の Math.round と同じ(.5 は大きいほうへ)
    public void 円の表示は_四捨五入と3桁区切り(double n, string expected) => Assert.Equal(expected, Calc.Yen(n));

    [Theory]
    [InlineData("2026-12-04", "令和 8 年 12 月 4 日")]
    [InlineData("2019-05-01", "令和 元 年 5 月 1 日")]
    [InlineData("2019-04-30", "2019年 4月 30日")]
    [InlineData("", "")]
    [InlineData("不正", "")]
    public void 和暦(string date, string expected) => Assert.Equal(expected, Calc.Wareki(date));

    [Fact]
    public void 月別集計は_件数のある月だけ_年は新しい順()
    {
        var orders = new List<Order>
        {
            new() { Id = "1", Date = "2026-11-05", Total = 100 },
            new() { Id = "2", Date = "2026-11-20", Total = 250 },
            new() { Id = "3", Date = "2026-03-01", Total = 10 },
            new() { Id = "4", Date = "2025-12-31", Total = 7 },
        };
        var rows = Summary.ByMonth(orders, "2026");
        Assert.Equal(new[] { 3, 11 }, rows.Select(r => r.Month).ToArray());
        Assert.Equal(350, rows[1].Total);
        Assert.Equal(2, rows[1].Count);
        Assert.Equal(new[] { "2026", "2025" }, Summary.Years(orders, "2026"));
        Assert.Equal(new[] { "2027", "2026", "2025" }, Summary.Years(orders, "2027"));
    }
}

public class OrderServiceTests
{
    [Fact]
    public void 発注の保存は_作成日時を保ち_番号を進める()
    {
        var data = new AppData();
        OrderService.Upsert(data, new Order { Id = "o1", No = "5" });
        Assert.Equal(6, data.LastNo);
        var created = data.Orders[0].CreatedAt;
        Assert.NotNull(created);

        OrderService.Upsert(data, new Order { Id = "o1", No = "3", Remarks = "更新" });
        Assert.Equal(6, data.LastNo);
        Assert.Single(data.Orders);
        Assert.Equal(created, data.Orders[0].CreatedAt);
        Assert.Equal("更新", data.Orders[0].Remarks);

        OrderService.Delete(data, "o1");
        Assert.Empty(data.Orders);
    }

    [Theory]
    [InlineData("12abc", 12L)]
    [InlineData("  -7", -7L)]
    [InlineData("abc", null)]
    [InlineData("", null)]
    public void ParseInt_は_javascript_と同じ(string s, long? expected) => Assert.Equal(expected, OrderService.ParseInt(s));
}

public class UpdateCheckTests
{
    [Theory]
    [InlineData("v1.2.3", new[] { 1, 2, 3 })]
    [InlineData("1.10", new[] { 1, 10 })]
    public void 版番号を読む(string text, int[] expected) => Assert.Equal(expected, UpdateCheck.ParseVersion(text));

    [Theory]
    [InlineData("latest")]
    [InlineData("")]
    [InlineData("1.2.3-beta")]
    public void 版番号として読めなければ_null(string text) => Assert.Null(UpdateCheck.ParseVersion(text));

    [Theory]
    [InlineData("1.10.0", "1.9.0", true)]
    [InlineData("1.2.6", "1.2.5", true)]
    [InlineData("1.2", "1.2.0", false)]
    [InlineData("1.2.5", "1.2.5", false)]
    [InlineData("x", "1.0.0", false)]
    public void 新しいかどうかは_数値で比べる(string latest, string current, bool expected) =>
        Assert.Equal(expected, UpdateCheck.IsNewer(latest, current));

    [Fact]
    public void 案内するリンクは_自リポジトリ配下だけ()
    {
        Assert.True(UpdateCheck.IsAllowedUrl("https://github.com/yumebi/ymb_hacchu/releases/tag/v1", "yumebi/ymb_hacchu"));
        Assert.False(UpdateCheck.IsAllowedUrl("https://github.com/yumebi/ymb_hacchu.evil.com/x", "yumebi/ymb_hacchu"));
        Assert.False(UpdateCheck.IsAllowedUrl(null, "yumebi/ymb_hacchu"));
    }
}

public class PdfTests
{
    [Fact]
    public void 発注書の_pdf_が_1ページで作れる()
    {
        using var d = new TempDir();
        var order = new Order
        {
            No = "7", Date = "2026-12-04", ClientName = "サンプル株式会社", ClientSuffix = "御中", ClientZip = "100-0001", ClientAddr = "東京都\n千代田区",
            SenderName = "株式会社自社", SenderZip = "530-0001", SenderAddr = "大阪府", Remarks = "備考です",
            Items = { new Item { Name = "品名", Qty = "2", Unit = "個", Price = "100", Amount = "200" } },
            Subtotal = 200, Tax = 20, Total = 220,
        };
        var path = d.File("out.pdf");
        OrderPdf.Generate(path, order);
        var bytes = File.ReadAllBytes(path);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(bytes, 0, 5));
        Assert.True(bytes.Length > 5000);
    }
}
