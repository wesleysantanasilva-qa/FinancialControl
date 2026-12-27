using FinancialControl.Application.Cartoes;
using FinancialControl.Application.Compras;
using FinancialControl.Application.Despesas;
using FinancialControl.Application.Faturas;
using FinancialControl.Application.Receitas;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Application.Saldos;

public class SaldoService(IReceitaRepositorio receitas, IDespesaRepositorio despesas, ICompraRepositorio compras,
    IPagamentoFaturaRepositorio pagamentosDeFatura, ICartaoRepositorio cartoes, CalculoDeFaturas calculo)
{
    /// <summary>
    /// Saldo do mês do usuário. <paramref name="hoje"/> é a data local do usuário,
    /// usada para separar despesas pendentes de atrasadas. As faturas entram pelo valor líquido (com os créditos de
    /// estorno abatidos), pela mesma montagem da lista de faturas.
    /// </summary>
    public async Task<SaldoDoMes> CalcularAsync(string usuarioId, MesDeReferencia mes, DateOnly hoje,
        CancellationToken ct = default)
    {
        var doMes = await receitas.ListarAsync(usuarioId, mes.Ano, mes.Mes, ct);
        var vencendo = await despesas.ListarAsync(usuarioId, mes.Ano, mes.Mes, ct);
        var nasFaturas = await compras.ListarAsync(usuarioId, mes, cartaoId: null, ct);
        var faturasPagas = await pagamentosDeFatura.ListarDoMesAsync(usuarioId, mes, ct);
        var doUsuario = await cartoes.ListarAsync(usuarioId, somenteAtivos: false, ct);
        var faturas = await calculo.DoMesAsync(usuarioId, mes, doUsuario, nasFaturas, faturasPagas, ct);
        return SaldoDoMes.Calcular(usuarioId, mes, doMes, vencendo, nasFaturas, hoje, faturasPagas, faturas);
    }
}
