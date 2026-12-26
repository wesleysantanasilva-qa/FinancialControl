using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Recorrencias;

/// <summary>Tipo do lançamento que a recorrência gera.</summary>
public enum TipoRecorrencia
{
    /// <summary>Despesa fixa: cada ocorrência é uma despesa pendente.</summary>
    Despesa = 1,

    /// <summary>Compra recorrente no cartão: cada ocorrência é uma compra de 1 parcela.</summary>
    CompraCartao = 2,

    /// <summary>Receita fixa: reservado para a US11 parte 2 (ainda não aceito pela API).</summary>
    Receita = 3,
}

/// <summary>
/// Modelo que gera uma ocorrência por mês. Cada ocorrência é um lançamento REAL (despesa ou compra no cartão)
/// ligado à recorrência pelo id e pelo mês; a recorrência em si nunca entra no saldo nem nas faturas.
/// </summary>
/// <remarks>
/// A data da ocorrência num mês é o <see cref="DiaDoMes"/> ORIGINAL nesse mês, limitado ao último dia
/// (dia 31: 31/01, 28/02, 31/03, 30/04). Ocorrência antes de <see cref="Inicio"/> ou depois de <see cref="Fim"/>
/// não existe.
/// </remarks>
public class Recorrencia
{
    public const int TamanhoMaximoDescricao = 200;
    public const int PrimeiroDia = 1;
    public const int UltimoDia = 31;

    /// <summary>As ocorrências existem até o mês atual mais esta quantidade de meses (inclusive).</summary>
    public const int MesesDaJanela = 24;

    private Recorrencia() { } // EF Core

    public Guid Id { get; private set; }

    public string UsuarioId { get; private set; } = "";

    public TipoRecorrencia Tipo { get; private set; }

    public string Descricao { get; private set; } = "";

    public Guid CategoriaId { get; private set; }

    public decimal Valor { get; private set; }

    /// <summary>Dia do mês (1 a 31) das ocorrências.</summary>
    public int DiaDoMes { get; private set; }

    public DateOnly Inicio { get; private set; }

    /// <summary>Data de fim opcional (inclusive).</summary>
    public DateOnly? Fim { get; private set; }

    /// <summary>Cartão das compras recorrentes; nulo nas despesas fixas.</summary>
    public Guid? CartaoId { get; private set; }

    public static Recorrencia Criar(string usuarioId, TipoRecorrencia tipo, string descricao, Guid categoriaId,
        decimal valor, int diaDoMes, DateOnly inicio, DateOnly? fim, Guid? cartaoId)
    {
        if (string.IsNullOrWhiteSpace(usuarioId))
            throw new ArgumentException("Usuário obrigatório.", nameof(usuarioId));
        if (!Enum.IsDefined(tipo)) throw new ArgumentOutOfRangeException(nameof(tipo), "Tipo inválido.");

        var recorrencia = new Recorrencia { Id = Guid.NewGuid(), UsuarioId = usuarioId, Tipo = tipo, Inicio = inicio };
        recorrencia.Alterar(descricao, categoriaId, valor, diaDoMes, fim, cartaoId);
        return recorrencia;
    }

    /// <summary>Altera os campos editáveis. Tipo e data de início não mudam.</summary>
    public void Alterar(string descricao, Guid categoriaId, decimal valor, int diaDoMes, DateOnly? fim, Guid? cartaoId)
    {
        if (!DescricaoValida(descricao))
            throw new ArgumentException("A descrição da recorrência é obrigatória.", nameof(descricao));
        if (!DescricaoCabe(descricao))
            throw new ArgumentException("A descrição da recorrência é longa demais.", nameof(descricao));
        if (categoriaId == Guid.Empty) throw new ArgumentException("A categoria é obrigatória.", nameof(categoriaId));
        if (ValidarValor(valor) is { } erroValor) throw new ArgumentException(erroValor.ToString(), nameof(valor));
        if (!DiaValido(diaDoMes)) throw new ArgumentOutOfRangeException(nameof(diaDoMes), "O dia vai de 1 a 31.");
        if (!FimValido(Inicio, fim)) throw new ArgumentException("O fim não pode ser anterior ao início.", nameof(fim));
        if (Tipo == TipoRecorrencia.CompraCartao && (cartaoId is null || cartaoId == Guid.Empty))
            throw new ArgumentException("Compra recorrente precisa de cartão.", nameof(cartaoId));

        Descricao = descricao.Trim();
        CategoriaId = categoriaId;
        Valor = valor;
        DiaDoMes = diaDoMes;
        Fim = fim;
        CartaoId = Tipo == TipoRecorrencia.CompraCartao ? cartaoId : null;
    }

    public bool PertenceA(string usuarioId) => UsuarioId == usuarioId;

    /// <summary>Data da ocorrência no mês, ou nulo se ela não existe (antes do início ou depois do fim).</summary>
    public DateOnly? OcorrenciaNoMes(MesDeReferencia mes)
    {
        var data = Cartao.DiaNoMes(DiaDoMes, mes);
        if (data < Inicio) return null;
        if (Fim is { } fim && data > fim) return null;
        return data;
    }

    /// <summary>
    /// Ocorrências (mês e data) dos meses de <paramref name="de"/> até <paramref name="ate"/> (inclusive),
    /// limitadas ao mês do início e ao mês do fim.
    /// </summary>
    public IEnumerable<(MesDeReferencia Mes, DateOnly Data)> Ocorrencias(MesDeReferencia de, MesDeReferencia ate)
    {
        var mesDoInicio = MesDeReferencia.De(Inicio);
        var mes = Comparar(de, mesDoInicio) < 0 ? mesDoInicio : de;
        var ultimo = Fim is { } fim && Comparar(MesDeReferencia.De(fim), ate) < 0 ? MesDeReferencia.De(fim) : ate;
        for (; Comparar(mes, ultimo) <= 0; mes = mes.SomarMeses(1))
            if (OcorrenciaNoMes(mes) is { } data) yield return (mes, data);
    }

    /// <summary>A primeira ocorrência em <paramref name="hoje"/> ou depois, pela regra; nulo se não houver mais.</summary>
    public DateOnly? ProximaOcorrencia(DateOnly hoje)
    {
        var mes = MesDeReferencia.De(hoje);
        // Dois meses bastam: se a deste mês já passou, a do próximo é depois de hoje (ou não existe, pelo fim).
        // O início pode estar longe no futuro, por isso a busca começa no mês do início quando ele é posterior.
        var mesDoInicio = MesDeReferencia.De(Inicio);
        if (Comparar(mesDoInicio, mes) > 0) mes = mesDoInicio;
        foreach (var (_, data) in Ocorrencias(mes, mes.SomarMeses(1)))
            if (data >= hoje) return data;
        return null;
    }

    /// <summary>Último mês da janela de geração: o mês de <paramref name="hoje"/> mais <see cref="MesesDaJanela"/>.</summary>
    public static MesDeReferencia LimiteDaJanela(DateOnly hoje) => MesDeReferencia.De(hoje).SomarMeses(MesesDaJanela);

    /// <summary>Compara dois meses: negativo se <paramref name="a"/> vem antes.</summary>
    public static int Comparar(MesDeReferencia a, MesDeReferencia b) => (a.Ano * 12 + a.Mes) - (b.Ano * 12 + b.Mes);

    public static bool DescricaoValida(string? descricao) => !string.IsNullOrWhiteSpace(descricao);

    public static bool DescricaoCabe(string descricao) => descricao.Trim().Length <= TamanhoMaximoDescricao;

    /// <summary>Mesmas regras de valor das receitas e despesas: positivo, até 2 casas e até o máximo.</summary>
    public static ErroValor? ValidarValor(decimal valor) => Receita.ValidarValor(valor);

    public static bool DiaValido(int dia) => dia is >= PrimeiroDia and <= UltimoDia;

    /// <summary>O início não pode ser anterior ao 1º dia do mês de <paramref name="hoje"/> (data local do usuário).</summary>
    public static bool InicioValido(DateOnly inicio, DateOnly hoje) => inicio >= MesDeReferencia.De(hoje).PrimeiroDia;

    public static bool FimValido(DateOnly inicio, DateOnly? fim) => fim is not { } f || f >= inicio;
}
