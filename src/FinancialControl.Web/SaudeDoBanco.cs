using FinancialControl.Infrastructure;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FinancialControl.Web;

/// <summary>Rota /health: a API está de pé e consegue falar com o banco. Não expõe detalhes.</summary>
public sealed class SaudeDoBanco(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context,
        CancellationToken cancellationToken = default) =>
        await db.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy();
}
