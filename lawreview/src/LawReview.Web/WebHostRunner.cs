using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Rewrite;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace LawReview.Web;

/// <summary>
/// 화면을 제공하는 로컬 웹 호스트.
///
/// 이 구조를 쓰는 이유: WebView2 런타임이 없는 PC에서도 **같은 주소를 기본 브라우저로 열면**
/// 그대로 동작한다. 화면 코드가 갈라지지 않는다.
/// 바인딩은 127.0.0.1 고정이라 외부에서 접근할 수 없고, 인터넷 없이도 동작한다.
/// </summary>
public static class WebHostRunner
{
    /// <summary>
    /// 로컬 포트에서 호스트를 띄우고 접속 주소를 돌려준다.
    /// fixedPort를 주지 않으면 비어 있는 포트를 골라 쓴다(앱 실행 시 기본).
    /// </summary>
    /// <param name="wwwrootPath">
    /// 개발용. 화면 파일을 이 폴더에서 읽는다(지정하지 않으면 어셈블리에 내장된 사본).
    /// 배포된 exe는 내장 사본을 쓰므로 <b>화면을 고쳐도 다시 빌드하기 전에는 반영되지 않는다</b> —
    /// 개발 중에 그 함정을 피하려고 있는 통로다 (LawReview.Cli --web).
    /// </param>
    /// <param name="publicMode">
    /// 공개 모드 — 중개사·건축주 입구만 연다. 건축사 화면 파일과 건축사 전용 API(설정·키·저장·파일)는 아예 제공하지 않는다.
    /// 공개 서버(7단계)에서 이 모드로 띄운다. 건축사 exe는 기본(false)으로 세 입구를 모두 연다.
    /// </param>
    public static async Task<(WebApplication App, string Url)> StartAsync(
        CancellationToken ct = default, int? fixedPort = null, string? wwwrootPath = null, bool publicMode = false, int? preferredPort = null)
    {
        // preferredPort: 비어 있으면 그 포트, 쓰이고 있으면 아무 빈 포트(exe — 11-29: 카카오 지도는 등록한 주소·포트에서만 열려서 되도록 같은 포트를 쓴다).
        var port = fixedPort ?? (preferredPort is int want && IsFree(want) ? want : FindFreePort());
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");

        var app = builder.Build();

        // 입구 주소: /(첫 화면 — 세 입구 고르기) · /owner 또는 /personal(개인) · /agent(중개사) · /architect(건축사).
        // 같은 서버·같은 저장소다. 개인·중개사는 따로 배포한다(11-29 사용자) — QR은 입구 주소로 바로 보낸다.
        app.UseRewriter(new RewriteOptions()
            .AddRewrite(@"^personal/?$", "owner.html", skipRemainingRules: true)
            .AddRewrite(@"^(owner|agent|architect)/?$", "$1.html", skipRemainingRules: true));
        if (publicMode)
            app.Use(async (ctx, next) =>
            {
                if (ArchitectOnlyFiles.Contains(ctx.Request.Path.Value ?? "")) { ctx.Response.StatusCode = 404; return; }
                await next();
            });

        // wwwroot는 기본적으로 어셈블리 내장 리소스에서 제공한다(단일 exe 배포 대응).
        IFileProvider files = wwwrootPath is { Length: > 0 } dir && Directory.Exists(dir)
            ? new PhysicalFileProvider(Path.GetFullPath(dir))
            : new ManifestEmbeddedFileProvider(Assembly.GetExecutingAssembly(), "wwwroot");

        // 관리자 화면 조각 덜어내기(7단계) — 공개 모드이거나 사용자판이면 건축주·중개사 화면의 관리자 묶음(admin:start~end)을
        // 지우고 보내고, admin-history.js는 빈 스크립트로 준다. 관리자판의 건축사 서버에서만 그대로 나간다.
        if (publicMode || !LawReview.Core.Edition.IsAdmin)
            app.Use(async (ctx, next) =>
            {
                var path = ctx.Request.Path.Value ?? "";
                if (path.Equals("/admin-history.js", StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Response.ContentType = "text/javascript; charset=utf-8";
                    ctx.Response.Headers.CacheControl = "no-cache";
                    await ctx.Response.WriteAsync("// 관리자 전용 기능은 이 화면에 없습니다.\n");
                    return;
                }
                if (AdminStripped.Contains(path) && files.GetFileInfo(path.TrimStart('/')) is { Exists: true } fi)
                {
                    using var reader = new StreamReader(fi.CreateReadStream());
                    var text = StripAdmin(await reader.ReadToEndAsync());
                    ctx.Response.ContentType = path.EndsWith(".css", StringComparison.OrdinalIgnoreCase)
                        ? "text/css; charset=utf-8" : "text/html; charset=utf-8";
                    ctx.Response.Headers.CacheControl = "no-cache";
                    await ctx.Response.WriteAsync(text);
                    return;
                }
                await next();
            });
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        // 화면 파일은 쓸 때마다 서버에 바뀌었는지 묻게 한다(no-cache = 저장은 하되 다시 확인) — 고친 화면이 휴대폰 캐시에
        // 남아 옛 모양이 보이는 일을 막는다(7단계 — 실측: 고친 entry.css가 브라우저 캐시 때문에 안 보였다). 안 바뀌었으면 304라 가볍다.
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,
            OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache",
        });

        ApiEndpoints.Map(app, publicMode);

        await app.StartAsync(ct);
        return (app, $"http://127.0.0.1:{port}");
    }

    /// <summary>공개 모드에서 내주지 않는 건축사 화면 파일.</summary>
    private static readonly HashSet<string> ArchitectOnlyFiles = new(StringComparer.OrdinalIgnoreCase)
        { "/architect.html", "/app.js", "/app.css" };

    /// <summary>관리자 묶음을 덜어내고 보내는 화면 파일(공개 모드·사용자판).</summary>
    private static readonly HashSet<string> AdminStripped = new(StringComparer.OrdinalIgnoreCase)
        { "/owner.html", "/agent.html", "/entry.css", "/architect.html" };

    private static readonly System.Text.RegularExpressions.Regex AdminBlock = new(
        @"[ \t]*<!-- admin:start[\s\S]*?<!-- admin:end -->[ \t]*\r?\n?|/\* admin:start[\s\S]*?/\* admin:end \*/\r?\n?",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>화면 파일에서 관리자 묶음(&lt;!-- admin:start … admin:end --&gt;, /* admin:start … admin:end */)을 지운다.</summary>
    public static string StripAdmin(string text) => AdminBlock.Replace(text, "");

    private static bool IsFree(int port)
    {
        try
        {
            using var probe = new TcpListener(IPAddress.Loopback, port);
            probe.Start();
            probe.Stop();
            return true;
        }
        catch (SocketException) { return false; }
    }

    private static int FindFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
