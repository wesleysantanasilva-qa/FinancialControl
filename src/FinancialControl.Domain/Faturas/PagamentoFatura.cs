using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Faturas;

/// <summary>
/// Pagamento de uma fatura (cartão + mês). É a única parte da fatura que é gravada; a fatura em si é calculada
/// a partir das parcelas (<see cref="Fatura"/>). Há no máximo um pagamento por cartão e mês.
/// </summary>
public class PagamentoFatura
{
    private PagamentoFatura() { } // EF Core

    public Guid Id { get; private set; }

    /// <summary>Dono do cartão, gravado para filtrar por usuário como nos outros lançamentos.</summary>
    public string UsuarioId { get; private set; } = "";

    public Guid CartaoId { get; private set; }

    /// <summary>Mês da fatura, gravado como o 1º dia do mês.</summary>
    public DateOnly MesFatura { get; private set; }

    public MesDeReferencia Mes => MesDeReferencia.De(MesFatura);

    public DateOnly DataPagamento { get; private set; }

    /// <summary>Valor líquido da fatura (bruto − créditos de estorno) no momento do pagamento.</summary>
    public decimal ValorPago { get; private set; }

    public bool PertenceA(string usuarioId) => UsuarioId == usuarioId;

    internal static PagamentoFatura Criar(Cartao cartao, MesDeReferencia mes, DateOnly dataPagamento, decimal valor) =>
        new()
        {
            Id = Guid.NewGuid(),
            UsuarioId = cartao.UsuarioId,
            CartaoId = cartao.Id,
            MesFatura = mes.PrimeiroDia,
            DataPagamento = dataPagamento,
            ValorPago = valor,
        };
}
