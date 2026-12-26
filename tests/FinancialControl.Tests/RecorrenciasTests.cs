using System.Net;
using System.Net.Http.Json;
using FinancialControl.Web;

namespace FinancialControl.Tests;

/// <summary>
/// Recorrências pela API (US11 parte 1): despesa fixa e compra recorrente no cartão, com as ocorrências reais
/// nas listas, no saldo e nas faturas. O "hoje" é controlado pelo relógio fixo (meio-dia em São Paulo do dia
/// escolhido). Datas, valores e contagens esperados escritos à mão.
/// </summary>
public class RecorrenciasTests : IClassFixture<ApiComRelogioFixo>
{
    private const string SaoPaulo = "America/Sao_Paulo";

    // IDs fixos das categorias padrão (CategoriasPadrao.cs).
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");
    private static readonly Guid Lazer = new("0b6f4b3e-0001-4c3a-9a10-000000000007");

    private readonly ApiComRelogioFixo _factory;

    public RecorrenciasTests(ApiComRelogioFixo factory)
    {
        _factory = factory;
        Hoje("2027-01-05");
    }

    private record IdJson(Guid Id);

    private record RecorrenciaJson(Guid Id, string Tipo, string Descricao, Guid CategoriaId, decimal Valor, int DiaDoMes,
        DateOnly Inicio, DateOnly? Fim, Guid? CartaoId, DateOnly? ProximaOcorrencia);

    private record RecorrenciaSalvaJson(Guid Id, string Tipo, decimal Valor, List<string> MesesPulados, string? Aviso);

    private record DespesaJson(Guid Id, string Descricao, Guid CategoriaId, decimal Valor, DateOnly Vencimento,
        string Status, DateOnly? DataPagamento, Guid? RecorrenciaId, bool AjustadaManualmente);

    private record CompraJson(Guid Id, string Descricao, Guid CategoriaId, decimal Valor, DateOnly DataCompra,
        Guid CartaoId, DateOnly VencimentoFatura, string MesFatura, int QuantidadeParcelas, Guid? RecorrenciaId,
        bool AjustadaManualmente);

    private record SaldoJson(string Mes, decimal TotalDespesas, decimal FaturasCartao, decimal SaldoProjetado,
        decimal SaldoRealizado);

    private record ProblemaJson(string Detail);

    /// <summary>Muda o "hoje" da API: meio-dia (15:00 UTC) em São Paulo do dia informado.</summary>
    private void Hoje(string data)
    {
        var d = DateOnly.Parse(data);
        _factory.Relogio.Agora = new DateTimeOffset(d.Year, d.Month, d.Day, 15, 0, 0, TimeSpan.Zero);
    }

    private static DateOnly D(string data) => DateOnly.Parse(data);

    private async Task<HttpClient> NovoUsuarioAsync()
    {
        var client = await _factory.NovoClienteAsync();
        client.DefaultRequestHeaders.Add(RelogioDoUsuario.Cabecalho, SaoPaulo);
        return client;
    }

    private static async Task<Guid> CartaoAsync(HttpClient client, int fechamento = 10, int vencimento = 17,
        string nome = "Nubank")
    {
        var r = await client.PostAsJsonAsync("/cartoes", new { nome, diaFechamento = fechamento, diaVencimento = vencimento });
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<IdJson>())!.Id;
    }

    private static object CorpoDespesa(decimal? valor = 100.00m, int? dia = 10, string? inicio = "2027-01-10",
        string? fim = null, string descricao = "Internet", Guid? categoriaId = null, string? tipo = "Despesa") =>
        new { tipo, descricao, categoriaId = categoriaId ?? Moradia, valor, diaDoMes = dia, inicio, fim };

    private static object CorpoCompra(Guid? cartaoId, decimal valor = 39.90m, int dia = 15, string inicio = "2027-01-15",
        string? fim = null, string descricao = "Streaming") =>
        new { tipo = "CompraCartao", descricao, categoriaId = Lazer, valor, diaDoMes = dia, inicio, fim, cartaoId };

    private static async Task<RecorrenciaSalvaJson> CriarAsync(HttpClient client, object corpo)
    {
        var r = await client.PostAsJsonAsync("/recorrencias", corpo);
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<RecorrenciaSalvaJson>())!;
    }

    private static async Task<List<DespesaJson>> DespesasAsync(HttpClient client, string? mes = null) =>
        (await client.GetFromJsonAsync<List<DespesaJson>>(mes is null ? "/despesas" : $"/despesas?mes={mes}"))!;

    private static async Task<List<CompraJson>> ComprasAsync(HttpClient client, string? mes = null) =>
        (await client.GetFromJsonAsync<List<CompraJson>>(mes is null ? "/compras" : $"/compras?mes={mes}"))!;

    private static async Task<List<DespesaJson>> OcorrenciasDeDespesaAsync(HttpClient client, Guid recorrenciaId) =>
        (await DespesasAsync(client)).Where(d => d.RecorrenciaId == recorrenciaId).OrderBy(d => d.Vencimento).ToList();

    private static async Task<List<CompraJson>> OcorrenciasDeCompraAsync(HttpClient client, Guid recorrenciaId) =>
        (await ComprasAsync(client)).Where(c => c.RecorrenciaId == recorrenciaId).OrderBy(c => c.DataCompra).ToList();

    private static async Task<SaldoJson> SaldoAsync(HttpClient client, string mes) =>
        (await client.GetFromJsonAsync<SaldoJson>($"/saldo?mes={mes}"))!;

    private static async Task AssertProblemaAsync(HttpResponseMessage r, HttpStatusCode status, string detalhe)
    {
        Assert.Equal(status, r.StatusCode);
        Assert.Equal(detalhe, (await r.Content.ReadFromJsonAsync<ProblemaJson>())!.Detail);
    }

    // ---- Janela e garantia sob demanda ----

    [Fact]
    public async Task Com_hoje_05_01_2027_e_sem_fim_existem_25_ocorrencias_e_garantir_de_novo_nao_cria_nenhuma()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoDespesa(dia: 5, inicio: "2027-01-05"));

        var primeira = await OcorrenciasDeDespesaAsync(client, r.Id);
        var segunda = await OcorrenciasDeDespesaAsync(client, r.Id);
        await SaldoAsync(client, "2027-06");

        var terceira = await OcorrenciasDeDespesaAsync(client, r.Id);
        Assert.Equal(25, primeira.Count);
        Assert.Equal(D("2027-01-05"), primeira[0].Vencimento);
        Assert.Equal(D("2029-01-05"), primeira[^1].Vencimento);
        Assert.Equal(primeira.Select(d => d.Id), segunda.Select(d => d.Id));
        Assert.Equal(primeira.Select(d => d.Id), terceira.Select(d => d.Id));
    }

    [Fact]
    public async Task Mes_alem_da_janela_nao_gera_nada()
    {
        var client = await NovoUsuarioAsync();
        await CriarAsync(client, CorpoDespesa(dia: 5, inicio: "2027-01-05"));

        Assert.Empty(await DespesasAsync(client, "2029-02"));
        Assert.Equal(0.00m, (await SaldoAsync(client, "2029-02")).TotalDespesas);
        Assert.Single(await DespesasAsync(client, "2029-01"));
    }

    [Fact]
    public async Task Quando_o_mes_vira_a_consulta_gera_a_ocorrencia_do_novo_fim_da_janela()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoDespesa(dia: 5, inicio: "2027-01-05"));

        Hoje("2027-02-05");
        var depois = await DespesasAsync(client, "2029-02");

        Assert.Equal([D("2029-02-05")], depois.Select(d => d.Vencimento));
        Assert.Equal(26, (await OcorrenciasDeDespesaAsync(client, r.Id)).Count);
    }

    [Fact]
    public async Task Consultas_ao_mesmo_tempo_nao_duplicam_ocorrencias_nem_dao_erro()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoDespesa(dia: 5, inicio: "2027-01-05"));
        Hoje("2027-03-05"); // a janela passa a ir até 2029-03: faltam 2 ocorrências

        var respostas = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => i % 2 == 0
            ? client.GetAsync("/despesas?mes=2029-03")
            : client.GetAsync("/saldo?mes=2027-03")));

        Assert.All(respostas, resposta => Assert.Equal(HttpStatusCode.OK, resposta.StatusCode));
        var ocorrencias = await OcorrenciasDeDespesaAsync(client, r.Id);
        Assert.Equal(27, ocorrencias.Count);
        Assert.Equal(27, ocorrencias.Select(d => d.Vencimento).Distinct().Count());
    }

    // ---- Datas ----

    [Fact]
    public async Task Dia_31_usa_o_ultimo_dia_dos_meses_curtos()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoDespesa(dia: 31, inicio: "2027-01-31"));

        var datas = (await OcorrenciasDeDespesaAsync(client, r.Id)).Select(d => d.Vencimento).Take(4);

        Assert.Equal([D("2027-01-31"), D("2027-02-28"), D("2027-03-31"), D("2027-04-30")], datas);
    }

    [Fact]
    public async Task Dia_30_com_inicio_30_01_2027_gera_30_01_28_02_e_30_03()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoDespesa(dia: 30, inicio: "2027-01-30"));

        var datas = (await OcorrenciasDeDespesaAsync(client, r.Id)).Select(d => d.Vencimento).Take(3);

        Assert.Equal([D("2027-01-30"), D("2027-02-28"), D("2027-03-30")], datas);
    }

    [Fact]
    public async Task Dia_15_com_inicio_em_20_01_2027_comeca_em_15_02_2027()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoDespesa(dia: 15, inicio: "2027-01-20"));

        Assert.Empty(await DespesasAsync(client, "2027-01"));
        var ocorrencias = await OcorrenciasDeDespesaAsync(client, r.Id);
        Assert.Equal(D("2027-02-15"), ocorrencias[0].Vencimento);
        Assert.Equal(24, ocorrencias.Count); // fevereiro/2027 a janeiro/2029
    }

    [Fact]
    public async Task Fim_em_15_03_2027_inclui_a_ocorrencia_do_proprio_dia_do_fim()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoDespesa(dia: 15, inicio: "2027-01-15", fim: "2027-03-15"));

        var datas = (await OcorrenciasDeDespesaAsync(client, r.Id)).Select(d => d.Vencimento);

        Assert.Equal([D("2027-01-15"), D("2027-02-15"), D("2027-03-15")], datas);
    }

    [Fact]
    public async Task Ocorrencia_de_despesa_nasce_pendente_e_fica_atrasada_depois_do_vencimento()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoDespesa(dia: 10, inicio: "2027-01-10"));

        var janeiro = Assert.Single(await DespesasAsync(client, "2027-01"));
        Assert.Equal(("Internet", 100.00m, "Pendente", r.Id, false),
            (janeiro.Descricao, janeiro.Valor, janeiro.Status, janeiro.RecorrenciaId, janeiro.AjustadaManualmente));

        Hoje("2027-01-11");
        Assert.Equal("Atrasada", Assert.Single(await DespesasAsync(client, "2027-01")).Status);
    }

    // ---- Faturas das compras recorrentes (cartão 10/17, 39,90) ----

    [Fact]
    public async Task Compra_recorrente_dia_5_vence_no_dia_17_do_mesmo_mes()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var r = await CriarAsync(client, CorpoCompra(cartao, dia: 5, inicio: "2027-01-05"));

        var ocorrencias = await OcorrenciasDeCompraAsync(client, r.Id);

        Assert.Equal(25, ocorrencias.Count);
        Assert.Equal((D("2027-01-05"), D("2027-01-17")), (ocorrencias[0].DataCompra, ocorrencias[0].VencimentoFatura));
        Assert.Equal((D("2027-02-05"), D("2027-02-17")), (ocorrencias[1].DataCompra, ocorrencias[1].VencimentoFatura));
        Assert.Equal((39.90m, 1, cartao), (ocorrencias[1].Valor, ocorrencias[1].QuantidadeParcelas, ocorrencias[1].CartaoId));
    }

    [Fact]
    public async Task Compra_recorrente_dia_15_vai_para_a_fatura_do_mes_seguinte()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var r = await CriarAsync(client, CorpoCompra(cartao, dia: 15, inicio: "2027-01-15"));

        var ocorrencias = (await OcorrenciasDeCompraAsync(client, r.Id)).Take(3).Select(c => (c.DataCompra, c.VencimentoFatura));

        Assert.Equal(
            [(D("2027-01-15"), D("2027-02-17")), (D("2027-02-15"), D("2027-03-17")), (D("2027-03-15"), D("2027-04-17"))],
            ocorrencias);
    }

    [Fact]
    public async Task Compra_recorrente_com_vencimento_31_em_fevereiro_vence_em_28_02_2027()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, fechamento: 10, vencimento: 31);
        await CriarAsync(client, CorpoCompra(cartao, dia: 5, inicio: "2027-02-05"));

        var fevereiro = Assert.Single(await ComprasAsync(client, "2027-02"));

        Assert.Equal((D("2027-02-05"), D("2027-02-28")), (fevereiro.DataCompra, fevereiro.VencimentoFatura));
    }

    [Fact]
    public async Task Fatura_do_mes_mostra_a_ocorrencia_da_compra_recorrente()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        await CriarAsync(client, CorpoCompra(cartao, dia: 15, inicio: "2027-01-15"));

        var faturas = await client.GetFromJsonAsync<List<System.Text.Json.JsonElement>>("/faturas?mes=2027-02");

        var fatura = Assert.Single(faturas!);
        Assert.Equal(39.90m, fatura.GetProperty("valor").GetDecimal());
        Assert.Equal("2027-02-17", fatura.GetProperty("vencimento").GetString());
    }

    // ---- Saldo ----

    [Fact]
    public async Task Despesa_fixa_de_100_entra_no_projetado_de_cada_mes()
    {
        var client = await NovoUsuarioAsync();
        await CriarAsync(client, CorpoDespesa(valor: 100.00m, dia: 10, inicio: "2027-01-10"));

        var janeiro = await SaldoAsync(client, "2027-01");
        var fevereiro = await SaldoAsync(client, "2027-02");

        Assert.Equal((-100.00m, 0.00m), (janeiro.SaldoProjetado, janeiro.SaldoRealizado));
        Assert.Equal((-100.00m, 0.00m), (fevereiro.SaldoProjetado, fevereiro.SaldoRealizado));
    }

    [Fact]
    public async Task Compra_recorrente_de_39_90_entra_na_fatura_de_fevereiro_e_nao_na_de_janeiro()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        await CriarAsync(client, CorpoCompra(cartao, valor: 39.90m, dia: 15, inicio: "2027-01-15"));

        var janeiro = await SaldoAsync(client, "2027-01");
        var fevereiro = await SaldoAsync(client, "2027-02");

        Assert.Equal((0.00m, 0.00m), (janeiro.FaturasCartao, janeiro.SaldoProjetado));
        Assert.Equal((39.90m, -39.90m), (fevereiro.FaturasCartao, fevereiro.SaldoProjetado));
    }

    // ---- Edição ----

    /// <summary>
    /// Despesa fixa de 100,00 no dia 10 desde 10/01/2027 (criada em 05/01/2027); hoje passa a 20/03/2027 e a
    /// ocorrência de 10/04/2027 é ajustada à mão para 90,00.
    /// </summary>
    private async Task<(HttpClient Client, Guid Recorrencia)> CenarioDeEdicaoAsync()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoDespesa(valor: 100.00m, dia: 10, inicio: "2027-01-10"));
        Hoje("2027-03-20");
        var abril = Assert.Single(await DespesasAsync(client, "2027-04"));
        var ajuste = await client.PutAsJsonAsync($"/despesas/{abril.Id}",
            new { descricao = "Internet", categoriaId = Moradia, valor = 90.00m, vencimento = "2027-04-10" });
        Assert.Equal(HttpStatusCode.OK, ajuste.StatusCode);
        Assert.True((await ajuste.Content.ReadFromJsonAsync<DespesaJson>())!.AjustadaManualmente);
        return (client, r.Id);
    }

    [Fact]
    public async Task Editar_o_valor_muda_so_as_futuras_e_preserva_a_ajustada_a_mao()
    {
        var (client, id) = await CenarioDeEdicaoAsync();

        var editada = await client.PutAsJsonAsync($"/recorrencias/{id}", CorpoDespesa(valor: 120.00m, dia: 10, inicio: "2027-01-10"));

        Assert.Equal(HttpStatusCode.OK, editada.StatusCode);
        var ocorrencias = await OcorrenciasDeDespesaAsync(client, id);
        Assert.Equal(27, ocorrencias.Count); // janeiro/2027 a março/2029 (janela de 20/03/2027)
        Assert.Equal(
            [(D("2027-01-10"), 100.00m), (D("2027-02-10"), 100.00m), (D("2027-03-10"), 100.00m), (D("2027-04-10"), 90.00m),
                (D("2027-05-10"), 120.00m), (D("2027-06-10"), 120.00m)],
            ocorrencias.Take(6).Select(d => (d.Vencimento, d.Valor)));
        Assert.Equal(23, ocorrencias.Count(d => d.Valor == 120.00m)); // maio/2027 a março/2029
        Assert.Equal((D("2029-03-10"), 120.00m), (ocorrencias[^1].Vencimento, ocorrencias[^1].Valor));
    }

    [Fact]
    public async Task Editar_o_dia_e_a_descricao_regera_so_as_futuras()
    {
        var (client, id) = await CenarioDeEdicaoAsync();

        var editada = await client.PutAsJsonAsync($"/recorrencias/{id}",
            CorpoDespesa(valor: 100.00m, dia: 25, inicio: "2027-01-10", descricao: "Fibra"));

        Assert.Equal(HttpStatusCode.OK, editada.StatusCode);
        var ocorrencias = await OcorrenciasDeDespesaAsync(client, id);
        Assert.Equal(
            [(D("2027-01-10"), "Internet"), (D("2027-02-10"), "Internet"), (D("2027-03-10"), "Internet"),
                (D("2027-04-10"), "Internet"), (D("2027-05-25"), "Fibra")],
            ocorrencias.Take(5).Select(d => (d.Vencimento, d.Descricao)));
    }

    [Fact]
    public async Task Editar_dia_25_para_dia_5_com_hoje_20_03_remove_a_de_marco_sem_recriar_e_a_proxima_e_05_04()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoDespesa(valor: 100.00m, dia: 25, inicio: "2027-01-25"));
        Hoje("2027-03-20");
        Assert.Equal([D("2027-03-25")], (await DespesasAsync(client, "2027-03")).Select(d => d.Vencimento));

        var editada = await client.PutAsJsonAsync($"/recorrencias/{r.Id}", CorpoDespesa(valor: 100.00m, dia: 5, inicio: "2027-01-25"));

        Assert.Equal(HttpStatusCode.OK, editada.StatusCode);
        // As consultas seguintes (que garantem as ocorrências) também não recriam a de março.
        Assert.Empty(await DespesasAsync(client, "2027-03"));
        Assert.Empty(await DespesasAsync(client, "2027-03"));
        Assert.Equal(0.00m, (await SaldoAsync(client, "2027-03")).TotalDespesas);
        var ocorrencias = await OcorrenciasDeDespesaAsync(client, r.Id);
        Assert.Equal([D("2027-01-25"), D("2027-02-25"), D("2027-04-05"), D("2027-05-05")],
            ocorrencias.Take(4).Select(d => d.Vencimento));
        Assert.Equal(26, ocorrencias.Count); // jan e fev/2027 + abril/2027 a março/2029
        var lida = await client.GetFromJsonAsync<RecorrenciaJson>($"/recorrencias/{r.Id}");
        Assert.Equal(D("2027-04-05"), lida!.ProximaOcorrencia);
    }

    [Fact]
    public async Task Editar_para_o_dia_de_hoje_nao_gera_ocorrencia_hoje_e_a_proxima_e_no_mes_seguinte()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoDespesa(valor: 100.00m, dia: 25, inicio: "2027-01-25"));
        Hoje("2027-03-20");

        var editada = await client.PutAsJsonAsync($"/recorrencias/{r.Id}", CorpoDespesa(valor: 100.00m, dia: 20, inicio: "2027-01-25"));

        Assert.Equal(HttpStatusCode.OK, editada.StatusCode);
        Assert.Empty(await DespesasAsync(client, "2027-03"));
        Assert.Equal([D("2027-04-20")], (await DespesasAsync(client, "2027-04")).Select(d => d.Vencimento));
    }

    [Fact]
    public async Task Proxima_ocorrencia_vem_das_ocorrencias_gravadas_e_nao_do_dia_da_regra()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoDespesa(valor: 100.00m, dia: 10, inicio: "2027-01-10"));
        Hoje("2027-01-15");

        // Dia 10 vira 25: pela regra a próxima seria 25/01, mas janeiro já tem a de 10/01 (passado) e não ganha
        // outra; a próxima gravada é 25/02/2027.
        var editada = await client.PutAsJsonAsync($"/recorrencias/{r.Id}", CorpoDespesa(valor: 100.00m, dia: 25, inicio: "2027-01-10"));

        Assert.Equal(D("2027-02-25"), (await editada.Content.ReadFromJsonAsync<RecorrenciaJson>())!.ProximaOcorrencia);
        Assert.Equal(D("2027-02-25"),
            (await client.GetFromJsonAsync<List<RecorrenciaJson>>("/recorrencias"))!.Single().ProximaOcorrencia);
        Assert.Equal([D("2027-01-10"), D("2027-02-25")],
            (await OcorrenciasDeDespesaAsync(client, r.Id)).Take(2).Select(d => d.Vencimento));
    }

    [Fact]
    public async Task Proxima_ocorrencia_depois_de_editar_para_o_dia_de_hoje_e_a_do_mes_seguinte()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoDespesa(valor: 100.00m, dia: 25, inicio: "2027-01-25"));
        Hoje("2027-03-20");

        // Pela regra seria hoje (20/03), mas a edição não gera ocorrência hoje: a próxima gravada é 20/04/2027.
        var editada = await client.PutAsJsonAsync($"/recorrencias/{r.Id}", CorpoDespesa(valor: 100.00m, dia: 20, inicio: "2027-01-25"));

        Assert.Equal(D("2027-04-20"), (await editada.Content.ReadFromJsonAsync<RecorrenciaJson>())!.ProximaOcorrencia);
    }

    [Fact]
    public async Task Editar_com_fim_remove_as_futuras_depois_do_fim()
    {
        var (client, id) = await CenarioDeEdicaoAsync();

        var editada = await client.PutAsJsonAsync($"/recorrencias/{id}",
            CorpoDespesa(valor: 100.00m, dia: 10, inicio: "2027-01-10", fim: "2027-05-31"));

        Assert.Equal(HttpStatusCode.OK, editada.StatusCode);
        // A de abril é ajustada à mão e fica; a de maio é regerada; as depois do fim deixam de existir.
        Assert.Equal([D("2027-01-10"), D("2027-02-10"), D("2027-03-10"), D("2027-04-10"), D("2027-05-10")],
            (await OcorrenciasDeDespesaAsync(client, id)).Select(d => d.Vencimento));
        var lida = await client.GetFromJsonAsync<RecorrenciaJson>($"/recorrencias/{id}");
        Assert.Equal(D("2027-05-31"), lida!.Fim);
    }

    [Fact]
    public async Task Editar_tipo_ou_data_de_inicio_e_recusado()
    {
        var (client, id) = await CenarioDeEdicaoAsync();
        var cartao = await CartaoAsync(client);

        var tipo = await client.PutAsJsonAsync($"/recorrencias/{id}", CorpoCompra(cartao, valor: 100.00m, dia: 10, inicio: "2027-01-10"));
        var inicio = await client.PutAsJsonAsync($"/recorrencias/{id}", CorpoDespesa(inicio: "2027-02-10"));

        await AssertProblemaAsync(tipo, HttpStatusCode.BadRequest, "O tipo da recorrência não pode ser alterado.");
        await AssertProblemaAsync(inicio, HttpStatusCode.BadRequest, "A data de início da recorrência não pode ser alterada.");
    }

    [Fact]
    public async Task Editar_compra_recorrente_trocando_de_cartao_muda_so_as_futuras()
    {
        var client = await NovoUsuarioAsync();
        var antigo = await CartaoAsync(client, 10, 17, "Antigo");
        var novo = await CartaoAsync(client, 20, 27, "Novo");
        var r = await CriarAsync(client, CorpoCompra(antigo, dia: 5, inicio: "2027-01-05"));
        Hoje("2027-02-10");

        var editada = await client.PutAsJsonAsync($"/recorrencias/{r.Id}", CorpoCompra(novo, dia: 5, inicio: "2027-01-05"));

        Assert.Equal(HttpStatusCode.OK, editada.StatusCode);
        var ocorrencias = await OcorrenciasDeCompraAsync(client, r.Id);
        Assert.Equal(
            [(D("2027-01-05"), antigo, D("2027-01-17")), (D("2027-02-05"), antigo, D("2027-02-17")),
                (D("2027-03-05"), novo, D("2027-03-27"))],
            ocorrencias.Take(3).Select(c => (c.DataCompra, c.CartaoId, c.VencimentoFatura)));
    }

    // ---- Exclusão ----

    [Fact]
    public async Task Excluir_remove_as_futuras_inclusive_a_ajustada_e_mantem_o_historico_sem_vinculo()
    {
        var (client, id) = await CenarioDeEdicaoAsync();

        var excluida = await client.DeleteAsync($"/recorrencias/{id}");

        Assert.Equal(HttpStatusCode.NoContent, excluida.StatusCode);
        var despesas = (await DespesasAsync(client)).OrderBy(d => d.Vencimento).ToList();
        Assert.Equal(
            [(D("2027-01-10"), 100.00m, (Guid?)null), (D("2027-02-10"), 100.00m, null), (D("2027-03-10"), 100.00m, null)],
            despesas.Select(d => (d.Vencimento, d.Valor, d.RecorrenciaId)));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/recorrencias/{id}")).StatusCode);
        // Já desvinculadas, as do histórico podem ser excluídas como qualquer despesa.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/despesas/{despesas[0].Id}")).StatusCode);
    }

    [Fact]
    public async Task Excluir_compra_recorrente_mantem_as_compras_de_hoje_e_do_passado()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var r = await CriarAsync(client, CorpoCompra(cartao, dia: 5, inicio: "2027-01-05"));
        Hoje("2027-02-05");

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/recorrencias/{r.Id}")).StatusCode);

        var compras = (await ComprasAsync(client)).OrderBy(c => c.DataCompra).ToList();
        Assert.Equal([(D("2027-01-05"), (Guid?)null), (D("2027-02-05"), null)],
            compras.Select(c => (c.DataCompra, c.RecorrenciaId)));
        Assert.Equal(39.90m, (await SaldoAsync(client, "2027-02")).FaturasCartao);
    }

    // ---- Ocorrências individuais ----

    [Fact]
    public async Task Excluir_ocorrencia_individual_e_recusado_com_409()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        await CriarAsync(client, CorpoDespesa(dia: 10, inicio: "2027-01-10"));
        await CriarAsync(client, CorpoCompra(cartao, dia: 15, inicio: "2027-01-15"));
        var despesa = Assert.Single(await DespesasAsync(client, "2027-01"));
        var compra = Assert.Single(await ComprasAsync(client, "2027-02"));

        await AssertProblemaAsync(await client.DeleteAsync($"/despesas/{despesa.Id}"), HttpStatusCode.Conflict,
            "Exclua ou edite a recorrência.");
        await AssertProblemaAsync(await client.DeleteAsync($"/compras/{compra.Id}"), HttpStatusCode.Conflict,
            "Exclua ou edite a recorrência.");
        Assert.Single(await DespesasAsync(client, "2027-01"));
    }

    [Fact]
    public async Task Marcar_uma_ocorrencia_como_paga_nao_afeta_as_outras()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoDespesa(dia: 2, inicio: "2027-01-02"));
        var janeiro = Assert.Single(await DespesasAsync(client, "2027-01"));

        var paga = await client.PostAsJsonAsync($"/despesas/{janeiro.Id}/pagamento", new { dataPagamento = "2027-01-03" });

        Assert.Equal(HttpStatusCode.OK, paga.StatusCode);
        var ocorrencias = await OcorrenciasDeDespesaAsync(client, r.Id);
        Assert.Equal(("Paga", D("2027-01-03")), (ocorrencias[0].Status, ocorrencias[0].DataPagamento!.Value));
        Assert.All(ocorrencias.Skip(1), d => Assert.Equal("Pendente", d.Status));
        Assert.Equal(-100.00m, (await SaldoAsync(client, "2027-01")).SaldoRealizado);
        Assert.Equal(0.00m, (await SaldoAsync(client, "2027-02")).SaldoRealizado);
    }

    [Fact]
    public async Task Editar_ocorrencia_futura_de_compra_mantendo_a_data_e_aceito_e_a_marca_como_ajustada()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        await CriarAsync(client, CorpoCompra(cartao, dia: 15, inicio: "2027-01-15"));
        var marco = (await ComprasAsync(client, "2027-04")).Single();

        var editada = await client.PutAsJsonAsync($"/compras/{marco.Id}", new
        {
            descricao = "Streaming família", categoriaId = Lazer, valor = 55.90m, dataCompra = "2027-03-15", cartaoId = cartao,
        });
        var outraData = await client.PutAsJsonAsync($"/compras/{marco.Id}", new
        {
            descricao = "Streaming família", categoriaId = Lazer, valor = 55.90m, dataCompra = "2027-03-16", cartaoId = cartao,
        });

        Assert.Equal(HttpStatusCode.OK, editada.StatusCode);
        var compra = (await editada.Content.ReadFromJsonAsync<CompraJson>())!;
        Assert.Equal((55.90m, true, D("2027-04-17")), (compra.Valor, compra.AjustadaManualmente, compra.VencimentoFatura));
        await AssertProblemaAsync(outraData, HttpStatusCode.BadRequest, "A data da compra não pode ser futura.");
    }

    // ---- Cartão ----

    [Fact]
    public async Task Cartao_desativado_depois_nao_gera_mais_ocorrencias_e_mantem_as_existentes()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var r = await CriarAsync(client, CorpoCompra(cartao, dia: 5, inicio: "2027-01-05"));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/cartoes/{cartao}/inativar", null)).StatusCode);

        Hoje("2027-02-05");
        var ocorrencias = await OcorrenciasDeCompraAsync(client, r.Id);

        Assert.Equal(25, ocorrencias.Count);
        Assert.Equal(D("2029-01-05"), ocorrencias[^1].DataCompra);
        Assert.Empty(await ComprasAsync(client, "2029-02"));
    }

    [Fact]
    public async Task Cartao_inativo_ou_de_outro_usuario_na_criacao_da_400()
    {
        var client = await NovoUsuarioAsync();
        var outro = await NovoUsuarioAsync();
        var inativo = await CartaoAsync(client);
        await client.PostAsync($"/cartoes/{inativo}/inativar", null);
        var deOutro = await CartaoAsync(outro);

        await AssertProblemaAsync(await client.PostAsJsonAsync("/recorrencias", CorpoCompra(inativo)),
            HttpStatusCode.BadRequest, "Este cartão está inativo e não aceita novas compras.");
        await AssertProblemaAsync(await client.PostAsJsonAsync("/recorrencias", CorpoCompra(deOutro)),
            HttpStatusCode.BadRequest, "Cartão inválido: escolha um dos seus cartões.");
        await AssertProblemaAsync(await client.PostAsJsonAsync("/recorrencias", CorpoCompra(null)),
            HttpStatusCode.BadRequest, "Informe o cartão da compra recorrente.");
        Assert.Empty((await client.GetFromJsonAsync<List<RecorrenciaJson>>("/recorrencias"))!);
    }

    [Fact]
    public async Task Ocorrencia_que_cairia_em_fatura_paga_e_pulada_com_aviso()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var avulsa = await client.PostAsJsonAsync("/compras", new
        {
            descricao = "Livro", categoriaId = Lazer, valor = 40.00m, dataCompra = "2027-01-04", cartaoId = cartao,
        });
        Assert.Equal(HttpStatusCode.Created, avulsa.StatusCode);
        Hoje("2027-01-12"); // a fatura de janeiro (fecha 10/01, vence 17/01) já fechou
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync($"/faturas/{cartao}/2027-01/pagamento", new { })).StatusCode);

        var resposta = await client.PostAsJsonAsync("/recorrencias", CorpoCompra(cartao, dia: 5, inicio: "2027-01-05"));

        Assert.Equal(HttpStatusCode.Created, resposta.StatusCode);
        var r = (await resposta.Content.ReadFromJsonAsync<RecorrenciaSalvaJson>())!;
        Assert.Equal(["2027-01"], r.MesesPulados);
        Assert.Equal("Algumas ocorrências não foram geradas porque cairiam numa fatura já paga deste cartão: 2027-01.",
            r.Aviso);
        var ocorrencias = await OcorrenciasDeCompraAsync(client, r.Id);
        Assert.Equal(24, ocorrencias.Count); // fevereiro/2027 a janeiro/2029
        Assert.Equal(D("2027-02-05"), ocorrencias[0].DataCompra);
        Assert.Equal(40.00m, (await SaldoAsync(client, "2027-01")).FaturasCartao);
    }

    [Fact]
    public async Task Recorrencia_sem_meses_pulados_nao_traz_aviso()
    {
        var client = await NovoUsuarioAsync();

        var r = await CriarAsync(client, CorpoDespesa());

        Assert.Empty(r.MesesPulados);
        Assert.Null(r.Aviso);
    }

    // ---- Validações ----

    public static TheoryData<object, string> CorposInvalidos() => new()
    {
        { CorpoDespesa(inicio: "2026-12-31"), "A data de início não pode ser anterior ao mês atual." },
        { CorpoDespesa(inicio: null), "Informe a data de início." },
        { CorpoDespesa(inicio: "2027-01-10", fim: "2027-01-09"), "A data de fim não pode ser anterior à data de início." },
        { CorpoDespesa(dia: 0), "O dia do mês vai de 1 a 31." },
        { CorpoDespesa(dia: 32), "O dia do mês vai de 1 a 31." },
        { CorpoDespesa(dia: null), "Informe o dia do mês." },
        { CorpoDespesa(valor: 0m), "O valor deve ser maior que zero." },
        { CorpoDespesa(valor: -1m), "O valor deve ser maior que zero." },
        { CorpoDespesa(valor: 10.001m), "O valor deve ter no máximo 2 casas decimais." },
        { CorpoDespesa(valor: null), "Informe o valor da recorrência." },
        { CorpoDespesa(descricao: "  "), "Informe a descrição da recorrência." },
        { CorpoDespesa(descricao: new string('x', 201)), "A descrição deve ter no máximo 200 caracteres." },
        { CorpoDespesa(categoriaId: Salario), "Categoria inválida: escolha uma categoria de despesa." },
        { CorpoDespesa(categoriaId: Guid.NewGuid()), "Categoria inválida: escolha uma categoria de despesa." },
        { CorpoDespesa(tipo: null), "Informe o tipo da recorrência: Despesa, CompraCartao ou Receita." },
        { CorpoDespesa(tipo: "Mensal"), "Tipo inválido. Use Despesa, CompraCartao ou Receita." },
        { CorpoDespesa(tipo: "2"), "Tipo inválido. Use Despesa, CompraCartao ou Receita." },
        // Receita fixa passou a ser aceita (US11 parte 2), mas só com categoria de receita.
        { CorpoDespesa(tipo: "Receita", categoriaId: Moradia), "Categoria inválida: escolha uma categoria de receita." },
    };

    [Theory]
    [MemberData(nameof(CorposInvalidos))]
    public async Task Dados_invalidos_dao_400_com_mensagem_e_nao_criam_nada(object corpo, string mensagem)
    {
        var client = await NovoUsuarioAsync();

        await AssertProblemaAsync(await client.PostAsJsonAsync("/recorrencias", corpo), HttpStatusCode.BadRequest, mensagem);

        Assert.Empty((await client.GetFromJsonAsync<List<RecorrenciaJson>>("/recorrencias"))!);
        Assert.Empty(await DespesasAsync(client));
    }

    [Fact]
    public async Task Inicio_no_primeiro_dia_do_mes_atual_e_aceito_no_fuso_do_usuario()
    {
        // 01/01/2027 01:30 UTC ainda é 31/12/2026 em São Paulo: o mês atual do usuário é dezembro.
        _factory.Relogio.Agora = new DateTimeOffset(2027, 1, 1, 1, 30, 0, TimeSpan.Zero);
        var client = await NovoUsuarioAsync();

        var r = await client.PostAsJsonAsync("/recorrencias", CorpoDespesa(dia: 1, inicio: "2026-12-01"));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
    }

    // ---- Listagem, isolamento e autenticação ----

    [Fact]
    public async Task Lista_mostra_os_campos_e_a_proxima_ocorrencia()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        await CriarAsync(client, CorpoDespesa(valor: 100.00m, dia: 10, inicio: "2027-01-10", fim: "2027-12-10"));
        await CriarAsync(client, CorpoCompra(cartao, valor: 39.90m, dia: 15, inicio: "2027-01-15"));

        var lista = (await client.GetFromJsonAsync<List<RecorrenciaJson>>("/recorrencias"))!;

        Assert.Equal(
            [
                ("Despesa", "Internet", 100.00m, 10, D("2027-01-10"), (DateOnly?)D("2027-12-10"), (Guid?)null, (DateOnly?)D("2027-01-10")),
                ("CompraCartao", "Streaming", 39.90m, 15, D("2027-01-15"), null, cartao, D("2027-01-15")),
            ],
            lista.Select(r => (r.Tipo, r.Descricao, r.Valor, r.DiaDoMes, r.Inicio, r.Fim, r.CartaoId, r.ProximaOcorrencia)));

        Hoje("2027-03-20");
        var depois = (await client.GetFromJsonAsync<List<RecorrenciaJson>>("/recorrencias"))!;
        Assert.Equal([D("2027-04-10"), D("2027-04-15")], depois.Select(r => r.ProximaOcorrencia!.Value));
    }

    [Fact]
    public async Task Recorrencia_de_outro_usuario_da_404_e_nao_muda()
    {
        var dono = await NovoUsuarioAsync();
        var outro = await NovoUsuarioAsync();
        var r = await CriarAsync(dono, CorpoDespesa());

        Assert.Equal(HttpStatusCode.NotFound, (await outro.GetAsync($"/recorrencias/{r.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await outro.PutAsJsonAsync($"/recorrencias/{r.Id}", CorpoDespesa(valor: 1m))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outro.DeleteAsync($"/recorrencias/{r.Id}")).StatusCode);

        Assert.Empty((await outro.GetFromJsonAsync<List<RecorrenciaJson>>("/recorrencias"))!);
        Assert.Empty(await DespesasAsync(outro));
        Assert.Equal(100.00m, (await dono.GetFromJsonAsync<RecorrenciaJson>($"/recorrencias/{r.Id}"))!.Valor);
        Assert.Equal(25, (await OcorrenciasDeDespesaAsync(dono, r.Id)).Count);
    }

    [Fact]
    public async Task Sem_login_da_401()
    {
        var anonimo = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync("/recorrencias")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.PostAsJsonAsync("/recorrencias", CorpoDespesa())).StatusCode);
    }

    [Fact]
    public async Task Fuso_invalido_da_400()
    {
        var client = await _factory.NovoClienteAsync();
        client.DefaultRequestHeaders.Add(RelogioDoUsuario.Cabecalho, "Fuso/Inexistente");

        await AssertProblemaAsync(await client.PostAsJsonAsync("/recorrencias", CorpoDespesa()), HttpStatusCode.BadRequest,
            $"Fuso horário inválido no cabeçalho {RelogioDoUsuario.Cabecalho}.");
    }

    [Fact]
    public async Task Categoria_e_cartao_usados_por_recorrencia_nao_podem_ser_excluidos()
    {
        var client = await NovoUsuarioAsync();
        var categoria = await client.PostAsJsonAsync("/categorias", new { nome = "Assinaturas", tipo = "Despesa" });
        var categoriaId = (await categoria.Content.ReadFromJsonAsync<IdJson>())!.Id;
        var cartao = await CartaoAsync(client);
        // Início além da janela: nenhuma ocorrência é gerada, só a recorrência usa a categoria e o cartão.
        await CriarAsync(client, CorpoDespesa(categoriaId: categoriaId, dia: 10, inicio: "2030-01-10"));
        await CriarAsync(client, CorpoCompra(cartao, dia: 10, inicio: "2030-01-10"));
        Assert.Empty(await DespesasAsync(client));
        Assert.Empty(await ComprasAsync(client));

        await AssertProblemaAsync(await client.DeleteAsync($"/categorias/{categoriaId}"), HttpStatusCode.Conflict,
            "Esta categoria está em uso e não pode ser excluída.");
        await AssertProblemaAsync(await client.DeleteAsync($"/cartoes/{cartao}"), HttpStatusCode.Conflict,
            "Este cartão tem recorrências e não pode ser excluído. Exclua as recorrências ou inative o cartão.");
    }
}
