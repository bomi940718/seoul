using LawReview.Core.LawApi;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 별표 상자 표를 칸 단위로 읽는다 — 자료는 2026-11-23 법제처 현행 원문(편의증진법 시행령 별표 2,
/// 도시교통정비 촉진법 시행령 별표 1) 그대로다. 둔곡 공장 검토에서 표가 통째로 빠져 "확인필요"가 났던 두 항목이다.
/// </summary>
public class AnnexTableTests
{
    private static string Fixture(string name) => File.ReadAllText(ChecklistTests.FindRepoFile(
        Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", name)));

    [Fact]
    public void 편의시설_행렬표에서_공장_행을_머리글과_짝지어_옮긴다()
    {
        var text = AnnexTable.DescribeRowsForUse(Fixture("bf_decree_annex2.txt"), "공장");
        // 원문 행: ┃공   장 │의무│의무│의무│의무│권장│권장│의무│의무│권장│권장│권장│ │ │권장│ │ │권장│ │권장┃
        Assert.Contains("[공 장]", text);
        Assert.Contains("매개시설 주출입구접근로: 의무", text);
        Assert.Contains("매개시설 장애인전용주차구역: 의무", text);
        Assert.Contains("내부시설 출입구(문): 의무", text);
        Assert.Contains("내부시설 복도: 권장", text);
        Assert.Contains("위생시설 화장실 대변기: 의무", text);
        Assert.Contains("위생시설 화장실 세면대: 권장", text);
        Assert.Contains("안내시설 점자블록: 빈칸", text);
        Assert.Contains("그 밖의 시설 임산부등을위한휴게시설: 권장", text);
    }

    [Fact]
    public void 위아래로_이어진_분류_칸은_다음_행에도_붙는다()
    {
        // "제1종 근린생활시설" 칸은 구분선 없이 여러 행에 걸친다 — 각 행 이름에 분류가 함께 있어야 한다.
        var t = AnnexTable.Parse(Fixture("bf_decree_annex2.txt"))
            .First(x => x.Caption.Contains("대상시설별로 설치하여야 하는 편의시설의 종류"));
        var rows = t.Rows.Where(r => r[0].Replace(" ", "").Contains("제1종근린생활시설")).ToList();
        Assert.True(rows.Count >= 5);
        Assert.Contains(rows, r => r[1].Contains("대피소"));
        Assert.Contains(rows, r => r[1].Contains("공중화장실"));
    }

    [Fact]
    public void 교통영향평가_규모표에서_공장_행과_비고를_함께_싣는다()
    {
        var text = AnnexText.ExcerptForUse(Fixture("traffic_decree_annex1.txt"), "공장");
        Assert.Contains("14) 공장", text);
        Assert.Contains("도시교통정비지역(㎡): 건축 연면적 75,000㎡ 이상", text);
        Assert.Contains("교통권역(㎡): 건축 연면적 112,500㎡ 이상", text);
        Assert.Contains("산업단지개발", text);                    // 비고 5호 다목(공장 특례)도 함께
        Assert.DoesNotContain("철도의 건설", text);               // 행 이름에 공장이 있는 표가 있으면 다른 행은 싣지 않는다
    }

    [Fact]
    public void 표가_없거나_용도가_없으면_빈_문자열()
    {
        Assert.Equal("", AnnexTable.DescribeRowsForUse("표 없는 본문", "공장"));
        Assert.Equal("", AnnexTable.DescribeRowsForUse(Fixture("traffic_decree_annex1.txt"), "없는용도이름"));
    }

    [Fact]
    public void 대상을_정한_조문이_체크리스트_근거에_있다()
    {
        // 2026-11-22 둔곡 검토에서 "대상을 정한 조문이 근거에 없다"로 확인필요가 났던 항목들.
        var list = ChecklistLoader.Load(ChecklistTests.FindRepoFile(Path.Combine("src", "LawReview.Core", "checklists", "standard.json")));
        bool Has(string id, string law, string? article = null, string? annex = null) =>
            list.Single(i => i.Id == id).Basis.Any(b => b.LawName == law
                && (article is null || b.Article == article) && (annex is null || b.Annex == annex));

        Assert.True(Has("smoke_vent", "건축법 시행령", "51"));                 // 배연설비 대상(제2항)
        Assert.True(Has("firefighter_window", "건축법 시행령", "51"));         // 소방관 진입창 대상(제4항)
        Assert.True(Has("evacuation_elevator", "건축법", "64"));               // 피난용승강기 대상(제3항)
        Assert.True(Has("bf_cert", "장애인ㆍ노인ㆍ임산부 등의 편의증진 보장에 관한 법률 시행령", "5의2", "별표 2의2"));
        Assert.True(Has("bf_cert", "장애인ㆍ노인ㆍ임산부 등의 편의증진 보장에 관한 법률 시행령", annex: "별표 2의3"));
        Assert.True(Has("accessibility_standards", "장애인ㆍ노인ㆍ임산부 등의 편의증진 보장에 관한 법률 시행령", "3", "별표 1"));
    }
}
