using System.Text.Json;
using YmbHacchu.Core;

namespace YmbHacchu.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hacchu_wpf_" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() { try { Directory.Delete(Path, true); } catch (Exception) { /* 後始末の失敗は無視 */ } }
}

public class DataStoreTests
{
    private static readonly DateTime Day = new(2026, 11, 28, 12, 0, 0);

    private static DataStore Store(TempDir d, int keep = 14, Func<DateTime>? now = null) =>
        new(d.File("data.json"), keep, now ?? (() => Day));

    private static AppData WithLastNo(int n) => new() { LastNo = n };

    [Fact]
    public void 保存して読み込める()
    {
        using var d = new TempDir();
        var s = Store(d);
        var data = new AppData { LastNo = 5 };
        data.Senders.Add(new Sender { Name = "自社", Zip = "100-0001", Addr = "東京都" });
        s.Save(data);
        var (loaded, recovery) = s.Load();
        Assert.Null(recovery);
        Assert.Equal(5, loaded.LastNo);
        Assert.Equal("自社", loaded.Senders[0].Name);
    }

    [Fact]
    public void ファイルが無ければ空データで_復元の通知は出ない()
    {
        using var d = new TempDir();
        var (data, recovery) = Store(d).Load();
        Assert.Null(recovery);
        Assert.Empty(data.Orders);
        Assert.Equal(1, data.LastNo);
    }

    [Fact]
    public void 足りない項目は既定値で補う()
    {
        using var d = new TempDir();
        File.WriteAllText(d.File("data.json"), """{"orders":[{"id":"1"}]}""");
        var (data, _) = Store(d).Load();
        Assert.Empty(data.Senders);
        Assert.Equal(1, data.LastNo);
        Assert.Equal("1", data.Orders[0].Id);
    }

    [Fact]
    public void 数値で入っている項目も文字列として読む()
    {
        using var d = new TempDir();
        File.WriteAllText(d.File("data.json"), """{"orders":[{"id":"1","items":[{"name":"品","qty":2,"price":100.5,"amount":null}]}]}""");
        var (data, recovery) = Store(d).Load();
        Assert.Null(recovery);
        var it = data.Orders[0].Items[0];
        Assert.Equal("2", it.Qty);
        Assert.Equal("100.5", it.Price);
        Assert.Equal("", it.Amount);
    }

    [Fact]
    public void 知らない項目は_書き戻しても残る()
    {
        using var d = new TempDir();
        File.WriteAllText(d.File("data.json"), """{"orders":[{"id":"1","memo":"残す"}],"extra":{"a":1}}""");
        var s = Store(d);
        var (data, _) = s.Load();
        s.Save(data);
        var text = File.ReadAllText(d.File("data.json"));
        Assert.Contains("\"memo\": \"残す\"", text);
        Assert.Contains("\"extra\"", text);
    }

    [Fact]
    public void 保存のたびに_直前の正常なファイルが_bak_に残る()
    {
        using var d = new TempDir();
        var s = Store(d);
        s.Save(WithLastNo(1));
        s.Save(WithLastNo(2));
        Assert.Equal(1, DataStore.Parse(File.ReadAllText(d.File("data.json.bak")))!.LastNo);
    }

    [Fact]
    public void 壊れたファイルは退避し_bak_から復元する()
    {
        using var d = new TempDir();
        var s = Store(d);
        s.Save(WithLastNo(1));
        s.Save(WithLastNo(7));
        File.WriteAllText(d.File("data.json"), "{ broken");
        var (data, recovery) = s.Load();
        Assert.Equal(1, data.LastNo);
        Assert.Equal(RecoveryKind.RestoredBackup, recovery!.Kind);
        Assert.Equal("{ broken", File.ReadAllText(recovery.CorruptPath!));
        Assert.Equal(1, s.Load().Data.LastNo); // 復元したファイルが、もう一度、読める
    }

    [Fact]
    public void 壊れていて_bak_も無ければ_空データで起動するが_壊れたファイルは残る()
    {
        using var d = new TempDir();
        File.WriteAllText(d.File("data.json"), "{ broken");
        var (data, recovery) = Store(d).Load();
        Assert.Empty(data.Orders);
        Assert.Equal(RecoveryKind.Empty, recovery!.Kind);
        Assert.True(File.Exists(recovery.CorruptPath));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("123")]
    [InlineData("\"text\"")]
    public void 配列や_null_のjsonも壊れているとみなす(string body)
    {
        using var d = new TempDir();
        File.WriteAllText(d.File("data.json"), body);
        Assert.Equal(RecoveryKind.Empty, Store(d).Load().Recovery!.Kind);
    }

    [Fact]
    public void 壊れた状態で保存しても_bak_を壊れたもので上書きしない()
    {
        using var d = new TempDir();
        var s = Store(d);
        s.Save(WithLastNo(1));
        s.Save(WithLastNo(2));
        File.WriteAllText(d.File("data.json"), "{ broken");
        s.Save(WithLastNo(3));
        Assert.NotNull(DataStore.Parse(File.ReadAllText(d.File("data.json.bak"))));
    }

    [Fact]
    public void ファイルだけが消えた場合は_bak_から戻す()
    {
        using var d = new TempDir();
        var s = Store(d);
        s.Save(WithLastNo(1));
        s.Save(WithLastNo(2));
        File.Delete(d.File("data.json"));
        var (data, recovery) = s.Load();
        Assert.Equal(1, data.LastNo);
        Assert.Equal(RecoveryKind.RestoredMissing, recovery!.Kind);
    }

    [Fact]
    public void bak_も壊れていれば_日次バックアップから復元する()
    {
        using var d = new TempDir();
        var s = Store(d);
        s.Save(WithLastNo(1));
        s.Save(WithLastNo(2)); // 日次バックアップに lastNo=1 が残る
        File.WriteAllText(d.File("data.json.bak"), "{ broken");
        File.WriteAllText(d.File("data.json"), "{ broken");
        var (data, recovery) = s.Load();
        Assert.Equal(1, data.LastNo);
        Assert.Equal(RecoveryKind.RestoredBackup, recovery!.Kind);
    }

    [Fact]
    public void 日次バックアップは_その日の最初の保存の前の状態を_1日1つだけ残す()
    {
        using var d = new TempDir();
        var day = new DateTime(2026, 11, 27, 9, 0, 0);
        var s = Store(d, now: () => day);
        s.Save(WithLastNo(1));
        s.Save(WithLastNo(2));
        s.Save(WithLastNo(3));
        Assert.Equal(1, DataStore.Parse(File.ReadAllText(d.File("backups/data-20261127.json")))!.LastNo);
        day = new DateTime(2026, 11, 28, 9, 0, 0);
        s.Save(WithLastNo(4));
        Assert.Equal(3, DataStore.Parse(File.ReadAllText(d.File("backups/data-20261128.json")))!.LastNo);
    }

    [Fact]
    public void 日次バックアップは古いものから消えて_指定の件数に収まる()
    {
        using var d = new TempDir();
        var day = new DateTime(2026, 11, 1, 9, 0, 0);
        var s = Store(d, keep: 3, now: () => day);
        s.Save(WithLastNo(0));
        for (var n = 1; n <= 6; n++)
        {
            day = new DateTime(2026, 11, 1 + n, 9, 0, 0);
            s.Save(WithLastNo(n));
        }
        var names = Directory.GetFiles(d.File("backups")).Select(Path.GetFileName).OrderBy(x => x).ToList();
        Assert.Equal(new[] { "data-20261105.json", "data-20261106.json", "data-20261107.json" }, names);
    }

    [Fact]
    public void 保存に失敗しても_元のファイルは壊れず_一時ファイルも残らない()
    {
        using var d = new TempDir();
        var s = Store(d);
        s.Save(WithLastNo(1));
        // data.json の場所をフォルダにして、置き換えを失敗させる
        var blocked = d.File("blocked");
        Directory.CreateDirectory(Path.Combine(blocked, "data.json"));
        var bad = new DataStore(Path.Combine(blocked, "data.json"));
        Assert.ThrowsAny<Exception>(() => bad.Save(WithLastNo(2)));
        Assert.DoesNotContain(Directory.GetFiles(blocked), f => f.EndsWith(".tmp"));
        Assert.Equal(1, s.Load().Data.LastNo);
    }

    [Fact]
    public void 日本語は_エスケープせずに書く()
    {
        using var d = new TempDir();
        var s = Store(d);
        var data = new AppData();
        data.Clients.Add(new Client { Name = "株式会社サンプル", Suffix = "御中" });
        s.Save(data);
        Assert.Contains("株式会社サンプル", File.ReadAllText(d.File("data.json")));
    }
}
