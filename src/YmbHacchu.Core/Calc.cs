using System.Globalization;
using System.Text.RegularExpressions;

namespace YmbHacchu.Core;

/// <summary>金額の計算、日付の表示。Electron 版の renderer.js と同じ結果にする。</summary>
public static class Calc
{
    private static readonly Regex LeadingNumber = new(@"^\s*[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?", RegexOptions.Compiled);
    private static readonly CultureInfo Ja = new("ja-JP");

    /// <summary>JavaScript の parseFloat。先頭の数値だけを読み、読めなければ NaN。</summary>
    public static double ParseFloat(string? s)
    {
        if (string.IsNullOrEmpty(s)) return double.NaN;
        var m = LeadingNumber.Match(s);
        return m.Success && double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
    }

    /// <summary>数量 × 単価。どちらかが数値でなければ null(金額は、そのままにする)。</summary>
    public static string? AutoAmount(string? qty, string? price)
    {
        var q = ParseFloat(qty);
        var p = ParseFloat(price);
        return double.IsNaN(q) || double.IsNaN(p) ? null : (q * p).ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>小計・消費税(10%、切り捨て)・合計。</summary>
    public static (double Subtotal, double Tax, double Total) Totals(IEnumerable<Item> items)
    {
        double subtotal = 0;
        foreach (var it in items)
        {
            var a = ParseFloat(it.Amount);
            subtotal += double.IsNaN(a) ? 0 : a;
        }
        var tax = Math.Floor(subtotal * 0.10);
        return (subtotal, tax, subtotal + tax);
    }

    /// <summary>円の表示(四捨五入、3桁区切り)。JavaScript の Math.round と同じく、.5 は大きいほうへ。</summary>
    public static string Yen(double n) => Math.Floor(n + 0.5).ToString("N0", Ja);

    /// <summary>和暦(令和のみ対応。それより前は西暦)。</summary>
    public static string Wareki(string? dateStr)
    {
        if (string.IsNullOrEmpty(dateStr) || !DateTime.TryParseExact(dateStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return "";
        if (d < new DateTime(2019, 5, 1)) return $"{d.Year}年 {d.Month}月 {d.Day}日";
        var year = d.Year - 2018;
        var label = year == 1 ? "元" : year.ToString(CultureInfo.InvariantCulture);
        return $"令和 {label} 年 {d.Month} 月 {d.Day} 日";
    }
}

public sealed record MonthRow(int Month, int Count, double Total);

public static class Summary
{
    /// <summary>発注履歴にある年(新しい順)。現在の年は、必ず含める。</summary>
    public static List<string> Years(IEnumerable<Order> orders, string currentYear)
    {
        var years = orders.Select(o => (o.Date ?? "").Length >= 4 ? o.Date[..4] : "").Where(y => y.Length > 0).ToHashSet();
        years.Add(currentYear);
        return years.OrderByDescending(y => y, StringComparer.Ordinal).ToList();
    }

    /// <summary>指定した年の月別の件数と合計(件数のある月だけ)。</summary>
    public static List<MonthRow> ByMonth(IEnumerable<Order> orders, string year)
    {
        var list = orders.ToList();
        var rows = new List<MonthRow>();
        for (var m = 1; m <= 12; m++)
        {
            var prefix = $"{year}-{m:00}";
            var hit = list.Where(o => (o.Date ?? "").StartsWith(prefix, StringComparison.Ordinal)).ToList();
            if (hit.Count > 0) rows.Add(new MonthRow(m, hit.Count, hit.Sum(o => o.Total)));
        }
        return rows;
    }
}
