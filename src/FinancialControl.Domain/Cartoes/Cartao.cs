using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Cartoes;

/// <summary>Datas reais de fechamento e vencimento de um cartão num mês do calendário.</summary>
public readonly record struct DatasDoCartao(DateOnly Fechamento, DateOnly Vencimento);

/// <summary>
/// Cartão de crédito do usuário. O limite não é controlado nesta fase.
/// </summary>
/// <remarks>
/// Mudar o dia de fechamento vale só para compras lançadas depois da mudança: a fatura de cada
/// compra é definida no lançamento, com o fechamento vigente naquele momento, e não é recalculada
/// quando o cartão é editado (ver <c>Compra</c>).
/// </remarks>
public class Cartao
{
    public const int TamanhoMaximoNome = 100;
    public const int PrimeiroDia = 1;
    public const int UltimoDia = 31;

    private Cartao() { } // EF Core

    private Cartao(Guid id, string usuarioId, string nome, int diaFechamento, int diaVencimento)
    {
        Id = id;
        UsuarioId = usuarioId;
        Ativo = true;
        Alterar(nome, diaFechamento, diaVencimento);
    }

    public Guid Id { get; private set; }

    public string UsuarioId { get; private set; } = "";

    public string Nome { get; private set; } = "";

    /// <summary>Nome aparado e em maiúsculas, usado para recusar nomes repetidos entre os cartões do usuário.</summary>
    public string NomeNormalizado { get; private set; } = "";

    /// <summary>Dia do mês (1 a 31) em que a fatura fecha.</summary>
    public int DiaFechamento { get; private set; }

    /// <summary>Dia do mês (1 a 31) em que a fatura vence.</summary>
    public int DiaVencimento { get; private set; }

    /// <summary>Cartão inativo continua na lista, mas não aparece para novas compras.</summary>
    public bool Ativo { get; private set; }

    public static Cartao Criar(string usuarioId, string nome, int diaFechamento, int diaVencimento)
    {
        if (string.IsNullOrWhiteSpace(usuarioId))
            throw new ArgumentException("Usuário obrigatório.", nameof(usuarioId));
        return new Cartao(Guid.NewGuid(), usuarioId, nome, diaFechamento, diaVencimento);
    }

    public static string NormalizarNome(string? nome) => (nome ?? "").Trim().ToUpperInvariant();

    public static bool NomeValido(string? nome) => !string.IsNullOrWhiteSpace(nome);

    public static bool NomeCabe(string nome) => nome.Trim().Length <= TamanhoMaximoNome;

    public static bool DiaValido(int dia) => dia is >= PrimeiroDia and <= UltimoDia;

    public bool PertenceA(string usuarioId) => UsuarioId == usuarioId;

    /// <summary>Edita nome e dias. Um novo dia de fechamento vale só para compras lançadas depois (ver a nota da classe).</summary>
    public void Alterar(string nome, int diaFechamento, int diaVencimento)
    {
        if (!NomeValido(nome)) throw new ArgumentException("O nome do cartão é obrigatório.", nameof(nome));
        if (!NomeCabe(nome))
            throw new ArgumentException($"O nome do cartão tem no máximo {TamanhoMaximoNome} caracteres.", nameof(nome));
        if (!DiaValido(diaFechamento))
            throw new ArgumentOutOfRangeException(nameof(diaFechamento), "O dia de fechamento vai de 1 a 31.");
        if (!DiaValido(diaVencimento))
            throw new ArgumentOutOfRangeException(nameof(diaVencimento), "O dia de vencimento vai de 1 a 31.");

        Nome = nome.Trim();
        NomeNormalizado = NormalizarNome(nome);
        DiaFechamento = diaFechamento;
        DiaVencimento = diaVencimento;
    }

    public void Inativar() => Ativo = false;

    public void Reativar() => Ativo = true;

    /// <summary>
    /// Fechamento e vencimento reais no mês informado. Se o dia não existe no mês, usa o último dia
    /// (31 em fevereiro vira 28, ou 29 em ano bissexto; 31 em abril vira 30).
    /// </summary>
    public DatasDoCartao DatasNoMes(MesDeReferencia mes) =>
        new(DiaNoMes(DiaFechamento, mes), DiaNoMes(DiaVencimento, mes));

    /// <summary>
    /// Vencimento da fatura em que entra uma compra feita em <paramref name="dataCompra"/>.
    /// Compra antes do fechamento do mês entra na fatura que fecha nesse mês; compra no dia do fechamento
    /// ou depois vai para a fatura seguinte. Se o dia de vencimento for menor ou igual ao de fechamento,
    /// a fatura vence no mês seguinte ao do fechamento; senão, no mesmo mês.
    /// Fechamento e vencimento usam <see cref="DiaNoMes"/> (dia inexistente vira o último dia do mês).
    /// </summary>
    public DateOnly VencimentoDaFatura(DateOnly dataCompra)
    {
        var mesDaCompra = MesDeReferencia.De(dataCompra);
        var mesDoFechamento = dataCompra < DiaNoMes(DiaFechamento, mesDaCompra)
            ? mesDaCompra
            : mesDaCompra.SomarMeses(1);
        var mesDoVencimento = DiaVencimento <= DiaFechamento ? mesDoFechamento.SomarMeses(1) : mesDoFechamento;
        return DiaNoMes(DiaVencimento, mesDoVencimento);
    }

    /// <summary>Vencimento de uma fatura cujo mês foi ajustado à mão: o dia de vencimento do cartão nesse mês.</summary>
    public DateOnly VencimentoNoMes(MesDeReferencia mesDaFatura) => DiaNoMes(DiaVencimento, mesDaFatura);

    /// <summary>A data do dia informado no mês, limitada ao último dia do mês.</summary>
    public static DateOnly DiaNoMes(int dia, MesDeReferencia mes)
    {
        if (!DiaValido(dia)) throw new ArgumentOutOfRangeException(nameof(dia), "O dia vai de 1 a 31.");
        return new DateOnly(mes.Ano, mes.Mes, Math.Min(dia, DateTime.DaysInMonth(mes.Ano, mes.Mes)));
    }
}
