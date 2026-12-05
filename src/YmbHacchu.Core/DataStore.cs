using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YmbHacchu.Core;

public enum RecoveryKind { RestoredBackup, Empty, RestoredMissing }

/// <summary>復元したときに、利用者へ知らせる内容。</summary>
public sealed record Recovery(RecoveryKind Kind, string? CorruptPath, string? From);

/// <summary>画面から来る数値や null も、文字列として読む(以前の版のデータにも耐える)。</summary>
internal sealed class LenientStringConverter : JsonConverter<string>
{
    // null も変換を通す(通さないと、null のまま入ってしまう)
    public override bool HandleNull => true;

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String: return reader.GetString() ?? "";
            case JsonTokenType.Number: return Encoding.UTF8.GetString(reader.ValueSpan);
            case JsonTokenType.True: return "true";
            case JsonTokenType.False: return "false";
            case JsonTokenType.StartArray:
            case JsonTokenType.StartObject:
                reader.Skip();
                return "";
            default: return "";
        }
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}

/// <summary>
/// 発注データ(data.json)の読み書き。Electron 版の dataStore.js / atomicWrite.js と同じ動き。
/// - 保存は原子的(一時ファイル + rename)。書き込み中に落ちても、元のファイルは壊れない
/// - 保存のたびに、直前の正常なファイルを .bak に残す。さらに、その日の最初の保存の前の状態を
///   backups/ に日次で残す(古いものは dailyKeep 件まで)
/// - 壊れたファイルを読み込んだときは、黙って空データにせず、壊れたファイルを退避してから
///   .bak(次に日次バックアップ)から復元する。退避したファイルは上書き・削除しない
/// </summary>
public sealed class DataStore
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new LenientStringConverter() },
    };

    private readonly string _file;
    private readonly string _backupFile;
    private readonly string _dailyDir;
    private readonly int _dailyKeep;
    private readonly Func<DateTime> _now;

    public DataStore(string file, int dailyKeep = 14, Func<DateTime>? now = null)
    {
        _file = file;
        _backupFile = file + ".bak";
        _dailyDir = Path.Combine(Path.GetDirectoryName(file) ?? ".", "backups");
        _dailyKeep = dailyKeep;
        _now = now ?? (() => DateTime.Now);
    }

    public string FilePath => _file;

    // ---- 読み込み ----

    private enum ReadState { Ok, Missing, Bad }

    private (ReadState State, AppData? Data, string? Text) TryRead(string path)
    {
        string text;
        try { text = File.ReadAllText(path, Encoding.UTF8); }
        catch (FileNotFoundException) { return (ReadState.Missing, null, null); }
        catch (DirectoryNotFoundException) { return (ReadState.Missing, null, null); }
        catch (Exception) { return (ReadState.Bad, null, null); }
        var data = Parse(text);
        return data is null ? (ReadState.Bad, null, null) : (ReadState.Ok, data, text);
    }

    /// <summary>JSON として読めて、オブジェクトであること(配列や null は壊れているとみなす)。足りない項目は既定値で補う。</summary>
    public static AppData? Parse(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var data = doc.RootElement.Deserialize<AppData>(Json);
            if (data is null) return null;
            data.Senders ??= new();
            data.Clients ??= new();
            data.Templates ??= new();
            data.Orders ??= new();
            if (data.LastNo <= 0) data.LastNo = 1;
            return data;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private List<string> DailyFiles()
    {
        try
        {
            return Directory.GetFiles(_dailyDir, "data-*.json")
                .Select(p => Path.GetFileName(p))
                .Where(n => n.Length == "data-00000000.json".Length && n.Substring(5, 8).All(char.IsAsciiDigit))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception)
        {
            return new();
        }
    }

    private (AppData Data, string Text, string Path)? LatestUsableDaily()
    {
        foreach (var name in Enumerable.Reverse(DailyFiles()))
        {
            var path = Path.Combine(_dailyDir, name);
            var (state, data, text) = TryRead(path);
            if (state == ReadState.Ok) return (data!, text!, path);
        }
        return null;
    }

    /// <summary>壊れたファイルを、上書きされない名前に移す。移せなければコピーして残す。</summary>
    private string Quarantine()
    {
        var dest = $"{_file}.corrupt-{_now():yyyyMMdd-HHmmss}";
        try { File.Move(_file, dest); }
        catch (Exception) { try { File.Copy(_file, dest, true); } catch (Exception) { /* 残せなくても、読み込みは続ける */ } }
        return dest;
    }

    /// <summary>読み込む。壊れていた場合は、退避してから、バックアップで復元する。</summary>
    public (AppData Data, Recovery? Recovery) Load()
    {
        var (state, data, _) = TryRead(_file);
        if (state == ReadState.Ok) return (data!, null);

        if (state == ReadState.Missing)
        {
            // 初回起動。または、ファイルだけが消えている場合の救済として、バックアップから戻す。
            var (bs, bdata, btext) = TryRead(_backupFile);
            if (bs == ReadState.Ok)
            {
                TryAtomicWrite(_file, btext!);
                return (bdata!, new Recovery(RecoveryKind.RestoredMissing, null, _backupFile));
            }
            return (new AppData(), null);
        }

        // 壊れている。まず退避して、証拠を残す。
        var corrupt = Quarantine();
        var (s2, d2, t2) = TryRead(_backupFile);
        if (s2 == ReadState.Ok)
        {
            TryAtomicWrite(_file, t2!);
            return (d2!, new Recovery(RecoveryKind.RestoredBackup, corrupt, _backupFile));
        }
        var daily = LatestUsableDaily();
        if (daily is { } dl)
        {
            TryAtomicWrite(_file, dl.Text);
            return (dl.Data, new Recovery(RecoveryKind.RestoredBackup, corrupt, dl.Path));
        }
        return (new AppData(), new Recovery(RecoveryKind.Empty, corrupt, null));
    }

    // ---- 保存 ----

    private void BackupBeforeSave()
    {
        var (state, _, text) = TryRead(_file);
        if (state != ReadState.Ok) return; // 壊れているものでバックアップを上書きしない
        TryAtomicWrite(_backupFile, text!);

        var daily = Path.Combine(_dailyDir, $"data-{_now():yyyyMMdd}.json");
        if (File.Exists(daily)) return;
        if (!TryAtomicWrite(daily, text!)) return;
        var files = DailyFiles();
        foreach (var name in files.Take(Math.Max(0, files.Count - _dailyKeep)))
        {
            try { File.Delete(Path.Combine(_dailyDir, name)); } catch (Exception) { /* 消せなくても保存は続ける */ }
        }
    }

    public void Save(AppData data)
    {
        BackupBeforeSave();
        AtomicWrite(_file, JsonSerializer.Serialize(data, Json));
    }

    // ---- 原子的な書き込み ----

    private static bool TryAtomicWrite(string file, string text)
    {
        try { AtomicWrite(file, text); return true; }
        catch (Exception) { return false; }
    }

    /// <summary>同じフォルダの一時ファイルへ書き込み、ディスクへ反映してから rename で置き換える。失敗したら一時ファイルを消す。</summary>
    public static void AtomicWrite(string file, string text)
    {
        var dir = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir ?? ".", $".{Path.GetFileName(file)}.{Environment.ProcessId}.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.tmp");
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var bytes = new UTF8Encoding(false).GetBytes(text);
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            // ウイルス対策ソフトや検索インデクサがファイルを一瞬つかんでいて、置き換えに失敗することがある。やり直す。
            for (var attempt = 1; ; attempt++)
            {
                try { File.Move(tmp, file, true); return; }
                catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < 6)
                {
                    Thread.Sleep(25 * attempt);
                }
            }
        }
        catch
        {
            try { File.Delete(tmp); } catch (Exception) { /* 一時ファイルが無い */ }
            throw;
        }
    }
}
