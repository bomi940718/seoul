using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using LawReview.Core.Review;

namespace LawReview.Core.Report;

/// <summary>
/// 검토 결과를 Excel(.xlsx)로 — 6단계 6-D. 사람이 화면에서 고친 판정이 얹힌 결과를 받는다(검토서 DOCX와 같은 값).
/// 시트: 요약 검토서 · 인증 의무 · 해당 지번 주요 법규 · 장별 상세검토 · 검토법규. 셀은 모두 글자(공유 문자열 없이 inline)라
/// 엑셀·한셀 어디서 열어도 같다. 조문 원문은 「근거 원문」 열에 그대로 싣는다(줄바꿈 유지).
/// </summary>
public sealed class XlsxReportBuilder
{
    private const string SummarySection = "요약";
    private const string CertSection = "각종 인증 의무 대상 여부";
    private const string SiteSection = "해당 지번 관련 주요 법규";
    private const string DistrictSection = "건축허가 관련 지구단위계획 지침";

    public void Build(ReviewResult result, string outputPath)
    {
        using var doc = SpreadsheetDocument.Create(outputPath, SpreadsheetDocumentType.Workbook);
        var wb = doc.AddWorkbookPart();
        wb.Workbook = new Workbook();
        var styles = wb.AddNewPart<WorkbookStylesPart>();
        styles.Stylesheet = Styles();
        var sheets = wb.Workbook.AppendChild(new Sheets());
        uint id = 1;

        var rows = result.Rows;
        var p = result.Project;
        string Head(ReviewRow r) => QuoteLocator.SplitReason(r.Reason).Head;
        string Loc(ReviewRow r) => QuoteLocator.Locate(r.Citations, QuoteLocator.SplitReason(r.Reason).Quote) is { } l
            ? $"{l.Location} — 「{QuoteLocator.SplitReason(r.Reason).Quote}」" : "";
        string Cites(ReviewRow r) => string.Join("\n", r.Citations.Where(c => c.Title is not ("(조회 실패)" or "(조문 없음)"))
            .Select(c => $"{c.LawName} {Art(c.ArticleNo)}{(c.Title.Length > 0 && !c.Title.StartsWith('[') ? $"({c.Title})" : c.Title.StartsWith('[') ? " " + c.Title : "")}").Distinct());

        var head = new[] { "법규명 및 조항", "근거 조문", "법적 기준", "설계 기준(산정식)", "판정", "판정 사유", "근거 원문 위치" };
        var widths = new double[] { 22, 34, 46, 40, 10, 40, 44 };
        object[] SumRow(ReviewRow r) => new object[]
        {
            r.Item.Title, Cites(r), r.CriterionText ?? "", r.CalculationText ?? "", r.Applicability.ToString(), Head(r), Loc(r),
        };
        AddSheet(wb, sheets, id++, "요약 검토서", Title(p, "관련 주요 법규 검토서(요약)"), head, widths,
            rows.Where(r => r.Item.InSummary).OrderBy(r => r.Item.Order ?? int.MaxValue).Select(SumRow));
        AddSheet(wb, sheets, id++, "인증 의무", Title(p, "각종 인증 의무 대상 여부"), head, widths,
            rows.Where(r => r.Item.Section == CertSection).OrderBy(r => r.Item.Order ?? int.MaxValue).Select(SumRow));

        var detailHead = new[] { "구분", "항목", "법령 조문", "내용(현행 원문)", "판정", "판정 사유" };
        var detailWidths = new double[] { 22, 26, 30, 80, 10, 40 };
        IEnumerable<object[]> DetailRows(IEnumerable<ReviewRow> rs) => rs.SelectMany(r =>
        {
            var cs = r.Citations.Count > 0 ? r.Citations : new List<CitedArticle> { new("", "", "", "", "") };
            return cs.Select((c, i) => new object[]
            {
                i == 0 ? r.Item.Section : "", i == 0 ? r.Item.Title : "",
                c.LawName.Length > 0 ? $"{c.LawName} {Art(c.ArticleNo)}{(c.Title.Length > 0 ? $"({c.Title})" : "")}" : "",
                c.LawName.Length > 0 ? c.DisplayBody : "", i == 0 ? r.Applicability.ToString() : "", i == 0 ? Head(r) : "",
            });
        });
        AddSheet(wb, sheets, id++, "해당 지번 주요 법규", Title(p, "해당 지번 관련 주요 법규"), detailHead, detailWidths,
            DetailRows(rows.Where(r => r.Item.Section is SiteSection or DistrictSection)));
        var details = rows.Where(r => r.Item.Section is not (SummarySection or CertSection or SiteSection or DistrictSection) && !r.Item.InSummary).ToList();
        if (details.Count > 0)
            AddSheet(wb, sheets, id++, "장별 상세검토", Title(p, "장별 상세검토"), detailHead, detailWidths, DetailRows(details));

        AddSheet(wb, sheets, id++, "검토법규", Title(p, "검토 법규"), new[] { "법령", "시행일" }, new double[] { 60, 14 },
            result.ReviewedLaws.OrderBy(k => k.Key, StringComparer.Ordinal)
                .Select(k => new object[] { k.Key, k.Value.Length == 8 ? $"{k.Value[..4]}.{k.Value[4..6]}.{k.Value[6..]}" : k.Value }));
        wb.Workbook.Save();
    }

    private static string Title(LawReview.Core.Models.ProjectInput p, string what) =>
        $"{what} — {(p.ProjectName.Length > 0 ? p.ProjectName + " · " : "")}{p.SiteAddress} · {p.Mode} · {DateTime.Now:yyyy-MM-dd}";

    private static string Art(string no) =>
        string.IsNullOrEmpty(no) || no == "-" ? "" : no.Contains('의') ? $"제{no.Replace("의", "조의")}" : $"제{no}조";

    private static void AddSheet(WorkbookPart wb, Sheets sheets, uint id, string name, string title, string[] head, double[] widths,
        IEnumerable<object[]> data)
    {
        var ws = wb.AddNewPart<WorksheetPart>();
        var sheetData = new SheetData();
        var cols = new Columns(widths.Select((w, i) => new Column { Min = (uint)(i + 1), Max = (uint)(i + 1), Width = w, CustomWidth = true }));
        uint r = 1;
        sheetData.Append(Row(r++, new object[] { title }, 3));
        sheetData.Append(Row(r++, head, 1));
        foreach (var row in data) sheetData.Append(Row(r++, row, 2));
        ws.Worksheet = new Worksheet(cols, sheetData);
        // 머리 두 줄 고정(틀 고정) — 아래로 내려도 열 이름이 보인다. (Pane.VerticalSplit = ySplit, 시트 보기는 열 정의보다 앞)
        ws.Worksheet.InsertBefore(new SheetViews(new SheetView(new Pane
        {
            VerticalSplit = 2D, TopLeftCell = "A3", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen,
        }) { WorkbookViewId = 0 }), cols);
        sheets.Append(new Sheet { Id = wb.GetIdOfPart(ws), SheetId = id, Name = name });
    }

    private static Row Row(uint index, object[] values, uint style)
    {
        var row = new Row { RowIndex = index };
        for (var i = 0; i < values.Length; i++)
        {
            var text = values[i]?.ToString() ?? "";
            row.Append(new Cell
            {
                CellReference = $"{Col(i)}{index}", DataType = CellValues.InlineString, StyleIndex = style,
                InlineString = new InlineString(new Text(text) { Space = SpaceProcessingModeValues.Preserve }),
            });
        }
        return row;
    }

    private static string Col(int i) => i < 26 ? ((char)('A' + i)).ToString() : $"{(char)('A' + i / 26 - 1)}{(char)('A' + i % 26)}";

    /// <summary>0 기본 · 1 머리(굵게·회색·테두리·줄바꿈) · 2 본문(테두리·줄바꿈·위 정렬) · 3 제목(굵게).</summary>
    private static Stylesheet Styles() => new(
        new Fonts(
            new Font(new FontSize { Val = 10 }, new FontName { Val = "맑은 고딕" }),
            new Font(new Bold(), new FontSize { Val = 10 }, new FontName { Val = "맑은 고딕" }),
            new Font(new Bold(), new FontSize { Val = 12 }, new FontName { Val = "맑은 고딕" })),
        new Fills(
            new Fill(new PatternFill { PatternType = PatternValues.None }),
            new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
            new Fill(new PatternFill(new ForegroundColor { Rgb = "FFE9EDF2" }) { PatternType = PatternValues.Solid })),
        new Borders(
            new Border(),
            new Border(
                new LeftBorder(new Color { Rgb = "FFB8C0CC" }) { Style = BorderStyleValues.Thin },
                new RightBorder(new Color { Rgb = "FFB8C0CC" }) { Style = BorderStyleValues.Thin },
                new TopBorder(new Color { Rgb = "FFB8C0CC" }) { Style = BorderStyleValues.Thin },
                new BottomBorder(new Color { Rgb = "FFB8C0CC" }) { Style = BorderStyleValues.Thin },
                new DiagonalBorder())),
        new CellFormats(
            new CellFormat(),
            new CellFormat(new Alignment { WrapText = true, Vertical = VerticalAlignmentValues.Center, Horizontal = HorizontalAlignmentValues.Center })
                { FontId = 1, FillId = 2, BorderId = 1, ApplyFont = true, ApplyFill = true, ApplyBorder = true, ApplyAlignment = true },
            new CellFormat(new Alignment { WrapText = true, Vertical = VerticalAlignmentValues.Top })
                { FontId = 0, BorderId = 1, ApplyBorder = true, ApplyAlignment = true },
            new CellFormat { FontId = 2, ApplyFont = true }));
}
