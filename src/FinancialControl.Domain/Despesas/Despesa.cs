using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Recorrencias;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Despesas;

/// <summary>Status gravado no banco.</summary>
public enum StatusDespesa
{
    Pendente = 1,
    Paga = 2,
}

/// <summary>Como a despesa aparece para o usuário. "Atrasada" é calculada na leitura e nunca gravada.</summary>
public enum SituacaoDespesa
{
    Pendente = 1,
    Atrasada = 2,
    Paga = 3,
}

public class Despesa
{
    public const int TamanhoMaximoDescricao = 200;

    /// <summary>O mesmo limite das receitas (numeric(14,2)).</summary>
    public const decimal ValorMaximo = Receita.ValorMaximo;

    private Despesa() { } // EF Core

    public Guid Id { get; private set; }

    public string UsuarioId { get; private set; } = "";

    public string Descricao { get; private set; } = "";

    public Guid CategoriaId { get; private set; }

    public decimal Valor { get; private set; }

    public DateOnly Vencimento { get; private set; }

    public StatusDespesa Status { get; private set; }

    /// <summary>Preenchida só quando a despesa está paga.</summary>
    public DateOnly? DataPagamento { get; private set; }

    /// <summary>Recorrência que gerou a despesa (ocorrência); nulo numa despesa avulsa.</summary>
    public Guid? RecorrenciaId { get; private set; }

    /// <summary>Mês da ocorrência na recorrência (um por mês); nulo numa despesa avulsa.</summary>
    public MesDeReferencia? MesOcorrencia { get; private set; }

    /// <summary>Ocorrência editada pelo usuário: é preservada quando a recorrência é editada.</summary>
    public bool AjustadaManualmente { get; private set; }

    public bool EhOcorrencia => RecorrenciaId is not null;

    /// <summary>
    /// Nasceu como ocorrência de uma recorrência (gasto fixo). Ao contrário de <see cref="RecorrenciaId"/>, não se
    /// perde quando a recorrência é excluída e a despesa é desvinculada: continua contando como fixo no planejamento.
    /// </summary>
    public bool VeioDeRecorrencia { get; private set; }

    /// <summary>
    /// Gera a ocorrência de <paramref name="recorrencia"/> no <paramref name="mes"/>, com vencimento na
    /// <paramref name="data"/> da ocorrência. Nasce pendente, como qualquer despesa.
    /// </summary>
    public static Despesa CriarOcorrencia(Recorrencia recorrencia, MesDeReferencia mes, DateOnly data)
    {
        if (recorrencia.Tipo != TipoRecorrencia.Despesa)
            throw new InvalidOperationException("Só recorrência de despesa gera despesas.");
        var despesa = Criar(recorrencia.UsuarioId, recorrencia.Descricao, recorrencia.CategoriaId, recorrencia.Valor,
            data);
        despesa.RecorrenciaId = recorrencia.Id;
        despesa.MesOcorrencia = mes;
        despesa.VeioDeRecorrencia = true;
        return despesa;
    }

    /// <summary>
    /// Liga esta despesa nova (criada com "Repetir todo mês") à <paramref name="recorrencia"/> como a ocorrência do
    /// <paramref name="mes"/>. Não fica ajustada manualmente: a edição da recorrência a trata como as geradas.
    /// </summary>
    public void VincularComoPrimeiraOcorrencia(Recorrencia recorrencia, MesDeReferencia mes)
    {
        if (recorrencia.Tipo != TipoRecorrencia.Despesa)
            throw new InvalidOperationException("Só recorrência de despesa gera despesas.");
        if (!recorrencia.PertenceA(UsuarioId)) throw new ArgumentException("Recorrência de outro usuário.", nameof(recorrencia));
        if (EhOcorrencia) throw new InvalidOperationException("A despesa já é ocorrência de uma recorrência.");
        RecorrenciaId = recorrencia.Id;
        MesOcorrencia = mes;
        AjustadaManualmente = false;
        VeioDeRecorrencia = true;
    }

    /// <summary>
    /// Tira o vínculo com a recorrência: a despesa vira um registro normal. <see cref="VeioDeRecorrencia"/> fica.
    /// </summary>
    public void Desvincular()
    {
        RecorrenciaId = null;
        MesOcorrencia = null;
        AjustadaManualmente = false;
    }

    /// <summary>Cria a despesa, sempre como pendente.</summary>
    public static Despesa Criar(string usuarioId, string descricao, Guid categoriaId, decimal valor, DateOnly vencimento)
    {
        if (string.IsNullOrWhiteSpace(usuarioId))
            throw new ArgumentException("Usuário obrigatório.", nameof(usuarioId));
        var despesa = new Despesa { Id = Guid.NewGuid(), UsuarioId = usuarioId, Status = StatusDespesa.Pendente };
        despesa.Alterar(descricao, categoriaId, valor, vencimento);
        return despesa;
    }

    /// <summary>
    /// Altera os dados da despesa. O status e a data do pagamento não mudam.
    /// Numa ocorrência de recorrência, mudar algum campo a marca como ajustada manualmente.
    /// </summary>
    public void Alterar(string descricao, Guid categoriaId, decimal valor, DateOnly vencimento)
    {
        if (!DescricaoValida(descricao))
            throw new ArgumentException("A descrição da despesa é obrigatória.", nameof(descricao));
        if (descricao.Trim().Length > TamanhoMaximoDescricao)
            throw new ArgumentException("A descrição da despesa é longa demais.", nameof(descricao));
        if (categoriaId == Guid.Empty) throw new ArgumentException("A categoria é obrigatória.", nameof(categoriaId));
        if (ValidarValor(valor) is { } erroValor) throw new ArgumentException(erroValor.ToString(), nameof(valor));

        var mudou = Descricao != descricao.Trim() || CategoriaId != categoriaId || Valor != valor
            || Vencimento != vencimento;
        if (EhOcorrencia && mudou) AjustadaManualmente = true;

        Descricao = descricao.Trim();
        CategoriaId = categoriaId;
        Valor = valor;
        Vencimento = vencimento;
    }

    /// <summary>
    /// Marca como paga na data informada. Pagar de novo só troca a data.
    /// A data do pagamento não pode ser posterior a <paramref name="hoje"/>.
    /// </summary>
    public void MarcarComoPaga(DateOnly dataPagamento, DateOnly hoje)
    {
        if (!DataPagamentoValida(dataPagamento, hoje))
            throw new ArgumentException("A data do pagamento não pode ser futura.", nameof(dataPagamento));
        Status = StatusDespesa.Paga;
        DataPagamento = dataPagamento;
    }

    /// <summary>Volta a despesa para pendente e apaga a data do pagamento.</summary>
    public void DesfazerPagamento()
    {
        Status = StatusDespesa.Pendente;
        DataPagamento = null;
    }

    /// <summary>
    /// Situação vista em <paramref name="hoje"/> (data local do usuário): pendente com vencimento
    /// anterior a hoje fica atrasada; vencendo hoje continua pendente.
    /// </summary>
    public SituacaoDespesa SituacaoEm(DateOnly hoje) => Status switch
    {
        StatusDespesa.Paga => SituacaoDespesa.Paga,
        _ when Vencimento < hoje => SituacaoDespesa.Atrasada,
        _ => SituacaoDespesa.Pendente,
    };

    public bool PertenceA(string usuarioId) => UsuarioId == usuarioId;

    public static bool DescricaoValida(string? descricao) => !string.IsNullOrWhiteSpace(descricao);

    /// <summary>Mesmas regras de valor das receitas: positivo, até 2 casas e até o máximo.</summary>
    public static ErroValor? ValidarValor(decimal valor) => Receita.ValidarValor(valor);

    public static bool DataPagamentoValida(DateOnly dataPagamento, DateOnly hoje) => dataPagamento <= hoje;
}
