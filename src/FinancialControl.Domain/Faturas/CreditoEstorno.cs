using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Faturas;

/// <summary>
/// Crédito gerado pelo estorno de uma compra: a soma das parcelas que já tinham sido cobradas (faturas Fechada,
/// Atrasada ou Paga). Vale a partir da fatura do mesmo cartão em que uma compra feita no dia do estorno cairia
/// (<see cref="APartirDe"/>) e é abatido das faturas pela <see cref="AplicacaoDeCreditos"/>. Há no máximo um crédito
/// por compra, e ele é sempre positivo: estorno sem nada cobrado não gera crédito.
/// </summary>
/// <remarks>
/// O crédito não guarda quanto já foi usado: o abatimento é recalculado a cada leitura, de forma determinística
/// (ver <see cref="AplicacaoDeCreditos.Calcular"/>).
/// </remarks>
public class CreditoEstorno
{
    private CreditoEstorno() { } // EF Core

    public Guid Id { get; private set; }

    public string UsuarioId { get; private set; } = "";

    /// <summary>Compra estornada (uma só por crédito).</summary>
    public Guid CompraId { get; private set; }

    /// <summary>
    /// Descrição da compra no momento do estorno. A compra estornada não pode mais ser alterada, então a cópia
    /// nunca diverge; serve para mostrar o crédito nas faturas sem ler a compra.
    /// </summary>
    public string DescricaoDaCompra { get; private set; } = "";

    public Guid CartaoId { get; private set; }

    /// <summary>Categoria da compra estornada.</summary>
    public Guid CategoriaId { get; private set; }

    /// <summary>Valor total do crédito (soma das parcelas já cobradas).</summary>
    public decimal Valor { get; private set; }

    /// <summary>Data do estorno (hoje, no fuso do usuário).</summary>
    public DateOnly EstornadaEm { get; private set; }

    /// <summary>Vencimento da primeira fatura em que o crédito pode ser abatido.</summary>
    public DateOnly APartirDe { get; private set; }

    public MesDeReferencia MesAPartirDe => MesDeReferencia.De(APartirDe);

    public bool PertenceA(string usuarioId) => UsuarioId == usuarioId;

    /// <summary>Cria o crédito. O id é cronológico (UUID v7): no mesmo dia, o crédito criado antes vem antes.</summary>
    public static CreditoEstorno Criar(string usuarioId, Guid compraId, string descricaoDaCompra, Guid cartaoId,
        Guid categoriaId, decimal valor, DateOnly estornadaEm, DateOnly aPartirDe)
    {
        if (string.IsNullOrWhiteSpace(usuarioId)) throw new ArgumentException("Usuário obrigatório.", nameof(usuarioId));
        if (valor <= 0m) throw new ArgumentOutOfRangeException(nameof(valor), "O crédito precisa ser maior que zero.");
        return new CreditoEstorno
        {
            Id = Guid.CreateVersion7(),
            UsuarioId = usuarioId,
            CompraId = compraId,
            DescricaoDaCompra = descricaoDaCompra,
            CartaoId = cartaoId,
            CategoriaId = categoriaId,
            Valor = valor,
            EstornadaEm = estornadaEm,
            APartirDe = aPartirDe,
        };
    }

    /// <summary>Ordem de criação: data do estorno e, no mesmo dia, o id.</summary>
    public static IOrderedEnumerable<CreditoEstorno> EmOrdemDeCriacao(IEnumerable<CreditoEstorno> creditos) =>
        creditos.OrderBy(c => c.EstornadaEm).ThenBy(c => c.Id);
}
