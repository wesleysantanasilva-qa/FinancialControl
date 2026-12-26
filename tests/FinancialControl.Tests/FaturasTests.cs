using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FinancialControl.Web;

namespace FinancialControl.Tests;

/// <summary>
/// Faturas do cartão pela API (US09): listar, pagar, desfazer, efeito nas parcelas e no saldo.
/// O "hoje" é controlado pelo relógio fixo (meio-dia em São Paulo do dia escolhido).
/// Valores, datas e situações esperados escritos à mão.
/// </summary>
public class FaturasTests : IClassFixture<ApiComRelogioFixo>
{
    private const string SaoPaulo = "America/Sao_Paulo";

    // IDs fixos das categorias padrão (CategoriasPadrao.cs).
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");
    private static readonly Guid Alimentacao = new("0b6f4b3e-0001-4c3a-9a10-000000000004");

    private readonly ApiComRelogioFixo _factory;

    public FaturasTests(ApiComRelogioFixo factory)
    {
        _factory = factory;
        Hoje("2026-12-26");
    }

    private record ParcelaJson(Guid CompraId, string Descricao, int Numero, int TotalParcelas, decimal Valor,
        DateOnly DataCompra);

    private record FaturaJson(Guid CartaoId, string CartaoNome, bool CartaoAtivo, string Mes, DateOnly Fechamento,
        DateOnly Vencimento, decimal Valor, string Situacao, DateOnly? DataPagamento, bool PodePagar,
        bool PodeDesfazerPagamento, List<ParcelaJson> Parcelas);

    private record ParcelaDaCompraJson(int Numero, decimal Valor, DateOnly Vencimento, bool Travada, bool PodeAjustar);

    private record CompraJson(Guid Id, string Descricao, decimal Valor, List<ParcelaDaCompraJson> Parcelas);

    private record SaldoJson(string Mes, decimal FaturasCartao, decimal FaturasPagas, decimal SaldoProjetado,
        decimal SaldoRealizado);

    private record IdJson(Guid Id);

    /// <summary>Muda o "hoje" da API: meio-dia (15:00 UTC) em São Paulo do dia informado.</summary>
    private void Hoje(string data)
    {
        var d = DateOnly.Parse(data);
        _factory.Relogio.Agora = new DateTimeOffset(d.Year, d.Month, d.Day, 15, 0, 0, TimeSpan.Zero);
    }

    private async Task<HttpClient> NovoUsuarioAsync()
    {
        var client = await _factory.NovoClienteAsync();
        client.DefaultRequestHeaders.Add(RelogioDoUsuario.Cabecalho, SaoPaulo);
        return client;
    }

    private static async Task<Guid> CartaoAsync(HttpClient client, int fechamento, int vencimento, string nome = "Cartão A")
    {
        var r = await client.PostAsJsonAsync("/cartoes", new { nome, diaFechamento = fechamento, diaVencimento = vencimento });
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<IdJson>())!.Id;
    }

    private static object CorpoCompra(Guid cartaoId, decimal valor = 250.00m, int quantidadeParcelas = 3,
        string dataCompra = "2026-12-09", string? mesFatura = null, string descricao = "Geladeira",
        Guid? categoriaId = null) =>
        new { descricao, categoriaId = categoriaId ?? Alimentacao, valor, dataCompra, cartaoId, mesFatura, quantidadeParcelas };

    private static async Task<Guid> CompraAsync(HttpClient client, object corpo)
    {
        var r = await client.PostAsJsonAsync("/compras", corpo);
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<IdJson>())!.Id;
    }

    /// <summary>Cartão A (10, 17) com a compra de 250,00 em 3x em 09/12/2026.</summary>
    private static async Task<(Guid Cartao, Guid Compra)> CenarioBaseAsync(HttpClient client)
    {
        var cartao = await CartaoAsync(client, 10, 17);
        return (cartao, await CompraAsync(client, CorpoCompra(cartao)));
    }

    private static async Task<List<FaturaJson>> FaturasAsync(HttpClient client, string mes, Guid? cartaoId = null)
    {
        var r = await client.GetAsync(cartaoId is null ? $"/faturas?mes={mes}" : $"/faturas?mes={mes}&cartaoId={cartaoId}");
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<List<FaturaJson>>())!;
    }

    private static async Task<FaturaJson> FaturaAsync(HttpClient client, string mes, Guid cartaoId) =>
        Assert.Single(await FaturasAsync(client, mes, cartaoId));

    private static Task<HttpResponseMessage> PagarAsync(HttpClient client, Guid cartaoId, string mes,
        string? dataPagamento = null) =>
        client.PostAsJsonAsync($"/faturas/{cartaoId}/{mes}/pagamento", new { dataPagamento });

    private static async Task<FaturaJson> PagarOkAsync(HttpClient client, Guid cartaoId, string mes,
        string? dataPagamento = null)
    {
        var r = await PagarAsync(client, cartaoId, mes, dataPagamento);
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<FaturaJson>())!;
    }

    private static Task<HttpResponseMessage> DesfazerAsync(HttpClient client, Guid cartaoId, string mes) =>
        client.DeleteAsync($"/faturas/{cartaoId}/{mes}/pagamento");

    private static async Task<CompraJson> CompraPorIdAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<CompraJson>($"/compras/{id}"))!;

    private static async Task<bool[]> TravadasAsync(HttpClient client, Guid compraId) =>
        (await CompraPorIdAsync(client, compraId)).Parcelas.Select(p => p.Travada).ToArray();

    private static async Task<SaldoJson> SaldoAsync(HttpClient client, string mes) =>
        (await client.GetFromJsonAsync<SaldoJson>($"/saldo?mes={mes}"))!;

    private static async Task AssertErroAsync(HttpResponseMessage response, HttpStatusCode status, string detalhe)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(detalhe, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
    }

    // ---- Listar ----

    [Fact]
    public async Task Lista_as_tres_faturas_do_cenario_base_com_datas_valor_situacao_e_parcelas()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, compra) = await CenarioBaseAsync(client);

        var dez = await FaturasAsync(client, "2026-12");
        var jan = await FaturaAsync(client, "2027-01", cartao);
        var fev = await FaturaAsync(client, "2027-02", cartao);

        Assert.Equal(
            [
                new FaturaJson(cartao, "Cartão A", true, "2026-12", new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 17),
                    83.34m, "Atrasada", null, PodePagar: true, PodeDesfazerPagamento: false, null!),
            ],
            dez.Select(f => f with { Parcelas = null! }));
        Assert.Equal([new ParcelaJson(compra, "Geladeira", 1, 3, 83.34m, new DateOnly(2026, 12, 9))], dez[0].Parcelas);

        Assert.Equal(("2027-01", new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 17), 83.33m, "Aberta", false),
            (jan.Mes, jan.Fechamento, jan.Vencimento, jan.Valor, jan.Situacao, jan.PodePagar));
        Assert.Equal([new ParcelaJson(compra, "Geladeira", 2, 3, 83.33m, new DateOnly(2026, 12, 9))], jan.Parcelas);
        Assert.Equal(("2027-02", new DateOnly(2027, 2, 10), new DateOnly(2027, 2, 17), 83.33m, "Aberta", false),
            (fev.Mes, fev.Fechamento, fev.Vencimento, fev.Valor, fev.Situacao, fev.PodePagar));
        Assert.Equal(3, fev.Parcelas.Single().Numero);
    }

    [Theory]
    [InlineData("2026-12-09", "Aberta", false)]
    [InlineData("2026-12-10", "Fechada", true)]  // dia do fechamento
    [InlineData("2026-12-12", "Fechada", true)]
    [InlineData("2026-12-17", "Fechada", true)]  // dia do vencimento: ainda não atrasada
    [InlineData("2026-12-18", "Atrasada", true)]
    [InlineData("2026-12-26", "Atrasada", true)]
    public async Task Situacao_da_fatura_de_dezembro_depende_de_hoje(string hoje, string situacao, bool podePagar)
    {
        var client = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(client);

        Hoje(hoje);
        var dez = await FaturaAsync(client, "2026-12", cartao);

        Assert.Equal((situacao, podePagar), (dez.Situacao, dez.PodePagar));
    }

    [Theory]
    [InlineData("2026-12-24", "Aberta")]
    [InlineData("2026-12-26", "Fechada")]
    [InlineData("2027-01-06", "Atrasada")]
    public async Task Cartao_B_fatura_de_janeiro_fecha_em_25_12_e_vence_em_05_01(string hoje, string situacao)
    {
        Hoje("2026-12-24");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 25, 5, "Cartão B");
        await CompraAsync(client, CorpoCompra(cartao, 90.00m, 3, "2026-12-20", descricao: "Mercado"));

        Hoje(hoje);
        var jan = await FaturaAsync(client, "2027-01", cartao);

        Assert.Equal((new DateOnly(2026, 12, 25), new DateOnly(2027, 1, 5), 30.00m, situacao),
            (jan.Fechamento, jan.Vencimento, jan.Valor, jan.Situacao));
        Assert.Equal(30.00m, (await FaturaAsync(client, "2027-02", cartao)).Valor);
        Assert.Equal(new DateOnly(2027, 3, 5), (await FaturaAsync(client, "2027-03", cartao)).Vencimento);
    }

    [Fact]
    public async Task Cartao_B_fatura_fechada_em_26_12_pode_ser_paga()
    {
        Hoje("2026-12-24");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 25, 5, "Cartão B");
        var compra = await CompraAsync(client, CorpoCompra(cartao, 90.00m, 3, "2026-12-20"));

        Hoje("2026-12-26");
        var paga = await PagarOkAsync(client, cartao, "2027-01");

        Assert.Equal(("Paga", new DateOnly(2026, 12, 26)), (paga.Situacao, paga.DataPagamento));
        Assert.Equal(new[] { true, false, false }, await TravadasAsync(client, compra));
    }

    [Fact]
    public async Task Cartao_C_fechamento_31_cai_no_ultimo_dia_de_fevereiro()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 31, 10, "Cartão C");
        await CompraAsync(client, CorpoCompra(cartao, 50.00m, 1, "2026-12-26", mesFatura: "2027-03"));

        var mar = await FaturaAsync(client, "2027-03", cartao);

        Assert.Equal((new DateOnly(2027, 2, 28), new DateOnly(2027, 3, 10)), (mar.Fechamento, mar.Vencimento));
    }

    [Fact]
    public async Task Cartao_D_vencimento_31_em_fevereiro_vence_em_28_e_fecha_em_10()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 31, "Cartão D");
        await CompraAsync(client, CorpoCompra(cartao, 50.00m, 1, "2026-12-26", mesFatura: "2027-02"));

        var fev = await FaturaAsync(client, "2027-02", cartao);

        Assert.Equal((new DateOnly(2027, 2, 10), new DateOnly(2027, 2, 28)), (fev.Fechamento, fev.Vencimento));
    }

    [Fact]
    public async Task Fatura_sem_parcelas_nao_aparece()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(client);
        await CartaoAsync(client, 5, 12, "Cartão sem compras");

        Assert.Empty(await FaturasAsync(client, "2026-11"));
        Assert.Empty(await FaturasAsync(client, "2027-03"));
        Assert.Equal([cartao], (await FaturasAsync(client, "2026-12")).Select(f => f.CartaoId));
    }

    [Fact]
    public async Task Varios_cartoes_no_mes_aparecem_em_ordem_de_nome_e_o_filtro_traz_so_um()
    {
        var client = await NovoUsuarioAsync();
        var zeta = await CartaoAsync(client, 10, 17, "Zeta");
        var alfa = await CartaoAsync(client, 10, 17, "Alfa");
        await CompraAsync(client, CorpoCompra(zeta, 10.00m, 1));
        await CompraAsync(client, CorpoCompra(alfa, 20.00m, 1));

        var todas = await FaturasAsync(client, "2026-12");

        Assert.Equal([("Alfa", 20.00m), ("Zeta", 10.00m)], todas.Select(f => (f.CartaoNome, f.Valor)));
        Assert.Equal("Zeta", (await FaturaAsync(client, "2026-12", zeta)).CartaoNome);
    }

    [Fact]
    public async Task Sem_mes_retorna_400()
    {
        var client = await NovoUsuarioAsync();

        await AssertErroAsync(await client.GetAsync("/faturas"), HttpStatusCode.BadRequest,
            "Informe o mês da fatura (formato AAAA-MM).");
        await AssertErroAsync(await client.GetAsync("/faturas?mes="), HttpStatusCode.BadRequest,
            "Informe o mês da fatura (formato AAAA-MM).");
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("2026-1")]
    [InlineData("12-2026")]
    [InlineData("abc")]
    public async Task Mes_invalido_retorna_400(string mes)
    {
        var client = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(client);

        await AssertErroAsync(await client.GetAsync($"/faturas?mes={mes}"), HttpStatusCode.BadRequest,
            "Mês inválido. Use o formato AAAA-MM.");
        await AssertErroAsync(await PagarAsync(client, cartao, mes), HttpStatusCode.BadRequest,
            "Mês inválido. Use o formato AAAA-MM.");
        await AssertErroAsync(await DesfazerAsync(client, cartao, mes), HttpStatusCode.BadRequest,
            "Mês inválido. Use o formato AAAA-MM.");
    }

    [Fact]
    public async Task Filtro_por_cartao_invalido_retorna_400_e_inexistente_404()
    {
        var client = await NovoUsuarioAsync();

        await AssertErroAsync(await client.GetAsync("/faturas?mes=2026-12&cartaoId=abc"), HttpStatusCode.BadRequest,
            "Cartão inválido.");
        await AssertErroAsync(await client.GetAsync($"/faturas?mes=2026-12&cartaoId={Guid.NewGuid()}"),
            HttpStatusCode.NotFound, "Cartão não encontrado.");
    }

    [Fact]
    public async Task Fuso_invalido_retorna_400()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(client);
        client.DefaultRequestHeaders.Remove(RelogioDoUsuario.Cabecalho);
        client.DefaultRequestHeaders.Add(RelogioDoUsuario.Cabecalho, "Fuso/Inexistente");

        var detalhe = $"Fuso horário inválido no cabeçalho {RelogioDoUsuario.Cabecalho}.";
        await AssertErroAsync(await client.GetAsync("/faturas?mes=2026-12"), HttpStatusCode.BadRequest, detalhe);
        await AssertErroAsync(await PagarAsync(client, cartao, "2026-12"), HttpStatusCode.BadRequest, detalhe);
        await AssertErroAsync(await DesfazerAsync(client, cartao, "2026-12"), HttpStatusCode.BadRequest, detalhe);
    }

    [Fact]
    public async Task Sem_login_retorna_401()
    {
        var client = _factory.CreateClient();
        var cartao = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/faturas?mes=2026-12")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PagarAsync(client, cartao, "2026-12")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await DesfazerAsync(client, cartao, "2026-12")).StatusCode);
    }

    // ---- Pagar e desfazer ----

    [Fact]
    public async Task Pagar_dezembro_em_26_12_trava_so_a_parcela_dela()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, compra) = await CenarioBaseAsync(client);

        var paga = await PagarOkAsync(client, cartao, "2026-12", "2026-12-26");

        Assert.Equal(("Paga", new DateOnly(2026, 12, 26), 83.34m, false, true),
            (paga.Situacao, paga.DataPagamento, paga.Valor, paga.PodePagar, paga.PodeDesfazerPagamento));
        Assert.Equal(new[] { true, false, false }, await TravadasAsync(client, compra));
        Assert.Equal("Paga", (await FaturaAsync(client, "2026-12", cartao)).Situacao);
        Assert.Equal("Aberta", (await FaturaAsync(client, "2027-01", cartao)).Situacao);
    }

    [Fact]
    public async Task Pagar_sem_data_usa_hoje()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(client);

        Hoje("2026-12-12");
        var r = await client.PostAsync($"/faturas/{cartao}/2026-12/pagamento", null);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(new DateOnly(2026, 12, 12), (await r.Content.ReadFromJsonAsync<FaturaJson>())!.DataPagamento);
    }

    [Fact]
    public async Task Pagar_com_data_passada_grava_a_data_informada()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(client);

        var paga = await PagarOkAsync(client, cartao, "2026-12", "2026-12-15");

        Assert.Equal(new DateOnly(2026, 12, 15), paga.DataPagamento);
    }

    [Fact]
    public async Task Pagar_de_novo_retorna_409()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(client);
        await PagarOkAsync(client, cartao, "2026-12");

        await AssertErroAsync(await PagarAsync(client, cartao, "2026-12"), HttpStatusCode.Conflict,
            "Esta fatura já está paga.");
    }

    [Fact]
    public async Task Desfazer_destrava_a_parcela_e_a_fatura_volta_a_atrasada()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, compra) = await CenarioBaseAsync(client);
        await PagarOkAsync(client, cartao, "2026-12");

        var r = await DesfazerAsync(client, cartao, "2026-12");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var fatura = (await r.Content.ReadFromJsonAsync<FaturaJson>())!;
        Assert.Equal(("Atrasada", (DateOnly?)null, true, false),
            (fatura.Situacao, fatura.DataPagamento, fatura.PodePagar, fatura.PodeDesfazerPagamento));
        Assert.Equal(new[] { false, false, false }, await TravadasAsync(client, compra));
        Assert.Equal("Atrasada", (await FaturaAsync(client, "2026-12", cartao)).Situacao);
    }

    [Fact]
    public async Task Depois_de_desfazer_a_fatura_pode_ser_paga_de_novo()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, compra) = await CenarioBaseAsync(client);
        await PagarOkAsync(client, cartao, "2026-12", "2026-12-20");
        Assert.Equal(HttpStatusCode.OK, (await DesfazerAsync(client, cartao, "2026-12")).StatusCode);

        var paga = await PagarOkAsync(client, cartao, "2026-12", "2026-12-26");

        Assert.Equal(new DateOnly(2026, 12, 26), paga.DataPagamento);
        Assert.Equal(new[] { true, false, false }, await TravadasAsync(client, compra));
    }

    [Fact]
    public async Task Desfazer_fatura_nao_paga_retorna_409()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(client);

        await AssertErroAsync(await DesfazerAsync(client, cartao, "2026-12"), HttpStatusCode.Conflict,
            "Esta fatura não está paga: não há pagamento para desfazer.");
    }

    [Fact]
    public async Task Pagar_janeiro_aberta_em_26_12_retorna_409_e_nao_trava_nada()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, compra) = await CenarioBaseAsync(client);

        await AssertErroAsync(await PagarAsync(client, cartao, "2027-01"), HttpStatusCode.Conflict,
            "Esta fatura ainda está aberta e recebe compras. Ela só pode ser paga a partir do dia do fechamento.");
        Assert.Equal(new[] { false, false, false }, await TravadasAsync(client, compra));
        Assert.Equal("Aberta", (await FaturaAsync(client, "2027-01", cartao)).Situacao);
    }

    [Fact]
    public async Task Pagar_dezembro_ainda_aberta_em_09_12_retorna_409()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(client);

        Hoje("2026-12-09");

        Assert.Equal(HttpStatusCode.Conflict, (await PagarAsync(client, cartao, "2026-12", "2026-12-09")).StatusCode);
    }

    [Fact]
    public async Task Data_de_pagamento_futura_retorna_400()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, compra) = await CenarioBaseAsync(client);

        await AssertErroAsync(await PagarAsync(client, cartao, "2026-12", "2026-12-27"), HttpStatusCode.BadRequest,
            "A data do pagamento não pode ser futura.");
        Assert.Equal(new[] { false, false, false }, await TravadasAsync(client, compra));
    }

    [Fact]
    public async Task Pagar_ou_desfazer_mes_sem_fatura_retorna_404()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(client);

        await AssertErroAsync(await PagarAsync(client, cartao, "2026-11"), HttpStatusCode.NotFound,
            "Este cartão não tem fatura neste mês.");
        await AssertErroAsync(await DesfazerAsync(client, cartao, "2026-11"), HttpStatusCode.NotFound,
            "Este cartão não tem fatura neste mês.");
    }

    [Fact]
    public async Task Pagar_cartao_inexistente_retorna_404()
    {
        var client = await NovoUsuarioAsync();

        await AssertErroAsync(await PagarAsync(client, Guid.NewGuid(), "2026-12"), HttpStatusCode.NotFound,
            "Cartão não encontrado.");
    }

    [Fact]
    public async Task Fatura_de_cartao_inativo_aparece_e_pode_ser_paga()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/cartoes/{cartao}/inativar", null)).StatusCode);

        var dez = await FaturaAsync(client, "2026-12", cartao);
        var paga = await PagarOkAsync(client, cartao, "2026-12");

        Assert.Equal((false, "Atrasada"), (dez.CartaoAtivo, dez.Situacao));
        Assert.Equal((false, "Paga"), (paga.CartaoAtivo, paga.Situacao));
    }

    // ---- Efeito nas compras ----

    [Fact]
    public async Task Depois_de_pagar_ajustar_a_parcela_1_retorna_409()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, compra) = await CenarioBaseAsync(client);
        await PagarOkAsync(client, cartao, "2026-12");

        await AssertErroAsync(await client.PutAsJsonAsync($"/compras/{compra}/parcelas/1", new { valor = 100.00m }),
            HttpStatusCode.Conflict, "Esta parcela está numa fatura já paga e não pode ser alterada.");
        var parcelas = (await CompraPorIdAsync(client, compra)).Parcelas;
        Assert.Equal([83.34m, 83.33m, 83.33m], parcelas.Select(p => p.Valor));
        Assert.False(parcelas[0].PodeAjustar);
    }

    [Fact]
    public async Task Depois_de_pagar_a_parcela_2_ainda_pode_ser_ajustada_contra_a_3()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, compra) = await CenarioBaseAsync(client);
        await PagarOkAsync(client, cartao, "2026-12");

        var r = await client.PutAsJsonAsync($"/compras/{compra}/parcelas/2", new { valor = 80.00m });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        // 83,33 → 80,00: a diferença de 3,33 vai para a 3ª (83,33 + 3,33 = 86,66); a 1ª, travada, não muda.
        Assert.Equal([83.34m, 80.00m, 86.66m], (await CompraPorIdAsync(client, compra)).Parcelas.Select(p => p.Valor));
    }

    [Fact]
    public async Task Depois_de_pagar_excluir_a_compra_retorna_409()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, compra) = await CenarioBaseAsync(client);
        await PagarOkAsync(client, cartao, "2026-12");

        await AssertErroAsync(await client.DeleteAsync($"/compras/{compra}"), HttpStatusCode.Conflict,
            "Esta parcela está numa fatura já paga e não pode ser alterada.");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/compras/{compra}")).StatusCode);
    }

    [Theory]
    [InlineData(300.00, 3, "2026-12-09", null)]       // valor
    [InlineData(250.00, 2, "2026-12-09", null)]       // parcelas
    [InlineData(250.00, 3, "2026-12-08", null)]       // data
    [InlineData(250.00, 3, "2026-12-09", "2026-12")]  // ajuste manual (mesmo mês, mas passa a ser manual)
    public async Task Depois_de_pagar_mudar_valor_parcelas_data_ou_ajuste_retorna_409(double valor, int parcelas,
        string data, string? mesFatura)
    {
        var client = await NovoUsuarioAsync();
        var (cartao, compra) = await CenarioBaseAsync(client);
        await PagarOkAsync(client, cartao, "2026-12");

        var r = await client.PutAsJsonAsync($"/compras/{compra}",
            CorpoCompra(cartao, (decimal)valor, parcelas, data, mesFatura));

        await AssertErroAsync(r, HttpStatusCode.Conflict, "Esta parcela está numa fatura já paga e não pode ser alterada.");
        Assert.Equal(250.00m, (await CompraPorIdAsync(client, compra)).Valor);
    }

    [Fact]
    public async Task Depois_de_pagar_mudar_o_cartao_retorna_409()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, compra) = await CenarioBaseAsync(client);
        var outro = await CartaoAsync(client, 10, 17, "Outro");
        await PagarOkAsync(client, cartao, "2026-12");

        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync($"/compras/{compra}", CorpoCompra(outro))).StatusCode);
    }

    [Fact]
    public async Task Depois_de_pagar_mudar_so_a_descricao_e_a_categoria_retorna_200()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, compra) = await CenarioBaseAsync(client);
        await PagarOkAsync(client, cartao, "2026-12");
        var outraCategoria = new Guid("0b6f4b3e-0001-4c3a-9a10-000000000005");

        var r = await client.PutAsJsonAsync($"/compras/{compra}",
            CorpoCompra(cartao, descricao: "Geladeira frost free", categoriaId: outraCategoria));

        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        var editada = await CompraPorIdAsync(client, compra);
        Assert.Equal("Geladeira frost free", editada.Descricao);
        Assert.Equal([true, false, false], editada.Parcelas.Select(p => p.Travada));
        Assert.Equal("Geladeira frost free", (await FaturaAsync(client, "2026-12", cartao)).Parcelas.Single().Descricao);
    }

    [Fact]
    public async Task Compra_nova_com_ajuste_manual_para_fatura_paga_retorna_409()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(client);
        await PagarOkAsync(client, cartao, "2026-12");

        var r = await client.PostAsJsonAsync("/compras",
            CorpoCompra(cartao, 40.00m, 1, "2026-12-26", mesFatura: "2026-12", descricao: "Atrasadinha"));

        await AssertErroAsync(r, HttpStatusCode.Conflict,
            "Uma parcela desta compra cairia numa fatura já paga deste cartão. Escolha outro mês da fatura " +
            "ou desfaça o pagamento dessa fatura antes. A próxima fatura em aberto vence em 17/01/2027.");
        Assert.Equal(83.34m, (await FaturaAsync(client, "2026-12", cartao)).Valor);
    }

    [Fact]
    public async Task Compra_nova_parcelada_com_uma_parcela_em_fatura_paga_retorna_409()
    {
        // Paga a fatura de janeiro do cartão B (25, 5) e tenta uma compra com 1ª parcela em dezembro: a 2ª cairia em janeiro.
        Hoje("2026-12-24");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 25, 5, "Cartão B");
        await CompraAsync(client, CorpoCompra(cartao, 90.00m, 3, "2026-12-20"));
        Hoje("2026-12-26");
        await PagarOkAsync(client, cartao, "2027-01");

        var r = await client.PostAsJsonAsync("/compras", CorpoCompra(cartao, 20.00m, 2, "2026-12-26", mesFatura: "2026-12"));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Compra_nova_em_outro_mes_ou_outro_cartao_continua_aceita()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(client);
        var outro = await CartaoAsync(client, 10, 17, "Outro");
        await PagarOkAsync(client, cartao, "2026-12");

        await CompraAsync(client, CorpoCompra(cartao, 40.00m, 1, "2026-12-26"));                 // vai para janeiro
        await CompraAsync(client, CorpoCompra(outro, 40.00m, 1, "2026-12-26", mesFatura: "2026-12"));

        Assert.Equal(123.33m, (await FaturaAsync(client, "2027-01", cartao)).Valor); // 83,33 + 40,00
        Assert.Equal(40.00m, (await FaturaAsync(client, "2026-12", outro)).Valor);
    }

    [Fact]
    public async Task Editar_outra_compra_para_cair_em_fatura_paga_retorna_409()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(client);
        var nova = await CompraAsync(client, CorpoCompra(cartao, 40.00m, 1, "2026-12-26", descricao: "Livro"));
        await PagarOkAsync(client, cartao, "2026-12");

        var r = await client.PutAsJsonAsync($"/compras/{nova}",
            CorpoCompra(cartao, 40.00m, 1, "2026-12-26", mesFatura: "2026-12", descricao: "Livro"));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(83.34m, (await FaturaAsync(client, "2026-12", cartao)).Valor);
        Assert.Equal(123.33m, (await FaturaAsync(client, "2027-01", cartao)).Valor); // o livro ficou em janeiro
    }

    [Fact]
    public async Task Depois_de_desfazer_a_compra_volta_a_ser_editavel_e_excluivel()
    {
        var client = await NovoUsuarioAsync();
        var (cartao, compra) = await CenarioBaseAsync(client);
        await PagarOkAsync(client, cartao, "2026-12");
        await DesfazerAsync(client, cartao, "2026-12");

        Assert.Equal(HttpStatusCode.OK,
            (await client.PutAsJsonAsync($"/compras/{compra}/parcelas/1", new { valor = 100.00m })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/compras/{compra}")).StatusCode);
        Assert.Empty(await FaturasAsync(client, "2026-12"));
    }

    // ---- Saldo ----

    private static async Task CenarioDeReferenciaAsync(HttpClient client)
    {
        async Task Receita(decimal valor, string data, string status) => Assert.Equal(HttpStatusCode.Created,
            (await client.PostAsJsonAsync("/receitas", new { descricao = "Receita", categoriaId = Salario, valor, data, status })).StatusCode);
        async Task<Guid> Despesa(decimal valor, string vencimento)
        {
            var r = await client.PostAsJsonAsync("/despesas", new { descricao = "Despesa", categoriaId = Moradia, valor, vencimento });
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
            return (await r.Content.ReadFromJsonAsync<IdJson>())!.Id;
        }

        await Receita(3000.00m, "2026-12-05", "Recebida");
        await Receita(2000.00m, "2026-12-20", "Prevista");
        var paga = await Despesa(1200.50m, "2026-12-10");
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync($"/despesas/{paga}/pagamento", new { dataPagamento = "2026-12-10" })).StatusCode);
        await Despesa(800.25m, "2026-12-28"); // vence depois de hoje (26/12): pendente
        await Despesa(300.00m, "2026-12-15"); // venceu antes de hoje: atrasada
    }

    [Fact]
    public async Task Saldo_de_dezembro_antes_e_depois_de_pagar_a_fatura_e_depois_de_desfazer()
    {
        var client = await NovoUsuarioAsync();
        await CenarioDeReferenciaAsync(client);
        var (cartao, _) = await CenarioBaseAsync(client);

        var antes = await SaldoAsync(client, "2026-12");
        await PagarOkAsync(client, cartao, "2026-12");
        var depois = await SaldoAsync(client, "2026-12");
        await DesfazerAsync(client, cartao, "2026-12");
        var desfeito = await SaldoAsync(client, "2026-12");

        Assert.Equal(new SaldoJson("2026-12", 83.34m, 0.00m, 2615.91m, 1799.50m), antes);
        Assert.Equal(new SaldoJson("2026-12", 83.34m, 83.34m, 2615.91m, 1716.16m), depois);
        Assert.Equal(antes, desfeito);
    }

    [Fact]
    public async Task Saldo_de_janeiro_sem_outros_lancamentos_projetado_menos_83_33_realizado_zero()
    {
        var client = await NovoUsuarioAsync();
        await CenarioDeReferenciaAsync(client);
        var (cartao, _) = await CenarioBaseAsync(client);
        await PagarOkAsync(client, cartao, "2026-12");

        Assert.Equal(new SaldoJson("2027-01", 83.33m, 0.00m, -83.33m, 0.00m), await SaldoAsync(client, "2027-01"));
    }

    [Fact]
    public async Task Fatura_de_janeiro_paga_em_dezembro_entra_no_realizado_de_janeiro()
    {
        Hoje("2026-12-24");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 25, 5, "Cartão B");
        await CompraAsync(client, CorpoCompra(cartao, 90.00m, 3, "2026-12-20"));
        Hoje("2026-12-26");
        await PagarOkAsync(client, cartao, "2027-01", "2026-12-26");

        Assert.Equal(new SaldoJson("2026-12", 0.00m, 0.00m, 0.00m, 0.00m), await SaldoAsync(client, "2026-12"));
        Assert.Equal(new SaldoJson("2027-01", 30.00m, 30.00m, -30.00m, -30.00m), await SaldoAsync(client, "2027-01"));
    }

    // ---- Isolamento ----

    [Fact]
    public async Task Pagar_ou_desfazer_fatura_de_cartao_de_outro_usuario_retorna_404()
    {
        var dono = await NovoUsuarioAsync();
        var (cartao, compra) = await CenarioBaseAsync(dono);
        var intruso = await NovoUsuarioAsync();

        await AssertErroAsync(await PagarAsync(intruso, cartao, "2026-12"), HttpStatusCode.NotFound, "Cartão não encontrado.");
        Assert.Equal(new[] { false, false, false }, await TravadasAsync(dono, compra));

        await PagarOkAsync(dono, cartao, "2026-12");
        await AssertErroAsync(await DesfazerAsync(intruso, cartao, "2026-12"), HttpStatusCode.NotFound,
            "Cartão não encontrado.");
        Assert.Equal("Paga", (await FaturaAsync(dono, "2026-12", cartao)).Situacao);
    }

    [Fact]
    public async Task Listar_faturas_so_devolve_as_do_usuario()
    {
        var dono = await NovoUsuarioAsync();
        var (cartao, _) = await CenarioBaseAsync(dono);
        await PagarOkAsync(dono, cartao, "2026-12");
        var outro = await NovoUsuarioAsync();

        Assert.Empty(await FaturasAsync(outro, "2026-12"));
        await AssertErroAsync(await outro.GetAsync($"/faturas?mes=2026-12&cartaoId={cartao}"), HttpStatusCode.NotFound,
            "Cartão não encontrado.");
        Assert.Equal(new SaldoJson("2026-12", 0.00m, 0.00m, 0.00m, 0.00m), await SaldoAsync(outro, "2026-12"));
    }
}
