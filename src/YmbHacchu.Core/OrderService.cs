using System.Globalization;
using System.Text.RegularExpressions;

namespace YmbHacchu.Core;

/// <summary>発注書の保存・削除のルール(Electron 版の main.js と同じ)。</summary>
public static class OrderService
{
    private static readonly Regex LeadingInt = new(@"^\s*[+-]?\d+", RegexOptions.Compiled);

    /// <summary>JavaScript の parseInt(text, 10)。先頭の整数だけを読み、読めなければ null。</summary>
    public static long? ParseInt(string? s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        var m = LeadingInt.Match(s);
        return m.Success && long.TryParse(m.Value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>既存の発注書なら作成日時を保って更新、なければ追加する。番号が lastNo 以上なら、lastNo を進める。</summary>
    public static void Upsert(AppData data, Order order, DateTime? nowUtc = null)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        var idx = data.Orders.FindIndex(o => o.Id == order.Id);
        if (idx >= 0)
        {
            order.CreatedAt = data.Orders[idx].CreatedAt;
            order.UpdatedAt = now;
            data.Orders[idx] = order;
        }
        else
        {
            order.CreatedAt = now;
            order.UpdatedAt = now;
            data.Orders.Add(order);
        }
        if (ParseInt(order.No) is { } no && no >= data.LastNo) data.LastNo = (int)(no + 1);
    }

    public static void Delete(AppData data, string id) => data.Orders.RemoveAll(o => o.Id == id);
}

/// <summary>更新確認(GitHub の公開済みリリースを見る)。取れない・版番号として読めない場合は「更新なし」。</summary>
public static class UpdateCheck
{
    private static readonly Regex VersionPattern = new(@"^[vV]?(\d+(?:\.\d+){0,3})$", RegexOptions.Compiled);

    public static int[]? ParseVersion(string? text)
    {
        var m = VersionPattern.Match((text ?? "").Trim());
        return m.Success ? m.Groups[1].Value.Split('.').Select(int.Parse).ToArray() : null;
    }

    /// <summary>latest が current より新しいか。どちらかが版番号として読めなければ false。</summary>
    public static bool IsNewer(string? latest, string? current)
    {
        var a = ParseVersion(latest);
        var b = ParseVersion(current);
        if (a is null || b is null) return false;
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var diff = (i < a.Length ? a[i] : 0) - (i < b.Length ? b[i] : 0);
            if (diff != 0) return diff > 0;
        }
        return false;
    }

    /// <summary>案内するリンクは自リポジトリの https://github.com/&lt;repo&gt;/ 配下だけ。</summary>
    public static bool IsAllowedUrl(string? url, string repo) =>
        url is not null && url.StartsWith($"https://github.com/{repo}/", StringComparison.Ordinal);

    public sealed record Release(string Version, string Url);

    public static async Task<Release?> FetchLatestAsync(string repo, HttpClient http, CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            req.Headers.UserAgent.ParseAdd("YMB-UpdateCheck");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            using var res = await http.SendAsync(req, cts.Token);
            if (!res.IsSuccessStatusCode) return null;
            using var doc = await System.Text.Json.JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(cts.Token), cancellationToken: cts.Token);
            var tag = doc.RootElement.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            var version = ParseVersion(tag);
            if (version is null) return null;
            var url = doc.RootElement.TryGetProperty("html_url", out var u) ? u.GetString() : null;
            return new Release(string.Join('.', version), IsAllowedUrl(url, repo) ? url! : "");
        }
        catch (Exception)
        {
            return null;
        }
    }
}

/// <summary>保存先のファイル名を整える(パスや拡張子を強制し、使えない文字を置き換える)。</summary>
public static class FileNames
{
    public static string Clean(string? suggested)
    {
        var s = suggested ?? "";
        var i = s.LastIndexOfAny(new[] { '/', '\\' });
        if (i >= 0) s = s[(i + 1)..];
        if (s.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        var chars = s.Select(c => c is '/' or '\\' or '?' or '%' or '*' or ':' or '|' or '"' or '<' or '>' || c < 0x20 ? '_' : c).ToArray();
        var cleaned = new string(chars);
        return cleaned.Length == 0 ? "発注書" : cleaned;
    }
}
