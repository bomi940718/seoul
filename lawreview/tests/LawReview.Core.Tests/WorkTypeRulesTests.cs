using System.Text.RegularExpressions;
using LawReview.Core.LawApi;
using LawReview.Core.Models;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 업무 유형 9종(6단계 6-A) — 건축법 제2조·제14조·제23조·제52조의2, 시행령 제2조·제3조의2·제11조·제18조·제61조의2 현행 원문(2026-11-27 받음).
/// </summary>
public class WorkTypeRulesTests
{
    private static LawText Law(string file)
    {
        var text = File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", file)))
            .TrimStart('﻿').Replace("\r", "");
        var name = Regex.Match(text, @"^## (.+?) \(시행").Groups[1].Value;
        var arts = text.Split("\n### ").Skip(1).Select(part =>
        {
            var m = Regex.Match(part, @"^제(?<no>\d+(?:의\d+)?)조\((?<t>[^)]*)\)");
            return new Article(m.Groups["no"].Value, m.Groups["t"].Value, part[(part.IndexOf('\n') + 1)..].Trim());
        }).ToList();
        return new LawText(name, "20261112", arts);
    }

    private static readonly LawText Act = Law("worktype_act.txt");
    private static readonly LawText Decree = Law("worktype_decree.txt");

    private static ProjectInput P(ProjectMode mode, double before, double after, string scaleBefore = "지상 2층", int floorsAfter = 2,
        params string[] zones) => new()
    {
        Mode = mode, UseZones = zones.ToList(), ExistingScale = scaleBefore, PlannedFloorsAbove = floorsAfter, PrimaryUse = "제2종 근린생활시설",
        Buildings = { new BuildingArea { Floors = { new FloorArea { FloorLabel = "전체", Use = "제2종 근린생활시설",
            ExclusiveArea = after, ExistingExclusiveArea = before } } } },
    };

    [Fact]
    public void 정의는_원문_호_그대로()
    {
        var v = WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.개축, 300, 300));
        Assert.Contains(v.Definition, d => d.Where == "건축법 제2조제1항제8호" && d.Text.Contains("신축ㆍ증축ㆍ개축ㆍ재축"));
        Assert.Contains(v.Definition, d => d.Where == "건축법 시행령 제2조제3호" && d.Text.Contains("종전과 같은 규모의 범위"));
        var re = WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.재축, 0, 300));
        Assert.Contains(re.Definition, d => d.Where == "건축법 시행령 제2조제4호" && d.Text.Contains("\n가."));   // 요건 목까지
        var big = WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.대수선, 300, 300));
        Assert.Contains(big.Definition, d => d.Where == "건축법 시행령 제3조의2" && d.Text.Contains("기둥을 증설 또는 해체"));
        var inner = WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.실내건축, 300, 300));
        Assert.Contains(inner.Definition, d => d.Where.StartsWith("건축법 제52조의2"));
        Assert.Contains(inner.Notes, n => n.Where.Contains("제61조의2") && n.Text.Contains("다중이용 건축물"));
    }

    [Fact]
    public void 증축_85제곱미터_이내는_신고_넘으면_허가()
    {
        var small = WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.증축, 300, 360));
        Assert.Equal("신고", small.Procedure.Result);
        Assert.Equal("건축법 제14조제1항제1호", small.Procedure.Where);
        Assert.Contains("85", small.Procedure.Why);
        Assert.Equal("설계 의무 없음", small.Design.Result);                 // 60㎡ < 85㎡ (제23조① 단서 제1호 — "미만")
        var large = WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.증축, 300, 400));
        Assert.Equal("허가", large.Procedure.Result);
        Assert.Equal("건축사 설계", large.Design.Result);
    }

    [Fact]
    public void 삼층_이상이면_연면적_10분의_1까지()
    {
        // 5층 600㎡ → 80㎡ 증축: 85㎡ 이내지만 연면적의 10분의 1(60·68㎡)을 넘는다 → 허가
        var v = WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.증축, 600, 680, "지상 5층", 5));
        Assert.Equal("허가", v.Procedure.Result);
        Assert.Contains("10분의 1", v.Procedure.Why);
        // 50㎡ 증축은 두 값 모두 이내 → 신고
        Assert.Equal("신고", WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.증축, 600, 650, "지상 5층", 5)).Procedure.Result);
    }

    [Fact]
    public void 개축은_다시_짓는_부분_면적을_몰라_조건부()
    {
        var v = WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.개축, 300, 300));
        Assert.Equal("조건부", v.Procedure.Result);
        Assert.Contains("85", v.Procedure.Why);
        Assert.Equal("조건부", v.Design.Result);
        // 공사 뒤 전체가 85㎡ 이내면 부분도 이내 → 신고
        Assert.Equal("신고", WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.개축, 80, 80, "지상 1층", 1)).Procedure.Result);
    }

    [Fact]
    public void 대수선은_200제곱미터_3층으로_가르고_수선만이면_조건부()
    {
        var small = WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.대수선, 150, 150));
        Assert.Equal("신고", small.Procedure.Result);
        Assert.Equal("건축법 제14조제1항제3호", small.Procedure.Where);
        Assert.Equal("설계 의무 없음", small.Design.Result);
        var big = WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.대수선, 600, 600, "지상 5층", 5));
        Assert.Equal("조건부", big.Procedure.Result);
        Assert.Contains("시행령 제11조제2항", big.Procedure.Where);
        Assert.Equal("건축사 설계", big.Design.Result);
    }

    [Fact]
    public void 관리지역_소규모_건축은_신고_지구단위계획구역이면_아님()
    {
        var v = WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.신축, 0, 150, "", 2, "계획관리지역"));
        Assert.Equal("신고", v.Procedure.Result);
        Assert.Equal("건축법 제14조제1항제2호", v.Procedure.Where);
        Assert.Equal("허가", WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.신축, 0, 150, "", 2, "계획관리지역", "지구단위계획구역")).Procedure.Result);
        Assert.Equal("허가", WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.신축, 0, 150, "", 2, "계획관리지역", "방재지구")).Procedure.Result);
        // 연면적 100㎡ 이하(영 제11조③1호)는 지역과 관계없이 신고
        Assert.Equal("신고", WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.신축, 0, 90, "", 1, "준주거지역")).Procedure.Result);
    }

    [Fact]
    public void 실내건축과_용도변경은_허가_신고_행위가_아니다()
    {
        Assert.Equal("해당 없음", WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.실내건축, 300, 300)).Procedure.Result);
        Assert.Equal("해당 없음", WorkTypeRules.Evaluate(Act, Decree, P(ProjectMode.용도변경, 300, 300)).Procedure.Result);
    }

    [Fact]
    public void 원문_대상_행위로_거른다()
    {
        // 신·재생에너지: "신축ㆍ증축 또는 개축" — 대수선·이전은 대상 행위가 아니고, 개축은 대상이다
        var acts = ReviewEngine.ActionWordsIn(new[] { "신축ㆍ증축 또는 개축하는 부분의 연면적이 1천제곱미터 이상인 건축물" });
        Assert.Equal(new[] { "신축", "증축", "개축" }, acts.Select(a => a.Word));
        var v = new ScreenValues(MinArea: 1000) { Actions = acts.Select(a => a.Word).ToList(), ActionPhrase = acts[0].Phrase };
        var s = new ItemScreen { NewWorkOnly = true, AreaBasis = "work" };
        var repair = ReviewEngine.ScreenOut(s, P(ProjectMode.대수선, 2000, 2000), v);
        Assert.NotNull(repair);
        Assert.Contains("원문 대상 행위(신축ㆍ증축 또는 개축) 아님", repair!.Value.Reason);
        // 개축 2,000㎡ — 다시 짓는 부분 면적을 몰라 "넘음"은 결론이 아니다(AI·건축사로)
        Assert.Null(ReviewEngine.ScreenOut(s, P(ProjectMode.개축, 2000, 2000), v));
        // 개축 500㎡ — 공사 뒤 전체가 기준 미만이면 부분도 미만 → 해당 없음
        Assert.NotNull(ReviewEngine.ScreenOut(s, P(ProjectMode.개축, 500, 500), v));
        // "그 이전" 같은 낱말 하나는 행위로 세지 않는다
        Assert.Empty(ReviewEngine.ActionWordsIn(new[] { "그 이전에 허가를 받은 건축물" }));
        // BEMS: "신축하거나 별동으로 증축하는" — 묶음 둘
        Assert.Equal("신축 · 증축", ReviewEngine.ActionWordsIn(new[] { "건축물을 신축하거나 별동으로 증축하는 경우" })[0].Phrase);
        // 다른 묶음 안에 든 묶음은 한 번만("신축ㆍ증축" · "증축" → "신축ㆍ증축")
        Assert.Equal("신축ㆍ증축", ReviewEngine.ActionWordsIn(new[] { "신축ㆍ증축하는 건축물", "증축하는 부분" })[0].Phrase);
    }
}
