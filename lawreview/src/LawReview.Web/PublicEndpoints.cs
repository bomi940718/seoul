using System.Text.Json;
using LawReview.Core;
using LawReview.Core.Entry;
using LawReview.Core.LandUse;
using LawReview.Core.Review;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace LawReview.Web;

/// <summary>
/// 공개 입구(중개사 /agent · 건축주 /owner)가 부르는 API.
/// 키·설정·파일 API는 여기 없다 — 공개 모드 서버에는 이것과 /api/ping만 열린다(<see cref="ApiEndpoints.Map"/>).
/// 키는 서버의 설정에만 있고 응답으로 나가지 않는다.
/// </summary>
public static class PublicEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/public/check", (PublicCheckDto dto) => CheckAsync(dto));
        UseEndpoints.Map(app);
    }

    private static async Task<IResult> CheckAsync(PublicCheckDto dto)
    {
        var s = AppSettings.Load();
        if (s.VworldApiKey.Length == 0 || s.MolegApiKey.Length == 0)
            return Fail("서버 설정이 아직 끝나지 않았습니다. 건축사에게 문의하세요.");

        // 중개사 입구는 용도변경만 한다.
        var work = EntryCards.ParseWork(dto.Entry == "agent" ? "용도변경" : dto.Work);
        if (work is null) return Fail("공사 종류(신축 · 증축 · 용도변경)를 고르세요.");
        if (string.IsNullOrWhiteSpace(dto.Address)) return Fail("주소를 넣으세요(지번·도로명 모두 됩니다).");

        try
        {
            var index = await new VworldClient(ApiEndpoints.Http, s.VworldApiKey, s.VworldDomain)
                .GetLandUseIndexAsync(dto.Address.Trim());
            if (index is null) return Fail("주소를 찾지 못했습니다. 표기를 확인하세요.");

            var use = (dto.Use ?? "").Trim();
            var area = dto.Area is > 0 ? dto.Area : null;
            var registerTask = ApiEndpoints.ResolveRegisterAsync(s, index.Pnu);
            var rulesTask = ApiEndpoints.ResolveZoneUseAsync(s, index.Province, index.City, index.Zones);
            var limitsTask = work == EntryWork.용도변경
                ? Task.FromResult(new ZoningLimitLookup())
                : ApiEndpoints.ResolveZoningLimitsAsync(s, index.Province, index.City, index.Zones);

            // 용도 분류(별표 1) — 주차 설치기준은 분류한 호 이름으로 찾으므로 먼저 정한다. 대장의 같은 업종 칸은 대장이 온 뒤 붙인다.
            var catalog = await UseEndpoints.CatalogAsync(s);
            UseDecision? Classify(IReadOnlyList<UseFloor>? elsewhere) =>
                catalog is null || (use.Length == 0 && dto.UseId is null) ? null
                : catalog.Find(dto.UseId) is { } chosen ? catalog.Decide(chosen, area, use.Length > 0 ? use : null, elsewhere)
                : catalog.Resolve(use, area, elsewhere);
            var first = Classify(null);
            var parkingUse = first?.Result?.ClassName ?? use;
            var parkingTask = ApiEndpoints.ResolveParkingStandardAsync(s, index.Province, index.City, parkingUse);
            await Task.WhenAll(registerTask, rulesTask, limitsTask, parkingTask);

            var (register, registerError) = registerTask.Result;
            var unit = EntryCards.UnitFloors(register, dto.Dong, dto.Floor);
            var classification = Classify(SameUseElsewhere(register, unit, use));
            var parking = parkingTask.Result;
            // 단란주점처럼 모두 합산해 호가 바뀌었으면(비고 제2호가목) 그 호로 설치기준을 다시 찾는다.
            if (classification?.Result?.ClassName is { } cls && cls != parkingUse)
                parking = await ApiEndpoints.ResolveParkingStandardAsync(s, index.Province, index.City, cls);

            var facts = new EntryFacts(work.Value, use, area, index.Area, index.Zones,
                rulesTask.Result, limitsTask.Result, register, parking, classification);

            return Results.Ok(new
            {
                ok = true,
                work = work.Value.ToString(),
                site = new
                {
                    address = index.RefinedAddress,
                    fromRoadAddress = index.FromRoadAddress,
                    zones = index.Zones,
                    area = index.Area,
                    category = index.Category,
                },
                building = register is null ? null : new
                {
                    exists = register.HasBuildings,
                    mainUse = register.Buildings.FirstOrDefault(b => !b.IsAnnex)?.MainUse ?? "",
                    buildingArea = register.TotalBuildingArea,
                    grossFloorArea = register.TotalGrossFloorArea,
                    approvalDate = register.Buildings.FirstOrDefault(b => !b.IsAnnex)?.ApprovalDate ?? "",
                },
                registerError,
                unit = unit.Select(f => new { f.DongName, f.Label, f.Use, f.Area }),
                classification = classification is null ? null : UseEndpoints.DecisionDto(classification),
                cards = EntryCards.Build(facts),
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
        {
            return Fail("조회 중 문제가 생겼습니다. 잠시 뒤 다시 해 보세요.");
        }
    }

    private static IResult Fail(string message) => Results.Ok(new { ok = false, message });

    /// <summary>
    /// 대장의 다른 칸 중 같은 업종(층별 용도에 그 낱말이 든 것) — 합산하면 용도가 바뀌는지 알리는 데 쓴다(비고 제2호).
    /// 이번에 바꾸는 칸(동·층)은 뺀다.
    /// </summary>
    internal static IReadOnlyList<UseFloor> SameUseElsewhere(BuildingRegister? reg, IReadOnlyList<RegisterFloor> unit, string use)
    {
        var key = UseCatalog.Squash(use);
        if (reg is null || key.Length < 2) return Array.Empty<UseFloor>();
        return reg.Buildings.SelectMany(b => b.Floors)
            .Where(f => !unit.Contains(f) && f.Area is > 0 && UseCatalog.Squash(f.Use).Contains(key))
            .Select(f => new UseFloor($"{f.DongName} {f.Label}".Trim(), f.Use, f.Area))
            .ToList();
    }
}

/// <summary>
/// 공개 입구 요청. Entry = agent(중개사) | owner(건축주). 동·층·호는 용도변경에서 대장의 해당 칸을 찾는 데 쓴다.
/// UseId는 용도 목록에서 고른 목("3-나"). 없으면 Use(낱말)로 원문에서 찾는다.
/// </summary>
public sealed record PublicCheckDto(string? Entry, string? Work, string? Address, string? Dong, string? Floor, string? Ho,
    string? Use, double? Area, string? UseId = null);
