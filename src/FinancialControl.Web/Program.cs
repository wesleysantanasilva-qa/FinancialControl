using System.Security.Claims;
using System.Text.Json.Serialization;
using FinancialControl.Application.Cartoes;
using FinancialControl.Application.Categorias;
using FinancialControl.Application.Compras;
using FinancialControl.Application.Despesas;
using FinancialControl.Application.Faturas;
using FinancialControl.Application.Planejamento;
using FinancialControl.Application.Receitas;
using FinancialControl.Application.Recorrencias;
using FinancialControl.Application.Saldos;
using FinancialControl.Application.Usuarios;
using FinancialControl.Infrastructure;
using FinancialControl.Infrastructure.Cartoes;
using FinancialControl.Infrastructure.Categorias;
using FinancialControl.Infrastructure.Compras;
using FinancialControl.Infrastructure.Despesas;
using FinancialControl.Infrastructure.Faturas;
using FinancialControl.Infrastructure.Receitas;
using FinancialControl.Infrastructure.Recorrencias;
using FinancialControl.Infrastructure.Usuarios;
using FinancialControl.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

const string RegistroDesativado = "RegistroDesativado";

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddAuthorization(o =>
    // Ninguém atende: sem login dá 401, logado dá 403. Contas só são criadas pelo admin.
    o.AddPolicy(RegistroDesativado, p => p.RequireAssertion(_ => false)));
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddScoped<ICategoriaRepositorio, CategoriaRepositorio>();
builder.Services.AddScoped<IUsoDeCategoria, UsoDeCategoria>();
builder.Services.AddScoped<CategoriaService>();
builder.Services.AddScoped<IReceitaRepositorio, ReceitaRepositorio>();
builder.Services.AddScoped<ReceitaService>();
builder.Services.AddScoped<IDespesaRepositorio, DespesaRepositorio>();
builder.Services.AddScoped<DespesaService>();
builder.Services.AddScoped<SaldoService>();
// Fase 3: trocar SemAportes pela fonte real dos aportes em objetivos.
builder.Services.AddSingleton<IFonteDeAportes, SemAportes>();
builder.Services.AddScoped<PlanejamentoService>();
builder.Services.AddScoped<ICartaoRepositorio, CartaoRepositorio>();
builder.Services.AddScoped<IUsoDeCartao, UsoDeCartao>();
builder.Services.AddScoped<CartaoService>();
builder.Services.AddScoped<ICompraRepositorio, CompraRepositorio>();
builder.Services.AddScoped<CompraService>();
builder.Services.AddScoped<IPagamentoFaturaRepositorio, PagamentoFaturaRepositorio>();
builder.Services.AddScoped<ICreditoEstornoRepositorio, CreditoEstornoRepositorio>();
builder.Services.AddScoped<CalculoDeFaturas>();
builder.Services.AddScoped<FaturaService>();
builder.Services.AddScoped<IRecorrenciaRepositorio, RecorrenciaRepositorio>();
builder.Services.AddScoped<RecorrenciaService>();
builder.Services.AddScoped<IContasDeUsuario, ContasDeUsuario>();
builder.Services.AddScoped<AdminUsuariosService>();
builder.Services.AddHealthChecks().AddCheck<SaudeDoBanco>("banco");
// Relógio próprio das despesas, das compras e do saldo (testes trocam por um fixo sem afetar o Identity).
builder.Services.AddSingleton(new RelogioDoUsuario(TimeProvider.System));
builder.Services
    .AddIdentityApiEndpoints<IdentityUser>(o => o.User.RequireUniqueEmail = true)
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddErrorDescriber<DescritorDeErrosEmPortugues>();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    // Fora de Development o cookie só trafega em HTTPS. Em Development segue a requisição, para o
    // acesso pelo celular na rede local (http://<ip>:5173, via proxy do Vite) conseguir fazer login.
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});

var app = builder.Build();

// "dotnet run -- redefinir-senha-admin": só no banco local de Development; troca a senha e sai, sem subir a API.
if (RedefinirSenhaAdmin.FoiPedido(args))
{
    Environment.ExitCode = await RedefinirSenhaAdmin.ExecutarAsync(app.Services, app.Configuration,
        app.Environment, app.Logger);
    return;
}

await AdminInicial.GarantirAsync(app.Services, app.Configuration, app.Logger);

app.UseAuthentication();
// Conta bloqueada (ou removida) perde a sessão na hora, mesmo com cookie ou token ainda válidos.
app.Use(async (contexto, proximo) =>
{
    if (contexto.User.Identity?.IsAuthenticated == true && contexto.Request.Path != "/auth/logout")
    {
        var id = contexto.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var contas = contexto.RequestServices.GetRequiredService<IContasDeUsuario>();
        if (id is null || !await contas.EstaAtivaAsync(id, contexto.RequestAborted))
        {
            await Results.Problem("Sua conta está bloqueada.", statusCode: StatusCodes.Status401Unauthorized)
                .ExecuteAsync(contexto);
            return;
        }
    }
    await proximo();
});
app.UseAuthorization();

app.MapGroup("/auth").MapIdentityApi<IdentityUser>().Add(endpoint =>
{
    if (endpoint is RouteEndpointBuilder rota && rota.RoutePattern.RawText?.EndsWith("/register") == true)
        rota.Metadata.Add(new AuthorizeAttribute(RegistroDesativado));
});
app.MapPost("/auth/logout", async (SignInManager<IdentityUser> signIn) =>
{
    await signIn.SignOutAsync();
    return Results.NoContent();
});
app.MapGet("/me", async (ClaimsPrincipal user, IContasDeUsuario contas, CancellationToken ct) =>
{
    var conta = await contas.ObterAsync(user.FindFirstValue(ClaimTypes.NameIdentifier)!, ct);
    return Results.Ok(new { email = user.Identity!.Name, papel = conta?.Papel });
}).RequireAuthorization();
app.MapCategorias();
app.MapReceitas();
app.MapDespesas();
app.MapSaldo();
app.MapPlanejamento();
app.MapCartoes();
app.MapCompras();
app.MapFaturas();
app.MapRecorrencias();
app.MapAdminUsuarios();
// Saúde: 200 "Healthy" com a API no ar e o banco acessível; 503 sem banco. Sem login.
app.MapHealthChecks("/health");

app.Run();
