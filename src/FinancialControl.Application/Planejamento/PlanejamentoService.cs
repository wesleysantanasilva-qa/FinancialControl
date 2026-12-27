using FinancialControl.Application.Cartoes;
using FinancialControl.Application.Categorias;
using FinancialControl.Application.Compras;
using FinancialControl.Application.Despesas;
using FinancialControl.Application.Faturas;
using FinancialControl.Application.Receitas;
using FinancialControl.Domain.Planejamento;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Application.Planejamento;

/// <summary>
/// Fonte dos aportes em objetivos de um mês. Os aportes só existem na fase 3: até lá vale <see cref="SemAportes"/>,
/// e a fase 3 só troca a implementação registrada.
/// </summary>
public interface IFonteDeAportes
{
    Task<decimal> TotalDoMesAsync(string usuarioId, MesDeReferencia mes, CancellationToken ct = default);
}

/// <summary>Enquanto não há objetivos e aportes (fase 3), os aportes do mês são sempre 0,00.</summary>
public sealed class SemAportes : IFonteDeAportes
{
    public Task<decimal> TotalDoMesAsync(string usuarioId, MesDeReferencia mes, CancellationToken ct = default) =>
        Task.FromResult(0.00m);
}

/// <summary>Planejamento mensal (painel do Início): leitura sem efeitos colaterais além das ocorrências garantidas.</summary>
public class PlanejamentoService(IReceitaRepositorio receitas, IDespesaRepositorio despesas, ICompraRepositorio compras,
    IPagamentoFaturaRepositorio pagamentosDeFatura, ICartaoRepositorio cartoes, ICategoriaRepositorio categorias,
    IFonteDeAportes aportes, CalculoDeFaturas calculo)
{
    /// <summary>
    /// Painel do <paramref name="mes"/> do usuário, comparado com o mês anterior. <paramref name="hoje"/> é a data
    /// local do usuário (separa pendente de atrasado e define a situação das faturas). As ocorrências de recorrência
    /// devem ter sido garantidas antes.
    /// </summary>
    public async Task<PlanejamentoDoMes> CalcularAsync(string usuarioId, MesDeReferencia mes, DateOnly hoje,
        CancellationToken ct = default)
    {
        var (resumo, atual) = await ResumirAsync(usuarioId, mes, hoje, ct);
        var (resumoAnterior, _) = await ResumirAsync(usuarioId, mes.SomarMeses(-1), hoje, ct);
        var doUsuario = await cartoes.ListarAsync(usuarioId, somenteAtivos: false, ct);
        var nomes = (await categorias.ListarVisiveisAsync(usuarioId, ct)).ToDictionary(c => c.Id, c => c.Nome);
        return PlanejamentoDoMes.Montar(atual, resumo, resumoAnterior, doUsuario, nomes);
    }

    /// <summary>
    /// Resumo de um mês (receitas, consumo, aportes e saldo projetado) e os lançamentos de onde ele saiu. É a única
    /// função que calcula o resumo: usada para o mês consultado e para o anterior. Lê as mesmas fontes que o
    /// /saldo (mesmos repositórios e o mesmo <see cref="SaldoDoMes"/>), em um número fixo de consultas.
    /// </summary>
    public async Task<(ResumoDoMes Resumo, LancamentosDoMes Lancamentos)> ResumirAsync(string usuarioId,
        MesDeReferencia mes, DateOnly hoje, CancellationToken ct = default)
    {
        var doMes = await receitas.ListarAsync(usuarioId, mes.Ano, mes.Mes, ct);
        var vencendo = await despesas.ListarAsync(usuarioId, mes.Ano, mes.Mes, ct);
        var nasFaturas = await compras.ListarAsync(usuarioId, mes, cartaoId: null, ct);
        var faturasPagas = await pagamentosDeFatura.ListarDoMesAsync(usuarioId, mes, ct);
        var doUsuario = await cartoes.ListarAsync(usuarioId, somenteAtivos: false, ct);
        var faturas = await calculo.DoMesAsync(usuarioId, mes, doUsuario, nasFaturas, faturasPagas, ct);
        var lancamentos = new LancamentosDoMes(usuarioId, mes, hoje, doMes, vencendo, nasFaturas, faturasPagas,
            faturas);
        var totalAportes = await aportes.TotalDoMesAsync(usuarioId, mes, ct);
        return (ResumoDoMes.De(lancamentos.Saldo, totalAportes), lancamentos);
    }
}
