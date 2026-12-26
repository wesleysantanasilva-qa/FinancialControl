using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Compras;

/// <summary>
/// Uma parcela de uma compra no cartão. Entra no saldo projetado do mês do seu vencimento.
/// </summary>
/// <remarks>
/// <see cref="Travada"/> marca a parcela de uma fatura já paga: ela não muda mais (nem por ajuste manual,
/// nem por edição ou exclusão da compra). Pagar a fatura trava as parcelas dela; desfazer o pagamento destrava
/// (ver <c>Faturas.Fatura</c>).
/// </remarks>
public class Parcela
{
    private Parcela() { } // EF Core

    internal Parcela(int numero, decimal valor, DateOnly vencimento)
    {
        Id = Guid.NewGuid();
        Numero = numero;
        Valor = valor;
        Vencimento = vencimento;
    }

    public Guid Id { get; private set; }

    public Guid CompraId { get; private set; }

    /// <summary>Número da parcela, de 1 até o total de parcelas da compra.</summary>
    public int Numero { get; private set; }

    public decimal Valor { get; private set; }

    /// <summary>Data de vencimento da fatura em que a parcela entra.</summary>
    public DateOnly Vencimento { get; private set; }

    /// <summary>Mês da fatura da parcela: o do vencimento.</summary>
    public MesDeReferencia MesFatura => MesDeReferencia.De(Vencimento);

    /// <summary>Parcela de fatura paga: não pode mais ser alterada.</summary>
    public bool Travada { get; private set; }

    /// <summary>Trava a parcela (fatura paga). Usado pelo pagamento de fatura.</summary>
    public void Travar() => Travada = true;

    /// <summary>Destrava a parcela (pagamento da fatura desfeito).</summary>
    public void Destravar() => Travada = false;

    internal void DefinirValor(decimal valor)
    {
        if (Travada) throw new InvalidOperationException("Parcela de fatura paga não pode ser alterada.");
        Valor = valor;
    }
}
