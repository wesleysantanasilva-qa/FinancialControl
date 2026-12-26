using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Compras;

/// <summary>
/// Compra no cartão de crédito. Não é despesa avulsa: entra no saldo pelo total da fatura,
/// no mês do vencimento dela.
/// </summary>
/// <remarks>
/// O vencimento da fatura é calculado e gravado no lançamento, com os dias vigentes do cartão
/// (<see cref="Cartao.VencimentoDaFatura"/>). Ele só é recalculado quando a data, o cartão ou o ajuste
/// manual mudam: editar os dias do cartão depois não move compras já lançadas.
/// Com ajuste manual, o mês da fatura é o informado e o dia é o de vencimento do cartão nesse mês.
/// </remarks>
public class Compra
{
    public const int TamanhoMaximoDescricao = 200;

    /// <summary>O mesmo limite das receitas e despesas (numeric(14,2)).</summary>
    public const decimal ValorMaximo = Receita.ValorMaximo;

    private Compra() { } // EF Core

    public Guid Id { get; private set; }

    public string UsuarioId { get; private set; } = "";

    public string Descricao { get; private set; } = "";

    public Guid CategoriaId { get; private set; }

    public decimal Valor { get; private set; }

    public DateOnly DataCompra { get; private set; }

    public Guid CartaoId { get; private set; }

    /// <summary>Data de vencimento da fatura em que a compra entra.</summary>
    public DateOnly VencimentoFatura { get; private set; }

    /// <summary>Mês da fatura (AAAA-MM do vencimento) ajustado à mão; nulo quando o cálculo é automático.</summary>
    public MesDeReferencia? MesFaturaAjustado { get; private set; }

    /// <summary>Mês da fatura: o do vencimento. É por ele que a compra entra na lista e no saldo.</summary>
    public MesDeReferencia MesFatura => MesDeReferencia.De(VencimentoFatura);

    /// <summary>
    /// Lança a compra no <paramref name="cartao"/> e calcula o vencimento da fatura.
    /// <paramref name="hoje"/> é a data local do usuário: compra no futuro é recusada.
    /// </summary>
    public static Compra Criar(string usuarioId, string descricao, Guid categoriaId, decimal valor,
        DateOnly dataCompra, Cartao cartao, DateOnly hoje, MesDeReferencia? mesFaturaAjustado = null)
    {
        if (string.IsNullOrWhiteSpace(usuarioId))
            throw new ArgumentException("Usuário obrigatório.", nameof(usuarioId));
        if (!cartao.Ativo) throw new InvalidOperationException("Cartão inativo não recebe novas compras.");

        var compra = new Compra { Id = Guid.NewGuid(), UsuarioId = usuarioId };
        compra.Preencher(descricao, categoriaId, valor, dataCompra, cartao, hoje, mesFaturaAjustado);
        compra.VencimentoFatura = CalcularVencimento(cartao, dataCompra, mesFaturaAjustado);
        return compra;
    }

    /// <summary>
    /// Substitui todos os campos. <paramref name="mesFaturaAjustado"/> nulo remove o ajuste manual.
    /// O vencimento só é recalculado se a data, o cartão ou o ajuste mudarem.
    /// Um cartão inativo só é aceito se já for o cartão da compra.
    /// </summary>
    public void Alterar(string descricao, Guid categoriaId, decimal valor, DateOnly dataCompra, Cartao cartao,
        DateOnly hoje, MesDeReferencia? mesFaturaAjustado = null)
    {
        if (!cartao.Ativo && cartao.Id != CartaoId)
            throw new InvalidOperationException("Cartão inativo não recebe novas compras.");

        var recalcular = dataCompra != DataCompra || cartao.Id != CartaoId || mesFaturaAjustado != MesFaturaAjustado;
        Preencher(descricao, categoriaId, valor, dataCompra, cartao, hoje, mesFaturaAjustado);
        if (recalcular) VencimentoFatura = CalcularVencimento(cartao, dataCompra, mesFaturaAjustado);
    }

    public bool PertenceA(string usuarioId) => UsuarioId == usuarioId;

    public static bool DescricaoValida(string? descricao) => !string.IsNullOrWhiteSpace(descricao);

    public static bool DescricaoCabe(string descricao) => descricao.Trim().Length <= TamanhoMaximoDescricao;

    /// <summary>Mesmas regras de valor das receitas e despesas: positivo, até 2 casas e até o máximo.</summary>
    public static ErroValor? ValidarValor(decimal valor) => Receita.ValidarValor(valor);

    /// <summary>A compra pode ser de hoje ou do passado (pela data local do usuário), nunca do futuro.</summary>
    public static bool DataCompraValida(DateOnly dataCompra, DateOnly hoje) => dataCompra <= hoje;

    private static DateOnly CalcularVencimento(Cartao cartao, DateOnly dataCompra, MesDeReferencia? ajuste) =>
        ajuste is { } mes ? cartao.VencimentoNoMes(mes) : cartao.VencimentoDaFatura(dataCompra);

    private void Preencher(string descricao, Guid categoriaId, decimal valor, DateOnly dataCompra, Cartao cartao,
        DateOnly hoje, MesDeReferencia? mesFaturaAjustado)
    {
        if (!DescricaoValida(descricao))
            throw new ArgumentException("A descrição da compra é obrigatória.", nameof(descricao));
        if (!DescricaoCabe(descricao))
            throw new ArgumentException("A descrição da compra é longa demais.", nameof(descricao));
        if (categoriaId == Guid.Empty) throw new ArgumentException("A categoria é obrigatória.", nameof(categoriaId));
        if (ValidarValor(valor) is { } erroValor) throw new ArgumentException(erroValor.ToString(), nameof(valor));
        if (!DataCompraValida(dataCompra, hoje))
            throw new ArgumentException("A data da compra não pode ser futura.", nameof(dataCompra));
        if (!cartao.PertenceA(UsuarioId))
            throw new ArgumentException("O cartão é de outro usuário.", nameof(cartao));

        Descricao = descricao.Trim();
        CategoriaId = categoriaId;
        Valor = valor;
        DataCompra = dataCompra;
        CartaoId = cartao.Id;
        MesFaturaAjustado = mesFaturaAjustado;
    }
}
