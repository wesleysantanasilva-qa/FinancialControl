using System.Security.Claims;
using System.Text.Json.Serialization;
using FinancialControl.Application.Categorias;
using FinancialControl.Application.Despesas;
using FinancialControl.Application.Receitas;
using FinancialControl.Application.Saldos;
using FinancialControl.Infrastructure;
using FinancialControl.Infrastructure.Categorias;
using FinancialControl.Infrastructure.Despesas;
using FinancialControl.Infrastructure.Receitas;
using FinancialControl.Web;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddAuthorization();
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
// Relógio próprio das despesas e do saldo (testes trocam por um fixo sem afetar o Identity).
builder.Services.AddSingleton(new RelogioDoUsuario(TimeProvider.System));
builder.Services
    .AddIdentityApiEndpoints<IdentityUser>(o => o.User.RequireUniqueEmail = true)
    .AddEntityFrameworkStores<AppDbContext>();

var app = builder.Build();

app.MapGroup("/auth").MapIdentityApi<IdentityUser>();
app.MapPost("/auth/logout", async (SignInManager<IdentityUser> signIn) =>
{
    await signIn.SignOutAsync();
    return Results.NoContent();
});
app.MapGet("/me", (ClaimsPrincipal user) => new { email = user.Identity!.Name })
   .RequireAuthorization();
app.MapCategorias();
app.MapReceitas();
app.MapDespesas();
app.MapSaldo();

app.Run();