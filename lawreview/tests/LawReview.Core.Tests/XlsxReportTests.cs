using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using LawReview.Core.Models;
using LawReview.Core.Report;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>Excel 출력(6-D) — 시트·머리·값이 검토 결과 그대로인지.</summary>
public class XlsxReportTests
{
    [Fact]
    public void 시트별로_결과를_싣는다()
    {
        var result = new ReviewResult { Project = new ProjectInput { ProjectName = "시험", SiteAddress = "서울특별시 마포구 동교동 147-1" } };
        result.Rows.Add(new ReviewRow
        {
            Item = new ChecklistItem { Id = "sunlight_height", Title = "건축물의 높이 (일조 등의 확보)", Section = "요약", InSummary = true, Order = 3 },
            Applicability = Applicability.해당없음,
            Reason = "준주거지역 — 전용·일반주거지역 아님\n근거 원문: 「전용주거지역과 일반주거지역 안에서」",
            CriterionText = "전용주거지역과 일반주거지역 안에서 건축하는 건축물",
            Citations = { new CitedArticle("건축법", "61", "일조 등의 확보를 위한 건축물의 높이 제한",
                "제61조(일조 등) ① 전용주거지역과 일반주거지역 안에서 건축하는 건축물의 높이는 …", "20261112") },
        });
        result.Rows.Add(new ReviewRow
        {
            Item = new ChecklistItem { Id = "zone:과밀억제권역", Title = "과밀억제권역", Section = "해당 지번 관련 주요 법규" },
            Applicability = Applicability.적용, Reason = "토지이용계획: 과밀억제권역",
            Citations = { new CitedArticle("수도권정비계획법", "7", "과밀억제권역의 행위 제한", "제7조(과밀억제권역의 행위 제한) ① 관계 행정기관의 장은 …", "20260602") },
        });
        result.ReviewedLaws["건축법"] = "20261112";

        var path = Path.Combine(Path.GetTempPath(), $"lawreview-xlsx-{Guid.NewGuid():N}.xlsx");
        try
        {
            new XlsxReportBuilder().Build(result, path);
            using var doc = SpreadsheetDocument.Open(path, false);
            var wb = doc.WorkbookPart!;
            var names = wb.Workbook.Sheets!.Elements<Sheet>().Select(s => s.Name!.Value).ToList();
            Assert.Equal(new[] { "요약 검토서", "인증 의무", "해당 지번 주요 법규", "검토법규" }, names);

            string[][] Cells(string sheet)
            {
                var id = wb.Workbook.Sheets!.Elements<Sheet>().First(s => s.Name == sheet).Id!.Value!;
                var ws = (WorksheetPart)wb.GetPartById(id);
                return ws.Worksheet.Descendants<Row>().Select(r => r.Elements<Cell>().Select(c => c.InnerText).ToArray()).ToArray();
            }
            var sum = Cells("요약 검토서");
            Assert.StartsWith("관련 주요 법규 검토서(요약)", sum[0][0]);
            Assert.Equal("법규명 및 조항", sum[1][0]);
            Assert.Equal("건축물의 높이 (일조 등의 확보)", sum[2][0]);
            Assert.Equal("해당없음", sum[2][4]);
            Assert.Equal("준주거지역 — 전용·일반주거지역 아님", sum[2][5]);
            Assert.StartsWith("건축법 제61조제1항 — 「전용주거지역과", sum[2][6]);
            var site = Cells("해당 지번 주요 법규");
            Assert.Contains(site, r => r.Length > 2 && r[1] == "과밀억제권역" && r[2].StartsWith("수도권정비계획법 제7조"));
        }
        finally { File.Delete(path); }
    }
}
