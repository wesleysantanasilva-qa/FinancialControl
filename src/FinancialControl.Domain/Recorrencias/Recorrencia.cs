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

    /// <summary>Receita fixa: cada ocorrência é uma receita prevista.</summary>
    Receita = 3,
}

/// <summary>Como se acha o dia da ocorrência em cada mês. Vale para todos os tipos de recorrência.</summary>
public enum RegraDoDia
{
    /// <summary>O <see cref="Recorrencia.DiaDoMes"/> (1 a 31); se o dia não existe no mês, o último dia do mês.</summary>
    DiaFixo = 1,

    /// <summary>
    /// O último dia do mês que não é sábado nem domingo. Feriados NÃO são considerados.
    /// O dia do mês não se aplica (fica nulo).
    /// </summary>
    UltimoDiaUtil = 2,
}

/// <summary>Mês de referência das receitas geradas por uma receita fixa (só vale para o tipo Receita).</summary>
public enum ReferenciaDaReceita
{
    /// <summary>O mês da data de recebimento da ocorrência.</summary>
    MesmoMes = 1,

    /// <summary>O mês seguinte ao da data de recebimento (ex.: salário de fevereiro recebido em 29/01).</summary>
    MesSeguinte = 2,
}

/// <summary>
/// Modelo que gera uma ocorrência por mês. Cada ocorrência é um lançamento REAL (despesa, compra no cartão ou
/// receita) ligado à recorrência pelo id e pelo mês; a recorrência em si nunca entra no saldo nem nas faturas.
/// </summary>
/// <remarks>
/// A data da ocorrência num mês segue a <see cref="RegraDoDia"/>: no dia fixo, o <see cref="DiaDoMes"/> ORIGINAL
/// nesse mês, limitado ao último dia (dia 31: 31/01, 28/02, 31/03, 30/04); no último dia útil, o último dia do mês
/// que não cai em sábado nem domingo (sem feriados). Ocorrência antes de <see cref="Inicio"/> ou depois de
/// <see cref="Fim"/> não existe.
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

    /// <summary>Regra do dia das ocorrências (dia fixo ou último dia útil).</summary>
    public RegraDoDia RegraDoDia { get; private set; } = RegraDoDia.DiaFixo;

    /// <summary>Dia do mês (1 a 31) das ocorrências no dia fixo; nulo no último dia útil.</summary>
    public int? DiaDoMes { get; private set; }

    /// <summary>
    /// Mês de referência das receitas geradas. Só o tipo Receita aceita <see cref="ReferenciaDaReceita.MesSeguinte"/>;
    /// nos outros tipos fica sempre <see cref="ReferenciaDaReceita.MesmoMes"/>, sem efeito.
    /// </summary>
    public ReferenciaDaReceita ReferenciaDaReceita { get; private set; } = ReferenciaDaReceita.MesmoMes;

    public DateOnly Inicio { get; private set; }

    /// <summary>Data de fim opcional (inclusive).</summary>
    public DateOnly? Fim { get; private set; }

    /// <summary>Cartão das compras recorrentes; nulo nas despesas e receitas fixas.</summary>
    public Guid? CartaoId { get; private set; }

    /// <summary>Cria com dia fixo (e, na receita, mês de referência igual ao da data).</summary>
    public static Recorrencia Criar(string usuarioId, TipoRecorrencia tipo, string descricao, Guid categoriaId,
        decimal valor, int diaDoMes, DateOnly inicio, DateOnly? fim, Guid? cartaoId) =>
        Criar(usuarioId, tipo, descricao, categoriaId, valor, RegraDoDia.DiaFixo, diaDoMes, inicio, fim, cartaoId,
            ReferenciaDaReceita.MesmoMes);

    /// <param name="diaDoMes">Obrigatório (1 a 31) no dia fixo; deve ser nulo no último dia útil.</param>
    /// <param name="referencia">Só o tipo Receita aceita valor diferente de <see cref="ReferenciaDaReceita.MesmoMes"/>.</param>
    public static Recorrencia Criar(string usuarioId, TipoRecorrencia tipo, string descricao, Guid categoriaId,
        decimal valor, RegraDoDia regra, int? diaDoMes, DateOnly inicio, DateOnly? fim, Guid? cartaoId,
        ReferenciaDaReceita referencia)
    {
        if (string.IsNullOrWhiteSpace(usuarioId))
            throw new ArgumentException("Usuário obrigatório.", nameof(usuarioId));
        if (!Enum.IsDefined(tipo)) throw new ArgumentOutOfRangeException(nameof(tipo), "Tipo inválido.");

        var recorrencia = new Recorrencia { Id = Guid.NewGuid(), UsuarioId = usuarioId, Tipo = tipo, Inicio = inicio };
        recorrencia.Alterar(descricao, categoriaId, valor, regra, diaDoMes, fim, cartaoId, referencia);
        return recorrencia;
    }

    /// <summary>Altera os campos editáveis com dia fixo, mantendo a referência atual. Tipo e início não mudam.</summary>
    public void Alterar(string descricao, Guid categoriaId, decimal valor, int diaDoMes, DateOnly? fim, Guid? cartaoId) =>
        Alterar(descricao, categoriaId, valor, RegraDoDia.DiaFixo, diaDoMes, fim, cartaoId, ReferenciaDaReceita);

    /// <summary>Altera os campos editáveis. Tipo e data de início não mudam.</summary>
    public void Alterar(string descricao, Guid categoriaId, decimal valor, RegraDoDia regra, int? diaDoMes,
        DateOnly? fim, Guid? cartaoId, ReferenciaDaReceita referencia)
    {
        if (!DescricaoValida(descricao))
            throw new ArgumentException("A descrição da recorrência é obrigatória.", nameof(descricao));
        if (!DescricaoCabe(descricao))
            throw new ArgumentException("A descrição da recorrência é longa demais.", nameof(descricao));
        if (categoriaId == Guid.Empty) throw new ArgumentException("A categoria é obrigatória.", nameof(categoriaId));
        if (ValidarValor(valor) is { } erroValor) throw new ArgumentException(erroValor.ToString(), nameof(valor));
        if (!Enum.IsDefined(regra)) throw new ArgumentOutOfRangeException(nameof(regra), "Regra do dia inválida.");
        if (regra == RegraDoDia.DiaFixo && (diaDoMes is not { } dia || !DiaValido(dia)))
            throw new ArgumentOutOfRangeException(nameof(diaDoMes), "O dia vai de 1 a 31.");
        if (regra == RegraDoDia.UltimoDiaUtil && diaDoMes is not null)
            throw new ArgumentException("No último dia útil o dia do mês não se aplica.", nameof(diaDoMes));
        if (!Enum.IsDefined(referencia))
            throw new ArgumentOutOfRangeException(nameof(referencia), "Mês de referência inválido.");
        if (Tipo != TipoRecorrencia.Receita && referencia != ReferenciaDaReceita.MesmoMes)
            throw new ArgumentException("Mês de referência só vale para receita fixa.", nameof(referencia));
        if (!FimValido(Inicio, fim)) throw new ArgumentException("O fim não pode ser anterior ao início.", nameof(fim));
        if (Tipo == TipoRecorrencia.CompraCartao && (cartaoId is null || cartaoId == Guid.Empty))
            throw new ArgumentException("Compra recorrente precisa de cartão.", nameof(cartaoId));

        Descricao = descricao.Trim();
        CategoriaId = categoriaId;
        Valor = valor;
        RegraDoDia = regra;
        DiaDoMes = diaDoMes;
        ReferenciaDaReceita = referencia;
        Fim = fim;
        CartaoId = Tipo == TipoRecorrencia.CompraCartao ? cartaoId : null;
    }

    public bool PertenceA(string usuarioId) => UsuarioId == usuarioId;

    /// <summary>Data da ocorrência no mês, ou nulo se ela não existe (antes do início ou depois do fim).</summary>
    public DateOnly? OcorrenciaNoMes(MesDeReferencia mes)
    {
        var data = RegraDoDia == RegraDoDia.UltimoDiaUtil ? UltimoDiaUtil(mes) : Cartao.DiaNoMes(DiaDoMes!.Value, mes);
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

    /// <summary>
    /// Último dia do <paramref name="mes"/> que não é sábado nem domingo. Feriados não são considerados.
    /// </summary>
    public static DateOnly UltimoDiaUtil(MesDeReferencia mes)
    {
        var data = mes.SomarMeses(1).PrimeiroDia.AddDays(-1);
        while (data.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) data = data.AddDays(-1);
        return data;
    }

    /// <summary>
    /// Mês de referência da receita gerada numa ocorrência com data <paramref name="data"/>: o mês da data ou,
    /// em <see cref="ReferenciaDaReceita.MesSeguinte"/>, o mês seguinte. Não confundir com o mês da ocorrência
    /// (chave do índice único), que é sempre o mês do calendário em que a ocorrência foi gerada.
    /// </summary>
    public MesDeReferencia ReferenciaDaOcorrencia(DateOnly data) =>
        ReferenciaDaReceita == ReferenciaDaReceita.MesSeguinte
            ? MesDeReferencia.De(data).SomarMeses(1)
            : MesDeReferencia.De(data);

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

    /// <summary>Lê a regra do dia pelo nome ("DiaFixo" ou "UltimoDiaUtil", sem diferenciar maiúsculas); números não.</summary>
    public static bool TentarLerRegra(string? texto, out RegraDoDia regra) => TentarLerNome(texto, out regra);

    /// <summary>Lê o mês de referência pelo nome ("MesmoMes" ou "MesSeguinte", sem diferenciar maiúsculas); números não.</summary>
    public static bool TentarLerReferencia(string? texto, out ReferenciaDaReceita referencia) =>
        TentarLerNome(texto, out referencia);

    private static bool TentarLerNome<T>(string? texto, out T valor) where T : struct, Enum
    {
        valor = default;
        var t = texto?.Trim();
        if (string.IsNullOrEmpty(t) || !char.IsLetter(t[0])) return false;
        return Enum.TryParse(t, ignoreCase: true, out valor) && Enum.IsDefined(valor);
    }
}
