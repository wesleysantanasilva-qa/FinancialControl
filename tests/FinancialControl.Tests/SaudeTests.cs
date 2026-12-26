using System.Net;
using FinancialControl.Infrastructure;
using FinancialControl.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FinancialControl.Tests;

/// <summary>Rota /health, usada pelo script dev-iniciar.ps1 para saber se a API subiu.</summary>
public class SaudeTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Saude_sem_login_com_banco_no_ar_retorna_200_Healthy()
    {
        var resposta = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal("Healthy", await resposta.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Saude_com_banco_inacessivel_fica_Unhealthy()
    {
        // Porta 1 no localhost: conexão recusada na hora, sem banco nenhum.
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=3").Options;
        await using var db = new AppDbContext(options);

        var resultado = await new SaudeDoBanco(db).CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, resultado.Status);
    }
}
