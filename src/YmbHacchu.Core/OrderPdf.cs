using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace YmbHacchu.Core;

/// <summary>発注書を A4 の PDF にする(画面のシートと同じ配置)。</summary>
public static class OrderPdf
{
    // フォント名は、OS の言語によって、日本語名(游ゴシック)か英語名(Yu Gothic)で登録されている。
    // QuestPDF 2026.9 以降は、存在しないフォントを候補に入れると止まるため、入っているものだけを選ぶ。
    private static readonly string[] Candidates =
    {
        "游ゴシック", "Yu Gothic", "メイリオ", "Meiryo", "BIZ UDPゴシック", "ＭＳ ゴシック", "MS Gothic",
    };

    private static readonly string Font;

    static OrderPdf()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        // 2026.9 以降は、システムのフォントを、既定では使わない。日本語は Windows に入っている游ゴシック等を使う。
        QuestPDF.Settings.UseSystemFonts = true;
        var available = FontManager.GetSystemFonts().Select(f => f.FamilyName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // 日本語のフォントが無い環境(ビルド用のマシンなど)でも、落とさずに作る(日本語は表示されない)
        Font = Candidates.FirstOrDefault(available.Contains)
            ?? (available.Contains("Arial") ? "Arial" : available.OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault())
            ?? throw new InvalidOperationException("PDF に使えるフォントが、1つも見つかりません");
    }

    public static void Generate(string path, Order o)
    {
        var (subtotal, tax, total) = (o.Subtotal, o.Tax, o.Total);
        var wareki = Calc.Wareki(o.Date);

        Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.MarginVertical(12, Unit.Millimetre);
            page.MarginHorizontal(14, Unit.Millimetre);
            page.DefaultTextStyle(x => x.FontFamily(Font).FontSize(10));

            page.Content().Column(col =>
            {
                col.Spacing(6);

                // 題名と番号
                col.Item().Row(row =>
                {
                    row.RelativeItem().AlignCenter().Text("発　　注　　書").FontSize(20).Bold();
                    row.AutoItem().AlignBottom().Text(t =>
                    {
                        t.Span("No. ").Bold();
                        t.Span(o.No).Underline();
                    });
                });
                col.Item().AlignRight().Text(wareki);

                // 宛先(左)と発注元(右)
                col.Item().Row(row =>
                {
                    row.RelativeItem().PaddingRight(10).Column(c =>
                    {
                        if (o.ClientZip.Length > 0) c.Item().Text($"〒{o.ClientZip}").FontSize(9);
                        c.Item().Text(string.IsNullOrEmpty(o.ClientAddr) ? " " : o.ClientAddr);
                        c.Item().BorderBottom(0.7f).PaddingTop(4).Text(t =>
                        {
                            t.Span(o.ClientName).FontSize(12);
                            t.Span("　" + o.ClientSuffix).FontSize(11);
                        });
                    });
                    row.RelativeItem().PaddingLeft(10).Column(c =>
                    {
                        if (o.SenderZip.Length > 0) c.Item().Text($"〒{o.SenderZip}").FontSize(9);
                        c.Item().Text(string.IsNullOrEmpty(o.SenderAddr) ? " " : o.SenderAddr);
                        c.Item().PaddingTop(4).Text(o.SenderName).Bold();
                    });
                });

                col.Item().PaddingTop(4).Text("下記の通り御発注申し上げます。").FontSize(9);

                // 合計金額
                col.Item().AlignCenter().Text(t =>
                {
                    t.Span($"合計金額　¥{Calc.Yen(subtotal)}-").FontSize(14).Bold();
                    t.Span("（消費税別）").FontSize(9);
                });

                // 明細
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn(38);
                        c.RelativeColumn(10);
                        c.RelativeColumn(8);
                        c.RelativeColumn(16);
                        c.RelativeColumn(22);
                    });

                    static IContainer Cell(IContainer c) => c.Border(0.5f).BorderColor(Colors.Grey.Darken3).Padding(3);
                    static IContainer Head(IContainer c) => Cell(c).Background(Colors.Grey.Lighten3).AlignCenter();

                    table.Header(h =>
                    {
                        h.Cell().Element(Head).Text("品　　名").Bold();
                        h.Cell().Element(Head).Text("数　量").Bold();
                        h.Cell().Element(Head).Text("単　位").Bold();
                        h.Cell().Element(Head).Text("単　価").Bold();
                        h.Cell().Element(Head).Text("金　　額").Bold();
                    });

                    foreach (var it in o.Items)
                    {
                        table.Cell().Element(Cell).MinHeight(16).Text(it.Name);
                        table.Cell().Element(Cell).AlignRight().Text(it.Qty);
                        table.Cell().Element(Cell).AlignCenter().Text(it.Unit);
                        table.Cell().Element(Cell).AlignRight().Text(it.Price);
                        table.Cell().Element(Cell).AlignRight().Text(it.Amount);
                    }

                    void Footer(string label, string value)
                    {
                        table.Cell().ColumnSpan(4).Element(Cell).Background(Colors.Grey.Lighten4).AlignRight().Text(label).Bold();
                        table.Cell().Element(Cell).Background(Colors.Grey.Lighten4).AlignRight().Text(value).Bold();
                    }
                    Footer("小　　計　(10％対象)", Calc.Yen(subtotal));
                    Footer("消 費 税 等 (10％)", Calc.Yen(tax));
                    Footer("合　　　計", Calc.Yen(total));
                });

                // 備考
                col.Item().PaddingTop(4).Column(c =>
                {
                    c.Item().Text("備考：");
                    c.Item().Border(0.7f).MinHeight(70).Padding(6).Text(o.Remarks).FontSize(10);
                });
            });
        })).GeneratePdf(path);
    }
}
