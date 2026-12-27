using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Recorrencias;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Compras;

/// <summary>Por que o ajuste manual de uma parcela foi recusado.</summary>
public enum ErroAjusteParcela
{
    ParcelaNaoEncontrada,
    ParcelaTravada,

    /// <summary>Não há parcela posterior (em aberto) para receber a diferença: a última não pode ser ajustada.</summary>
    SemParcelasPosteriores,

    /// <summary>A redistribuição deixaria alguma parcela posterior abaixo de R$ 0,01.</summary>
    RedistribuicaoInvalida,
}

/// <summary>
/// Compra no cartão de crédito, à vista (1 parcela) ou parcelada (até 48). Não é despesa avulsa: cada parcela
/// entra no saldo projetado do mês do seu vencimento. A compra em si nunca é somada, só as parcelas.
/// </summary>
/// <remarks>
/// O vencimento da 1ª parcela é calculado com os dias vigentes do cartão (<see cref="Cartao.VencimentoDaFatura"/>)
/// ou, com ajuste manual, é o dia de vencimento do cartão no mês informado; as demais vencem mês a mês depois
/// dela (<see cref="Parcelamento.Vencimentos"/>). Os vencimentos e valores ficam gravados nas parcelas e só são
/// gerados de novo quando a data, o cartão, o valor, o número de parcelas ou o ajuste manual mudam: editar
/// os dias do cartão depois não move compras já lançadas.
/// O vencimento da 1ª parcela só é recalculado pelo cartão quando a data, o cartão ou o ajuste mudam (como na
/// fatura única): mudar só o valor ou o número de parcelas refaz as parcelas a partir da 1ª já gravada, para
/// que corrigir o valor não mude a compra de fatura depois de o fechamento do cartão ter sido editado.
/// </remarks>
public class Compra
{
    public const int TamanhoMaximoDescricao = 200;

    /// <summary>O mesmo limite das receitas e despesas (numeric(14,2)).</summary>
    public const decimal ValorMaximo = Receita.ValorMaximo;

    private readonly List<Parcela> _parcelas = [];

    private Compra() { } // EF Core

    public Guid Id { get; private set; }

    public string UsuarioId { get; private set; } = "";

    public string Descricao { get; private set; } = "";

    public Guid CategoriaId { get; private set; }

    /// <summary>Valor total da compra: sempre igual à soma das parcelas.</summary>
    public decimal Valor { get; private set; }

    public DateOnly DataCompra { get; private set; }

    public Guid CartaoId { get; private set; }

    /// <summary>Mês da fatura da 1ª parcela (AAAA-MM do vencimento) ajustado à mão; nulo quando o cálculo é automático.</summary>
    public MesDeReferencia? MesFaturaAjustado { get; private set; }

    /// <summary>Recorrência que gerou a compra (ocorrência); nulo numa compra avulsa.</summary>
    public Guid? RecorrenciaId { get; private set; }

    /// <summary>Mês da ocorrência na recorrência (um por mês); nulo numa compra avulsa.</summary>
    public MesDeReferencia? MesOcorrencia { get; private set; }

    /// <summary>Ocorrência editada pelo usuário: é preservada quando a recorrência é editada.</summary>
    public bool AjustadaManualmente { get; private set; }

    public bool EhOcorrencia => RecorrenciaId is not null;

    /// <summary>
    /// Nasceu como ocorrência de uma compra recorrente (gasto fixo). Ao contrário de <see cref="RecorrenciaId"/>, não
    /// se perde quando a recorrência é excluída e a compra é desvinculada: continua contando como fixo no planejamento.
    /// </summary>
    public bool VeioDeRecorrencia { get; private set; }

    /// <summary>Data do estorno (total); nulo se a compra não foi estornada. Não há desfazer estorno.</summary>
    public DateOnly? EstornadaEm { get; private set; }

    /// <summary>Crédito gerado pelo estorno: a soma das parcelas que já tinham sido cobradas (0,00 se nenhuma).</summary>
    public decimal CreditoGerado { get; private set; }

    /// <summary>Quantas parcelas o estorno apagou (as de faturas ainda abertas).</summary>
    public int ParcelasRemovidas { get; private set; }

    public bool Estornada => EstornadaEm is not null;

    /// <summary>
    /// Parcelas em ordem de número (1, 2, ...). Compra à vista tem uma só. Numa compra estornada, só as que já tinham
    /// sido cobradas (as removidas pelo estorno foram apagadas); pode não sobrar nenhuma.
    /// </summary>
    public IReadOnlyList<Parcela> Parcelas => _parcelas.OrderBy(p => p.Numero).ToList();

    /// <summary>Número de parcelas da compra, contando as removidas por um estorno.</summary>
    public int QuantidadeParcelas => _parcelas.Count + ParcelasRemovidas;

    /// <summary>Vencimento da 1ª parcela; nulo só numa compra estornada sem parcelas cobradas (todas removidas).</summary>
    public DateOnly? VencimentoFatura => ObterParcela(1)?.Vencimento;

    /// <summary>Mês da fatura da 1ª parcela; nulo quando <see cref="VencimentoFatura"/> é nulo.</summary>
    public MesDeReferencia? MesFatura => VencimentoFatura is { } v ? MesDeReferencia.De(v) : null;

    public bool TemParcelaTravada => _parcelas.Any(p => p.Travada);

    public Parcela? ObterParcela(int numero) => _parcelas.FirstOrDefault(p => p.Numero == numero);

    /// <summary>
    /// Se a parcela <paramref name="numero"/> aceita ajuste manual: existe, não está travada e há ao menos uma
    /// parcela posterior não travada para receber a diferença. A última parcela e a compra à vista nunca aceitam.
    /// (O valor pedido ainda pode ser recusado por deixar uma posterior abaixo de R$ 0,01.)
    /// </summary>
    public bool PodeAjustarParcela(int numero) =>
        !Estornada && ObterParcela(numero) is { Travada: false } && _parcelas.Any(p => p.Numero > numero && !p.Travada);

    /// <summary>
    /// Mesmo critério de <see cref="PodeAjustarParcela(int)"/>, tratando também como travadas as parcelas dos meses
    /// <paramref name="mesesBloqueados"/> (faturas quitadas por crédito de estorno, que não gravam a trava).
    /// </summary>
    public bool PodeAjustarParcela(int numero, IReadOnlySet<MesDeReferencia> mesesBloqueados) =>
        !Estornada && ObterParcela(numero) is { Travada: false } p && !mesesBloqueados.Contains(p.MesFatura)
        && _parcelas.Any(x => x.Numero > numero && !x.Travada && !mesesBloqueados.Contains(x.MesFatura));

    /// <summary>
    /// Estorno TOTAL em <paramref name="hoje"/>: as parcelas de faturas Abertas são apagadas e as já cobradas ficam
    /// no histórico e somam o crédito. <paramref name="situacaoDaFatura"/> dá a situação da fatura de cada mês (a regra
    /// da fatura); parcela travada (fatura paga) é sempre cobrada. Só compra já realizada (data ≤ hoje) e ainda não
    /// estornada. Devolve a classificação e o crédito a gravar (nulo se o crédito é zero).
    /// </summary>
    /// <param name="aPartirDe">Vencimento da fatura do cartão em que uma compra feita hoje cairia.</param>
    public (ClassificacaoDoEstorno Classificacao, Faturas.CreditoEstorno? Credito) Estornar(DateOnly hoje,
        Func<MesDeReferencia, Faturas.SituacaoFatura> situacaoDaFatura, DateOnly aPartirDe)
    {
        if (ValidarEstorno(hoje) is { } erro) throw new InvalidOperationException($"A compra não pode ser estornada: {erro}.");
        var classificacao = ClassificarEstorno(situacaoDaFatura);
        foreach (var removida in classificacao.Removidas) _parcelas.Remove(removida);
        EstornadaEm = hoje;
        CreditoGerado = classificacao.Credito;
        ParcelasRemovidas = classificacao.Removidas.Count;
        var credito = classificacao.Credito > 0m
            ? Faturas.CreditoEstorno.Criar(UsuarioId, Id, Descricao, CartaoId, CategoriaId, classificacao.Credito, hoje,
                aPartirDe)
            : null;
        return (classificacao, credito);
    }

    /// <summary>O que um estorno faria agora, sem mudar nada (a prévia usa exatamente esta classificação).</summary>
    public ClassificacaoDoEstorno ClassificarEstorno(Func<MesDeReferencia, Faturas.SituacaoFatura> situacaoDaFatura) =>
        ClassificacaoDoEstorno.Classificar(Parcelas.Select(p =>
            (p, p.Travada ? Faturas.SituacaoFatura.Paga : situacaoDaFatura(p.MesFatura))));

    /// <summary>Nulo se a compra pode ser estornada em <paramref name="hoje"/>.</summary>
    public ErroEstorno? ValidarEstorno(DateOnly hoje)
    {
        if (Estornada) return ErroEstorno.JaEstornada;
        if (DataCompra > hoje) return ErroEstorno.CompraFutura;
        return null;
    }

    /// <summary>
    /// Lança a compra no <paramref name="cartao"/> e gera as parcelas.
    /// <paramref name="hoje"/> é a data local do usuário: compra no futuro é recusada.
    /// </summary>
    public static Compra Criar(string usuarioId, string descricao, Guid categoriaId, decimal valor,
        DateOnly dataCompra, Cartao cartao, DateOnly hoje, MesDeReferencia? mesFaturaAjustado = null,
        int quantidadeParcelas = 1)
    {
        if (string.IsNullOrWhiteSpace(usuarioId))
            throw new ArgumentException("Usuário obrigatório.", nameof(usuarioId));
        if (!cartao.Ativo) throw new InvalidOperationException("Cartão inativo não recebe novas compras.");

        var compra = new Compra { Id = Guid.NewGuid(), UsuarioId = usuarioId };
        compra.Preencher(descricao, categoriaId, valor, dataCompra, cartao, hoje, mesFaturaAjustado, quantidadeParcelas,
            permitirDataFutura: false);
        compra.GerarParcelas(cartao, quantidadeParcelas);
        return compra;
    }

    /// <summary>
    /// Gera a ocorrência de uma compra recorrente no <paramref name="mes"/>: compra de 1 parcela com data
    /// <paramref name="data"/>, que pode ser futura (exceção controlada, válida só para ocorrências).
    /// A fatura segue a regra do cartão vigente agora, e o vencimento fica gravado na parcela.
    /// </summary>
    public static Compra CriarOcorrencia(Recorrencia recorrencia, MesDeReferencia mes, DateOnly data, Cartao cartao)
    {
        if (recorrencia.Tipo != TipoRecorrencia.CompraCartao)
            throw new InvalidOperationException("Só recorrência de compra no cartão gera compras.");
        if (recorrencia.CartaoId != cartao.Id) throw new ArgumentException("Cartão diferente do da recorrência.", nameof(cartao));
        if (!cartao.Ativo) throw new InvalidOperationException("Cartão inativo não recebe novas compras.");

        var compra = new Compra
        {
            Id = Guid.NewGuid(), UsuarioId = recorrencia.UsuarioId, RecorrenciaId = recorrencia.Id, MesOcorrencia = mes,
            VeioDeRecorrencia = true,
        };
        compra.Preencher(recorrencia.Descricao, recorrencia.CategoriaId, recorrencia.Valor, data, cartao, data,
            mesFaturaAjustado: null, quantidadeParcelas: 1, permitirDataFutura: true);
        compra.GerarParcelas(cartao, 1);
        return compra;
    }

    /// <summary>
    /// Liga esta compra nova (criada com "Repetir todo mês") à <paramref name="recorrencia"/> como a ocorrência do
    /// <paramref name="mes"/>. Só compra à vista no cartão da recorrência; não fica ajustada manualmente.
    /// </summary>
    public void VincularComoPrimeiraOcorrencia(Recorrencia recorrencia, MesDeReferencia mes)
    {
        if (recorrencia.Tipo != TipoRecorrencia.CompraCartao)
            throw new InvalidOperationException("Só recorrência de compra no cartão gera compras.");
        if (!recorrencia.PertenceA(UsuarioId)) throw new ArgumentException("Recorrência de outro usuário.", nameof(recorrencia));
        if (recorrencia.CartaoId != CartaoId) throw new ArgumentException("Cartão diferente do da recorrência.", nameof(recorrencia));
        if (QuantidadeParcelas != 1) throw new InvalidOperationException("Só compra à vista pode repetir todo mês.");
        if (EhOcorrencia) throw new InvalidOperationException("A compra já é ocorrência de uma recorrência.");
        RecorrenciaId = recorrencia.Id;
        MesOcorrencia = mes;
        AjustadaManualmente = false;
        VeioDeRecorrencia = true;
    }

    /// <summary>
    /// Tira o vínculo com a recorrência: a compra vira um registro normal. <see cref="VeioDeRecorrencia"/> fica.
    /// </summary>
    public void Desvincular()
    {
        RecorrenciaId = null;
        MesOcorrencia = null;
        AjustadaManualmente = false;
    }

    /// <summary>
    /// Uma ocorrência gerada com data futura pode ser editada mantendo essa data; outra data futura, não.
    /// </summary>
    public bool AceitaDataNaEdicao(DateOnly dataCompra, DateOnly hoje) =>
        DataCompraValida(dataCompra, hoje) || (EhOcorrencia && dataCompra == DataCompra);

    /// <summary>
    /// Indica se editar com estes dados geraria as parcelas de novo (o que descarta ajustes manuais de parcela).
    /// </summary>
    public bool RegeneraParcelas(decimal valor, DateOnly dataCompra, Guid cartaoId, MesDeReferencia? mesFaturaAjustado,
        int quantidadeParcelas) =>
        valor != Valor || dataCompra != DataCompra || cartaoId != CartaoId || mesFaturaAjustado != MesFaturaAjustado
        || quantidadeParcelas != QuantidadeParcelas;

    /// <summary>
    /// Substitui todos os campos. <paramref name="mesFaturaAjustado"/> nulo remove o ajuste manual.
    /// As parcelas só são geradas de novo se a data, o cartão, o valor, o número de parcelas ou o ajuste mudarem
    /// (<see cref="RegeneraParcelas"/>); nesse caso, nenhuma parcela pode estar travada.
    /// Um cartão inativo só é aceito se já for o cartão da compra.
    /// </summary>
    public void Alterar(string descricao, Guid categoriaId, decimal valor, DateOnly dataCompra, Cartao cartao,
        DateOnly hoje, MesDeReferencia? mesFaturaAjustado = null, int quantidadeParcelas = 1)
    {
        if (Estornada) throw new InvalidOperationException("Compra estornada não pode ser alterada.");
        if (!cartao.Ativo && cartao.Id != CartaoId)
            throw new InvalidOperationException("Cartão inativo não recebe novas compras.");

        var regenerar = RegeneraParcelas(valor, dataCompra, cartao.Id, mesFaturaAjustado, quantidadeParcelas);
        if (regenerar && TemParcelaTravada)
            throw new InvalidOperationException("Compra com parcela de fatura paga não pode mudar as parcelas.");

        var recalcularPrimeiro = dataCompra != DataCompra || cartao.Id != CartaoId
            || mesFaturaAjustado != MesFaturaAjustado;
        var primeiroAtual = VencimentoFatura;

        var mudou = regenerar || Descricao != descricao.Trim() || CategoriaId != categoriaId;
        var dataFuturaAceita = EhOcorrencia && dataCompra == DataCompra;
        Preencher(descricao, categoriaId, valor, dataCompra, cartao, hoje, mesFaturaAjustado, quantidadeParcelas,
            permitirDataFutura: dataFuturaAceita);
        if (EhOcorrencia && mudou) AjustadaManualmente = true;
        if (regenerar) GerarParcelas(cartao, quantidadeParcelas, recalcularPrimeiro ? null : primeiroAtual);
    }

    /// <summary>
    /// Ajuste manual do valor da parcela <paramref name="numero"/>. A diferença para o valor atual é redistribuída
    /// igualmente entre as parcelas posteriores não travadas (em centavos, com o resto na primeira delas), e a soma
    /// continua igual ao total. Nulo se deu certo; senão, nada muda.
    /// </summary>
    /// <param name="valor">Novo valor, já validado (positivo, até 2 casas): ver <see cref="ValidarValor"/>.</param>
    public ErroAjusteParcela? AjustarParcela(int numero, decimal valor)
    {
        if (Estornada) throw new InvalidOperationException("Compra estornada não pode ser alterada.");
        if (ValidarValor(valor) is { } erroValor) throw new ArgumentException(erroValor.ToString(), nameof(valor));

        var parcela = ObterParcela(numero);
        if (parcela is null) return ErroAjusteParcela.ParcelaNaoEncontrada;
        if (parcela.Travada) return ErroAjusteParcela.ParcelaTravada;

        var posteriores = Parcelas.Where(p => p.Numero > numero && !p.Travada).ToList();
        if (posteriores.Count == 0) return ErroAjusteParcela.SemParcelasPosteriores;

        // Diferença a repassar, em centavos: positiva quando a parcela diminuiu (as outras sobem).
        var diferenca = Parcelamento.EmCentavos(parcela.Valor) - Parcelamento.EmCentavos(valor);
        var basico = diferenca / posteriores.Count; // trunca em direção a zero
        var resto = diferenca - basico * posteriores.Count;

        var novos = posteriores
            .Select((p, i) => Parcelamento.EmCentavos(p.Valor) + basico + (i == 0 ? resto : 0))
            .ToList();
        if (novos.Any(c => c < 1)) return ErroAjusteParcela.RedistribuicaoInvalida;

        parcela.DefinirValor(valor);
        for (var i = 0; i < posteriores.Count; i++) posteriores[i].DefinirValor(Parcelamento.DeCentavos(novos[i]));
        return null;
    }

    public bool PertenceA(string usuarioId) => UsuarioId == usuarioId;

    public static bool DescricaoValida(string? descricao) => !string.IsNullOrWhiteSpace(descricao);

    public static bool DescricaoCabe(string descricao) => descricao.Trim().Length <= TamanhoMaximoDescricao;

    /// <summary>Mesmas regras de valor das receitas e despesas: positivo, até 2 casas e até o máximo.</summary>
    public static ErroValor? ValidarValor(decimal valor) => Receita.ValidarValor(valor);

    /// <summary>A compra pode ser de hoje ou do passado (pela data local do usuário), nunca do futuro.</summary>
    public static bool DataCompraValida(DateOnly dataCompra, DateOnly hoje) => dataCompra <= hoje;

    /// <param name="primeiroVencimento">Vencimento da 1ª parcela a manter; nulo para calcular pelo cartão.</param>
    private void GerarParcelas(Cartao cartao, int quantidade, DateOnly? primeiroVencimento = null)
    {
        var primeiro = primeiroVencimento
            ?? (MesFaturaAjustado is { } mes ? cartao.VencimentoNoMes(mes) : cartao.VencimentoDaFatura(DataCompra));
        var valores = Parcelamento.Dividir(Valor, quantidade);
        var vencimentos = Parcelamento.Vencimentos(primeiro, cartao.DiaVencimento, quantidade);

        _parcelas.Clear();
        for (var i = 0; i < quantidade; i++) _parcelas.Add(new Parcela(i + 1, valores[i], vencimentos[i]));
    }

    private void Preencher(string descricao, Guid categoriaId, decimal valor, DateOnly dataCompra, Cartao cartao,
        DateOnly hoje, MesDeReferencia? mesFaturaAjustado, int quantidadeParcelas, bool permitirDataFutura)
    {
        if (!DescricaoValida(descricao))
            throw new ArgumentException("A descrição da compra é obrigatória.", nameof(descricao));
        if (!DescricaoCabe(descricao))
            throw new ArgumentException("A descrição da compra é longa demais.", nameof(descricao));
        if (categoriaId == Guid.Empty) throw new ArgumentException("A categoria é obrigatória.", nameof(categoriaId));
        if (ValidarValor(valor) is { } erroValor) throw new ArgumentException(erroValor.ToString(), nameof(valor));
        if (Parcelamento.Validar(valor, quantidadeParcelas) is { } erroParcelas)
            throw new ArgumentException(erroParcelas.ToString(), nameof(quantidadeParcelas));
        if (!permitirDataFutura && !DataCompraValida(dataCompra, hoje))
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
