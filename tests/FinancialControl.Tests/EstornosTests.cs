using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FinancialControl.Web;

namespace FinancialControl.Tests;

/// <summary>
/// Estorno de compra no cartão pela API (US10): prévia, estorno, créditos nas faturas, quitação por crédito, saldo e
/// planejamento. O "hoje" é controlado pelo relógio fixo (meio-dia em São Paulo do dia escolhido). Cartão A fecha dia
/// 10 e vence dia 17. Valores, datas e situações esperados escritos à mão.
/// </summary>
public class EstornosTests : IClassFixture<ApiComRelogioFixo>
{
    private const string SaoPaulo = "America/Sao_Paulo";
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");

    private readonly ApiComRelogioFixo _factory;

    public EstornosTests(ApiComRelogioFixo factory)
    {
        _factory = factory;
        Hoje("2027-03-20");
    }

    private record DestinoJson(Guid CartaoId, DateOnly Vencimento);

    private record PreviaJson(int ParcelasRemovidas, decimal ValorRemovido, int ParcelasCobradas, decimal Credito,
        DestinoJson? FaturaDestino);

    private record EstornoJson(int ParcelasRemovidas, decimal ValorRemovido, int ParcelasCobradas, decimal Credito,
        DestinoJson? FaturaDestino, DateOnly EstornadaEm);

    private record CreditoJson(Guid CompraId, string Descricao, DateOnly EstornadaEm, decimal Valor, bool DeMesAnterior);

    private record ParcelaJson(Guid CompraId, string Descricao, int Numero, int TotalParcelas, decimal Valor);

    private record FaturaJson(Guid CartaoId, string Mes, DateOnly Vencimento, decimal Valor, string Situacao,
        bool PodePagar, decimal ValorBruto, decimal CreditoAplicado, bool QuitadaPorCredito, List<CreditoJson> Creditos,
        List<ParcelaJson> Parcelas);

    private record ParcelaDaCompraJson(int Numero, decimal Valor, DateOnly Vencimento, bool Travada, bool PodeAjustar);

    private record CompraJson(Guid Id, string Descricao, decimal Valor, DateOnly DataCompra, DateOnly? VencimentoFatura,
        int QuantidadeParcelas, List<ParcelaDaCompraJson> Parcelas, Guid? RecorrenciaId, bool Estornada,
        DateOnly? EstornadaEm, decimal CreditoGerado, int ParcelasRemovidas, bool PodeEstornar);

    private record CreditoAUtilizarJson(Guid CartaoId, string CartaoNome, decimal Valor);

    private record SaldoJson(decimal FaturasCartao, decimal FaturasPagas, decimal SaldoProjetado, decimal SaldoRealizado);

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

    private static async Task<Guid> IdDoCriadoAsync(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<IdJson>())!.Id;
    }

    private static async Task<Guid> CartaoAAsync(HttpClient client) =>
        await IdDoCriadoAsync(await client.PostAsJsonAsync("/cartoes",
            new { nome = "Cartão A", diaFechamento = 10, diaVencimento = 17 }));

    private static async Task<Guid> CategoriaAsync(HttpClient client, string nome) =>
        await IdDoCriadoAsync(await client.PostAsJsonAsync("/categorias", new { nome, tipo = "Despesa" }));

    private static async Task<Guid> CompraAsync(HttpClient client, Guid cartao, Guid categoria, string descricao,
        decimal valor, string data, int parcelas = 1) =>
        await IdDoCriadoAsync(await client.PostAsJsonAsync("/compras", new
        {
            descricao, categoriaId = categoria, valor, dataCompra = data, cartaoId = cartao,
            quantidadeParcelas = parcelas,
        }));

    private static async Task PagarAsync(HttpClient client, Guid cartao, string mes, string data)
    {
        var r = await client.PostAsJsonAsync($"/faturas/{cartao}/{mes}/pagamento", new { dataPagamento = data });
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
    }

    private static async Task<PreviaJson> PreviaAsync(HttpClient client, Guid compra)
    {
        var r = await client.GetAsync($"/compras/{compra}/estorno/previa");
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<PreviaJson>())!;
    }

    private static Task<HttpResponseMessage> PostEstornoAsync(HttpClient client, Guid compra) =>
        client.PostAsync($"/compras/{compra}/estorno", null);

    /// <summary>Estorna e confere que o resultado é idêntico à prévia feita logo antes.</summary>
    private static async Task<EstornoJson> EstornarAsync(HttpClient client, Guid compra)
    {
        var previa = await PreviaAsync(client, compra);
        var r = await PostEstornoAsync(client, compra);
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        var estorno = (await r.Content.ReadFromJsonAsync<EstornoJson>())!;
        Assert.Equal(previa, new PreviaJson(estorno.ParcelasRemovidas, estorno.ValorRemovido, estorno.ParcelasCobradas,
            estorno.Credito, estorno.FaturaDestino));
        return estorno;
    }

    private static async Task<List<FaturaJson>> FaturasAsync(HttpClient client, string mes)
    {
        var r = await client.GetAsync($"/faturas?mes={mes}");
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<List<FaturaJson>>())!;
    }

    private static async Task<FaturaJson> FaturaAsync(HttpClient client, string mes) =>
        Assert.Single(await FaturasAsync(client, mes));

    private static async Task<List<CreditoAUtilizarJson>> CreditosAUtilizarAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<CreditoAUtilizarJson>>("/faturas/creditos-a-utilizar"))!;

    private static async Task<CompraJson> CompraPorIdAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<CompraJson>($"/compras/{id}"))!;

    private static async Task<SaldoJson> SaldoAsync(HttpClient client, string mes) =>
        (await client.GetFromJsonAsync<SaldoJson>($"/saldo?mes={mes}"))!;

    private static async Task<JsonElement> PlanejamentoAsync(HttpClient client, string mes) =>
        await client.GetFromJsonAsync<JsonElement>($"/planejamento?mes={mes}");

    private static async Task<int> CreditosGravadosAsync(ApiFactory factory, Guid compra)
    {
        await using var conexao = new Npgsql.NpgsqlConnection(factory.ConnectionString);
        await conexao.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(
            "SELECT COUNT(*) FROM \"CreditosEstorno\" WHERE \"CompraId\" = @id", conexao);
        cmd.Parameters.AddWithValue("id", compra);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task AssertErroAsync(HttpResponseMessage response, HttpStatusCode status, string detalhe)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(detalhe, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
    }

    /// <summary>
    /// Cenário A (hoje = 20/03/2027): "TV" de <paramref name="valorTv"/> em 05/03/2027 (fatura 17/03/2027, paga em
    /// 17/03/2027), "Mercado do mês" 200,00 e "Notebook" 800,00 em 2x, ambos em 15/03/2027.
    /// </summary>
    private async Task<(HttpClient Client, Guid Cartao, Guid Tv, Guid Eletronicos)> CenarioAAsync(decimal valorTv = 500.00m)
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAAsync(client);
        var eletronicos = await CategoriaAsync(client, "Eletrônicos");
        var mercado = await CategoriaAsync(client, "Mercado");
        var tv = await CompraAsync(client, cartao, eletronicos, "TV", valorTv, "2027-03-05");
        await PagarAsync(client, cartao, "2027-03", "2027-03-17");
        await CompraAsync(client, cartao, mercado, "Mercado do mês", 200.00m, "2027-03-15");
        await CompraAsync(client, cartao, eletronicos, "Notebook", 800.00m, "2027-03-15", parcelas: 2);
        return (client, cartao, tv, eletronicos);
    }

    // ---- Cenário A ----

    [Fact]
    public async Task Cenario_A_estornar_a_TV_paga_gera_credito_de_500_abatido_da_fatura_de_abril()
    {
        var (client, cartao, tv, _) = await CenarioAAsync();

        var estorno = await EstornarAsync(client, tv);

        Assert.Equal(new EstornoJson(0, 0.00m, 1, 500.00m, new DestinoJson(cartao, new DateOnly(2027, 4, 17)),
            new DateOnly(2027, 3, 20)), estorno);
        var marco = await FaturaAsync(client, "2027-03");
        Assert.Equal((500.00m, 500.00m, 0.00m, "Paga", false), (marco.Valor, marco.ValorBruto, marco.CreditoAplicado,
            marco.Situacao, marco.QuitadaPorCredito));
        var abril = await FaturaAsync(client, "2027-04");
        Assert.Equal((600.00m, 500.00m, 100.00m, "Aberta"), (abril.ValorBruto, abril.CreditoAplicado, abril.Valor,
            abril.Situacao));
        Assert.Equal([new CreditoJson(tv, "TV", new DateOnly(2027, 3, 20), 500.00m, false)], abril.Creditos);
        var maio = await FaturaAsync(client, "2027-05");
        Assert.Equal((400.00m, 0.00m, 400.00m), (maio.ValorBruto, maio.CreditoAplicado, maio.Valor));
        Assert.Empty(maio.Creditos);
        var saldoAbril = await SaldoAsync(client, "2027-04");
        Assert.Equal((100.00m, -100.00m), (saldoAbril.FaturasCartao, saldoAbril.SaldoProjetado));
        Assert.Empty(await CreditosAUtilizarAsync(client));
    }

    [Fact]
    public async Task Cenario_A_a_compra_estornada_continua_no_historico_marcada_e_sem_acoes()
    {
        var (client, _, tv, _) = await CenarioAAsync();
        await EstornarAsync(client, tv);

        var compra = (await client.GetFromJsonAsync<List<CompraJson>>("/compras"))!.Single(c => c.Id == tv);

        Assert.Equal((true, new DateOnly(2027, 3, 20), 500.00m, 0, false),
            (compra.Estornada, compra.EstornadaEm!.Value, compra.CreditoGerado, compra.ParcelasRemovidas,
                compra.PodeEstornar));
        Assert.Equal((500.00m, 1, new DateOnly(2027, 3, 17)), (compra.Valor, compra.QuantidadeParcelas,
            compra.VencimentoFatura!.Value));
        Assert.All(compra.Parcelas, p => Assert.False(p.PodeAjustar));
    }

    // ---- Cenário B ----

    [Fact]
    public async Task Cenario_B_TV_de_900_zera_abril_e_o_excedente_de_300_passa_para_maio()
    {
        var (client, cartao, tv, _) = await CenarioAAsync(900.00m);

        var estorno = await EstornarAsync(client, tv);

        Assert.Equal((900.00m, new DateOnly(2027, 4, 17)), (estorno.Credito, estorno.FaturaDestino!.Vencimento));
        var abril = await FaturaAsync(client, "2027-04");
        Assert.Equal((600.00m, 600.00m, 0.00m, "Aberta", false), (abril.ValorBruto, abril.CreditoAplicado, abril.Valor,
            abril.Situacao, abril.QuitadaPorCredito));
        var maio = await FaturaAsync(client, "2027-05");
        Assert.Equal((400.00m, 300.00m, 100.00m), (maio.ValorBruto, maio.CreditoAplicado, maio.Valor));
        Assert.Equal([new CreditoJson(tv, "TV", new DateOnly(2027, 3, 20), 300.00m, true)], maio.Creditos);
        Assert.Equal(900.00m, (await FaturaAsync(client, "2027-03")).Valor); // a TV paga não muda
        Assert.Empty(await CreditosAUtilizarAsync(client));
    }

    // ---- Cenário C ----

    [Fact]
    public async Task Cenario_C_celular_em_3x_com_a_1a_paga_remove_2_parcelas_e_credita_100_em_janeiro()
    {
        Hoje("2026-12-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAAsync(client);
        var eletronicos = await CategoriaAsync(client, "Eletrônicos");
        var mercado = await CategoriaAsync(client, "Mercado");
        var celular = await CompraAsync(client, cartao, eletronicos, "Celular", 300.00m, "2026-12-09", parcelas: 3);
        await PagarAsync(client, cartao, "2026-12", "2026-12-17");
        await CompraAsync(client, cartao, mercado, "Mercado", 250.00m, "2026-12-15");

        var estorno = await EstornarAsync(client, celular);

        Assert.Equal(new EstornoJson(2, 200.00m, 1, 100.00m, new DestinoJson(cartao, new DateOnly(2027, 1, 17)),
            new DateOnly(2026, 12, 20)), estorno);
        var dezembro = await FaturaAsync(client, "2026-12");
        Assert.Equal((100.00m, "Paga"), (dezembro.Valor, dezembro.Situacao));
        Assert.Equal([(1, 3)], dezembro.Parcelas.Select(p => (p.Numero, p.TotalParcelas)));
        var janeiro = await FaturaAsync(client, "2027-01");
        Assert.Equal((250.00m, 100.00m, 150.00m), (janeiro.ValorBruto, janeiro.CreditoAplicado, janeiro.Valor));
        Assert.Equal(["Mercado"], janeiro.Parcelas.Select(p => p.Descricao));
        Assert.Empty(await FaturasAsync(client, "2027-02"));
        var compra = await CompraPorIdAsync(client, celular);
        Assert.Equal((3, 2, 100.00m), (compra.QuantidadeParcelas, compra.ParcelasRemovidas, compra.CreditoGerado));
        Assert.Equal([1], compra.Parcelas.Select(p => p.Numero));
    }

    // ---- Cenário D ----

    [Fact]
    public async Task Cenario_D_fatura_fechada_nao_paga_continua_fechada_e_o_credito_vai_para_abril()
    {
        Hoje("2027-03-12");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAAsync(client);
        var eletronicos = await CategoriaAsync(client, "Eletrônicos");
        var tv = await CompraAsync(client, cartao, eletronicos, "TV", 500.00m, "2027-03-05");

        var estorno = await EstornarAsync(client, tv);

        Assert.Equal(new EstornoJson(0, 0.00m, 1, 500.00m, new DestinoJson(cartao, new DateOnly(2027, 4, 17)),
            new DateOnly(2027, 3, 12)), estorno);
        var marco = await FaturaAsync(client, "2027-03");
        Assert.Equal((500.00m, 0.00m, 500.00m, "Fechada", true), (marco.ValorBruto, marco.CreditoAplicado, marco.Valor,
            marco.Situacao, marco.PodePagar));
        // Abril ainda não tem parcelas: o crédito fica a utilizar.
        Assert.Equal([new CreditoAUtilizarJson(cartao, "Cartão A", 500.00m)], await CreditosAUtilizarAsync(client));
    }

    // ---- Cenário E ----

    [Fact]
    public async Task Cenario_E_compra_em_fatura_aberta_some_sem_credito_e_a_fatura_deixa_de_existir()
    {
        Hoje("2027-03-08");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAAsync(client);
        var eletronicos = await CategoriaAsync(client, "Eletrônicos");
        var tv = await CompraAsync(client, cartao, eletronicos, "TV", 500.00m, "2027-03-05");

        var estorno = await EstornarAsync(client, tv);

        Assert.Equal(new EstornoJson(1, 500.00m, 0, 0.00m, null, new DateOnly(2027, 3, 8)), estorno);
        Assert.Equal(0, await CreditosGravadosAsync(_factory, tv));
        Assert.Empty(await FaturasAsync(client, "2027-03"));
        var compra = await CompraPorIdAsync(client, tv);
        Assert.Equal((true, 0.00m, 1, 1, (DateOnly?)null), (compra.Estornada, compra.CreditoGerado,
            compra.ParcelasRemovidas, compra.QuantidadeParcelas, compra.VencimentoFatura));
        Assert.Empty(compra.Parcelas);
        Assert.Equal(0.00m, (await SaldoAsync(client, "2027-03")).FaturasCartao);
        Assert.Empty(await CreditosAUtilizarAsync(client));
    }

    [Fact]
    public async Task Compra_estornada_sem_parcelas_aparece_no_filtro_pelo_mes_da_data_da_compra()
    {
        // TV em 09/03/2027 (fatura que vence 17/03/2027) e Rádio em 12/03/2027 (fatura que vence 17/04/2027).
        Hoje("2027-03-12");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAAsync(client);
        var eletronicos = await CategoriaAsync(client, "Eletrônicos");
        var tv = await CompraAsync(client, cartao, eletronicos, "TV", 500.00m, "2027-03-09");
        var radio = await CompraAsync(client, cartao, eletronicos, "Rádio", 80.00m, "2027-03-12");
        await EstornarAsync(client, radio);

        // O Rádio não tem mais parcela em abril: aparece em março, o mês da data da compra.
        var marco = (await client.GetFromJsonAsync<List<CompraJson>>("/compras?mes=2027-03"))!;
        Assert.Equal([("TV", false), ("Rádio", true)], marco.Select(c => (c.Descricao, c.Estornada)));
        Assert.Empty((await client.GetFromJsonAsync<List<CompraJson>>("/compras?mes=2027-04"))!);
        var todas = (await client.GetFromJsonAsync<List<CompraJson>>("/compras"))!;
        Assert.Equal(["TV", "Rádio"], todas.Select(c => c.Descricao));
        var doCartao = (await client.GetFromJsonAsync<List<CompraJson>>($"/compras?mes=2027-03&cartaoId={cartao}"))!;
        Assert.Equal(2, doCartao.Count);
        Assert.Equal(tv, marco[0].Id);
    }

    [Fact]
    public async Task Previa_e_identica_ao_resultado_do_estorno_de_compra_parcelada_com_parte_cobrada()
    {
        // Celular de 300,00 em 3x em 05/02/2027: 1ª parcela (100,00) na fatura de 17/02/2027, já fechada em 20/03/2027.
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAAsync(client);
        var eletronicos = await CategoriaAsync(client, "Eletrônicos");
        var celular = await CompraAsync(client, cartao, eletronicos, "Celular", 300.00m, "2027-02-05", parcelas: 3);

        var previa = await PreviaAsync(client, celular);
        var r = await PostEstornoAsync(client, celular);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var estorno = (await r.Content.ReadFromJsonAsync<EstornoJson>())!;

        var esperado = new PreviaJson(1, 100.00m, 2, 200.00m, new DestinoJson(cartao, new DateOnly(2027, 4, 17)));
        Assert.Equal(esperado, previa);
        Assert.Equal(new EstornoJson(1, 100.00m, 2, 200.00m, new DestinoJson(cartao, new DateOnly(2027, 4, 17)),
            new DateOnly(2027, 3, 20)), estorno);
    }

    // ---- Cenário F ----

    [Fact]
    public async Task Cenario_F_credito_maior_que_a_fatura_aberta_zera_a_fatura_quita_ao_fechar_e_sobra_para_a_proxima()
    {
        Hoje("2027-03-08");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAAsync(client);
        var eletronicos = await CategoriaAsync(client, "Eletrônicos");
        var tv = await CompraAsync(client, cartao, eletronicos, "TV", 500.00m, "2027-02-05");
        await PagarAsync(client, cartao, "2027-02", "2027-02-17");
        var cafe = await CompraAsync(client, cartao, eletronicos, "Café", 300.00m, "2027-03-01");

        var estorno = await EstornarAsync(client, tv);

        Assert.Equal((500.00m, new DateOnly(2027, 3, 17)), (estorno.Credito, estorno.FaturaDestino!.Vencimento));
        var marco = await FaturaAsync(client, "2027-03");
        Assert.Equal((300.00m, 300.00m, 0.00m, "Aberta", false), (marco.ValorBruto, marco.CreditoAplicado, marco.Valor,
            marco.Situacao, marco.QuitadaPorCredito));
        Assert.Equal([new CreditoAUtilizarJson(cartao, "Cartão A", 200.00m)], await CreditosAUtilizarAsync(client));

        // Depois do fechamento (10/03), a fatura de março é Paga por crédito, sem pagamento.
        Hoje("2027-03-11");
        marco = await FaturaAsync(client, "2027-03");
        Assert.Equal((0.00m, "Paga", true, false), (marco.Valor, marco.Situacao, marco.QuitadaPorCredito, marco.PodePagar));
        Assert.All((await CompraPorIdAsync(client, cafe)).Parcelas, p => Assert.True(p.Travada));
        await AssertErroAsync(await client.PutAsJsonAsync($"/compras/{cafe}", new
            {
                descricao = "Café", categoriaId = eletronicos, valor = 250.00m, dataCompra = "2027-03-01",
                cartaoId = cartao,
            }), HttpStatusCode.Conflict, "Esta parcela está numa fatura já paga e não pode ser alterada.");
        await AssertErroAsync(await client.DeleteAsync($"/compras/{cafe}"), HttpStatusCode.Conflict,
            "Esta parcela está numa fatura já paga e não pode ser alterada.");
        await AssertErroAsync(await client.PostAsJsonAsync($"/faturas/{cartao}/2027-03/pagamento", new { }),
            HttpStatusCode.Conflict, "Fatura sem valor a pagar.");
        var saldo = await SaldoAsync(client, "2027-03");
        Assert.Equal((0.00m, 0.00m), (saldo.FaturasCartao, saldo.FaturasPagas));
        Assert.Equal([new CreditoAUtilizarJson(cartao, "Cartão A", 200.00m)], await CreditosAUtilizarAsync(client));
        var vencimentos = (await PlanejamentoAsync(client, "2027-03")).GetProperty("vencimentos");
        Assert.Equal(0, vencimentos.GetProperty("itens").GetArrayLength());

        // Uma compra nova (fatura de abril) consome a sobra.
        await CompraAsync(client, cartao, eletronicos, "Livro", 150.00m, "2027-03-11");
        var abril = await FaturaAsync(client, "2027-04");
        Assert.Equal((150.00m, 150.00m, 0.00m), (abril.ValorBruto, abril.CreditoAplicado, abril.Valor));
        Assert.Equal([new CreditoJson(tv, "TV", new DateOnly(2027, 3, 8), 150.00m, true)], abril.Creditos);
        Assert.Equal([new CreditoAUtilizarJson(cartao, "Cartão A", 50.00m)], await CreditosAUtilizarAsync(client));
    }

    [Fact]
    public async Task Compra_com_data_passada_em_fatura_quitada_por_credito_e_recusada_como_em_fatura_paga()
    {
        Hoje("2027-03-08");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAAsync(client);
        var eletronicos = await CategoriaAsync(client, "Eletrônicos");
        var tv = await CompraAsync(client, cartao, eletronicos, "TV", 500.00m, "2027-02-05");
        await PagarAsync(client, cartao, "2027-02", "2027-02-17");
        await CompraAsync(client, cartao, eletronicos, "Café", 300.00m, "2027-03-01");
        await EstornarAsync(client, tv);
        Hoje("2027-03-11");

        var r = await client.PostAsJsonAsync("/compras", new
        {
            descricao = "Esquecida", categoriaId = eletronicos, valor = 10.00m, dataCompra = "2027-03-02",
            cartaoId = cartao,
        });

        await AssertErroAsync(r, HttpStatusCode.Conflict, CompraEndpoints.FaturaPaga(new DateOnly(2027, 4, 17)));
    }

    // ---- Cenário G ----

    [Fact]
    public async Task Cenario_G_estornar_a_ocorrencia_de_marco_nao_a_recria_e_o_credito_zera_abril()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAAsync(client);
        var eletronicos = await CategoriaAsync(client, "Eletrônicos");
        var r = await client.PostAsJsonAsync("/compras", new
        {
            descricao = "Assinatura", categoriaId = eletronicos, valor = 100.00m, dataCompra = "2027-03-05",
            cartaoId = cartao, repetirTodoMes = true,
        });
        var marcoId = await IdDoCriadoAsync(r);
        await PagarAsync(client, cartao, "2027-03", "2027-03-17");

        var estorno = await EstornarAsync(client, marcoId);

        Assert.Equal((0, 100.00m, new DateOnly(2027, 4, 17)), (estorno.ParcelasRemovidas, estorno.Credito,
            estorno.FaturaDestino!.Vencimento));
        var compras = (await client.GetFromJsonAsync<List<CompraJson>>("/compras"))!
            .Where(c => c.Descricao == "Assinatura").OrderBy(c => c.DataCompra).ToList();
        Assert.Equal([(new DateOnly(2027, 3, 5), true), (new DateOnly(2027, 4, 5), false)],
            compras.Take(2).Select(c => (c.DataCompra, c.Estornada)));
        Assert.Single(compras, c => c.DataCompra.Month == 3 && c.DataCompra.Year == 2027);
        Assert.All(compras, c => Assert.NotNull(c.RecorrenciaId));
        var abril = await FaturaAsync(client, "2027-04");
        Assert.Equal((100.00m, 100.00m, 0.00m), (abril.ValorBruto, abril.CreditoAplicado, abril.Valor));
        Assert.Equal((100.00m, "Paga"), ((await FaturaAsync(client, "2027-03")).Valor,
            (await FaturaAsync(client, "2027-03")).Situacao));
    }

    [Fact]
    public async Task Ocorrencia_de_recorrencia_com_data_futura_nao_pode_ser_estornada()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAAsync(client);
        var eletronicos = await CategoriaAsync(client, "Eletrônicos");
        await IdDoCriadoAsync(await client.PostAsJsonAsync("/compras", new
        {
            descricao = "Assinatura", categoriaId = eletronicos, valor = 100.00m, dataCompra = "2027-03-05",
            cartaoId = cartao, repetirTodoMes = true,
        }));
        var abril = (await client.GetFromJsonAsync<List<CompraJson>>("/compras"))!
            .Single(c => c.DataCompra == new DateOnly(2027, 4, 5));

        Assert.False(abril.PodeEstornar);
        await AssertErroAsync(await client.GetAsync($"/compras/{abril.Id}/estorno/previa"), HttpStatusCode.Conflict,
            "Só compras já realizadas podem ser estornadas.");
        await AssertErroAsync(await PostEstornoAsync(client, abril.Id), HttpStatusCode.Conflict,
            "Só compras já realizadas podem ser estornadas.");
    }

    // ---- Cenário H (painel) ----

    [Fact]
    public async Task Cenario_H_planejamento_de_abril_usa_o_liquido_no_consumo_e_o_bruto_nas_categorias()
    {
        var (client, _, tv, _) = await CenarioAAsync();
        var contas = await CategoriaAsync(client, "Contas");
        await IdDoCriadoAsync(await client.PostAsJsonAsync("/receitas", new
        {
            descricao = "Salário", categoriaId = Salario, valor = 1000.00m, data = "2027-04-05", status = "Prevista",
        }));
        await IdDoCriadoAsync(await client.PostAsJsonAsync("/despesas", new
        {
            descricao = "Luz", categoriaId = contas, valor = 150.00m, vencimento = "2027-04-20",
        }));
        await EstornarAsync(client, tv);

        var p = await PlanejamentoAsync(client, "2027-04");

        Assert.Equal(1000.00m, p.GetProperty("totalReceitas").GetDecimal());
        var consumo = p.GetProperty("consumo");
        Assert.Equal((150.00m, 100.00m, 250.00m), (consumo.GetProperty("despesas").GetDecimal(),
            consumo.GetProperty("faturas").GetDecimal(), consumo.GetProperty("total").GetDecimal()));
        Assert.Equal((25.00m, "Normal"), (p.GetProperty("percentualConsumo").GetDecimal(),
            p.GetProperty("nivel").GetString()));
        var vencimentos = p.GetProperty("vencimentos");
        Assert.Equal([("Fatura", "Fatura Cartão A", "2027-04-17", 100.00m), ("Despesa", "Luz", "2027-04-20", 150.00m)],
            vencimentos.GetProperty("itens").EnumerateArray().Select(i => (i.GetProperty("tipo").GetString(),
                i.GetProperty("descricao").GetString(), i.GetProperty("vencimento").GetString(),
                i.GetProperty("valor").GetDecimal())));
        Assert.Equal(250.00m, vencimentos.GetProperty("totalAPagar").GetDecimal());
        var categorias = p.GetProperty("categorias");
        Assert.Equal([("Eletrônicos", 400.00m, 53.33m), ("Mercado", 200.00m, 26.67m), ("Contas", 150.00m, 20.00m)],
            categorias.GetProperty("itens").EnumerateArray().Select(c => (c.GetProperty("nome").GetString(),
                c.GetProperty("valor").GetDecimal(), c.GetProperty("percentual").GetDecimal())));
        Assert.Equal((750.00m, 500.00m), (categorias.GetProperty("totalBruto").GetDecimal(),
            categorias.GetProperty("estornos").GetDecimal()));
        var fv = p.GetProperty("fixoVariavel");
        Assert.Equal((0.00m, 0.00m, 750.00m, 100.00m),
            (fv.GetProperty("fixo").GetProperty("valor").GetDecimal(),
                fv.GetProperty("fixo").GetProperty("percentual").GetDecimal(),
                fv.GetProperty("variavel").GetProperty("valor").GetDecimal(),
                fv.GetProperty("variavel").GetProperty("percentual").GetDecimal()));
        // Invariantes: categorias = bruto; fixo + variável = bruto; bruto − estornos = consumo.
        var totalBruto = categorias.GetProperty("totalBruto").GetDecimal();
        Assert.Equal(totalBruto, categorias.GetProperty("itens").EnumerateArray().Sum(c => c.GetProperty("valor").GetDecimal()));
        Assert.Equal(totalBruto, fv.GetProperty("fixo").GetProperty("valor").GetDecimal()
            + fv.GetProperty("variavel").GetProperty("valor").GetDecimal());
        Assert.Equal(consumo.GetProperty("total").GetDecimal(), totalBruto - categorias.GetProperty("estornos").GetDecimal());
        // O /saldo bate: 1000 − 250 = 750.
        Assert.Equal(750.00m, p.GetProperty("saldoProjetado").GetDecimal());
        Assert.Equal(750.00m, (await SaldoAsync(client, "2027-04")).SaldoProjetado);
        // Comparação com março (receitas 0; consumo de março = fatura paga de 500).
        Assert.Equal(500.00m, p.GetProperty("comparacao").GetProperty("consumo").GetProperty("anterior").GetDecimal());
    }

    [Fact]
    public async Task Mes_sem_estorno_tem_estornos_zero_e_total_bruto_igual_ao_consumo()
    {
        var (client, _, _, _) = await CenarioAAsync();

        var p = await PlanejamentoAsync(client, "2027-04");

        var categorias = p.GetProperty("categorias");
        Assert.Equal((600.00m, 0.00m, 600.00m), (categorias.GetProperty("totalBruto").GetDecimal(),
            categorias.GetProperty("estornos").GetDecimal(), p.GetProperty("consumo").GetProperty("total").GetDecimal()));
    }

    // ---- Regras de proteção ----

    [Fact]
    public async Task Estornar_duas_vezes_da_409_e_a_previa_tambem()
    {
        var (client, _, tv, _) = await CenarioAAsync();
        await EstornarAsync(client, tv);

        await AssertErroAsync(await PostEstornoAsync(client, tv), HttpStatusCode.Conflict, "Compra já estornada.");
        await AssertErroAsync(await client.GetAsync($"/compras/{tv}/estorno/previa"), HttpStatusCode.Conflict,
            "Compra já estornada.");
        Assert.Equal(1, await CreditosGravadosAsync(_factory, tv));
    }

    [Fact]
    public async Task Dois_estornos_simultaneos_gravam_um_so_credito()
    {
        var (client, _, tv, _) = await CenarioAAsync();
        using var outro = _factory.CreateClient();
        outro.DefaultRequestHeaders.Authorization = client.DefaultRequestHeaders.Authorization;
        outro.DefaultRequestHeaders.Add(RelogioDoUsuario.Cabecalho, SaoPaulo);

        var respostas = await Task.WhenAll(PostEstornoAsync(client, tv), PostEstornoAsync(outro, tv));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], respostas.Select(r => r.StatusCode).OrderBy(s => s));
        Assert.Equal(1, await CreditosGravadosAsync(_factory, tv));
        Assert.Equal(100.00m, (await FaturaAsync(client, "2027-04")).Valor);
    }

    [Fact]
    public async Task Compra_de_outro_usuario_da_404_e_sem_login_da_401()
    {
        var (_, _, tv, _) = await CenarioAAsync();
        var outro = await NovoUsuarioAsync();
        using var anonimo = _factory.CreateClient();

        await AssertErroAsync(await PostEstornoAsync(outro, tv), HttpStatusCode.NotFound, "Compra não encontrada.");
        await AssertErroAsync(await outro.GetAsync($"/compras/{tv}/estorno/previa"), HttpStatusCode.NotFound,
            "Compra não encontrada.");
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostEstornoAsync(anonimo, tv)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync($"/compras/{tv}/estorno/previa")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync("/faturas/creditos-a-utilizar")).StatusCode);
        Assert.Equal(0, await CreditosGravadosAsync(_factory, tv));
    }

    [Fact]
    public async Task Compra_estornada_nao_pode_ser_editada_ter_parcela_ajustada_nem_ser_excluida()
    {
        Hoje("2026-12-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAAsync(client);
        var eletronicos = await CategoriaAsync(client, "Eletrônicos");
        var celular = await CompraAsync(client, cartao, eletronicos, "Celular", 300.00m, "2026-12-15", parcelas: 3);
        // 15/12 cai em janeiro (aberta): as 3 parcelas são removidas. O Fone (09/12) tem a 1ª em dezembro, fechada.
        var outra = await CompraAsync(client, cartao, eletronicos, "Fone", 300.00m, "2026-12-09", parcelas: 3);
        await EstornarAsync(client, celular);
        await EstornarAsync(client, outra);

        const string mensagem = "Compra estornada não pode ser alterada.";
        await AssertErroAsync(await client.PutAsJsonAsync($"/compras/{outra}", new
            {
                descricao = "Fone novo", categoriaId = eletronicos, valor = 300.00m, dataCompra = "2026-12-09",
                cartaoId = cartao, quantidadeParcelas = 3,
            }), HttpStatusCode.Conflict, mensagem);
        await AssertErroAsync(await client.PutAsJsonAsync($"/compras/{outra}/parcelas/1", new { valor = 50.00m }),
            HttpStatusCode.Conflict, mensagem);
        await AssertErroAsync(await client.DeleteAsync($"/compras/{outra}"), HttpStatusCode.Conflict, mensagem);
        await AssertErroAsync(await client.DeleteAsync($"/compras/{celular}"), HttpStatusCode.Conflict, mensagem);
        // Cartão com compra estornada continua com compras: não pode ser excluído.
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/cartoes/{cartao}")).StatusCode);
    }

    [Fact]
    public async Task Pagar_fatura_com_credito_grava_o_valor_liquido_e_o_realizado_usa_o_valor_pago()
    {
        var (client, cartao, tv, _) = await CenarioAAsync();
        await EstornarAsync(client, tv);
        Hoje("2027-04-12"); // abril fechou em 10/04

        var r = await client.PostAsJsonAsync($"/faturas/{cartao}/2027-04/pagamento", new { dataPagamento = "2027-04-12" });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var paga = (await r.Content.ReadFromJsonAsync<FaturaJson>())!;
        Assert.Equal((600.00m, 500.00m, 100.00m, "Paga"), (paga.ValorBruto, paga.CreditoAplicado, paga.Valor, paga.Situacao));
        var saldo = await SaldoAsync(client, "2027-04");
        Assert.Equal((100.00m, 100.00m), (saldo.FaturasCartao, saldo.FaturasPagas));
        // Desfazer segue como hoje: volta a Fechada com o mesmo líquido.
        var desfeita = (await (await client.DeleteAsync($"/faturas/{cartao}/2027-04/pagamento"))
            .Content.ReadFromJsonAsync<FaturaJson>())!;
        Assert.Equal((100.00m, "Fechada"), (desfeita.Valor, desfeita.Situacao));
    }

    [Fact]
    public async Task Credito_de_um_cartao_nao_e_abatido_nas_faturas_de_outro_cartao()
    {
        var (client, _, tv, eletronicos) = await CenarioAAsync();
        var cartaoB = await IdDoCriadoAsync(await client.PostAsJsonAsync("/cartoes",
            new { nome = "Cartão B", diaFechamento = 10, diaVencimento = 17 }));
        await CompraAsync(client, cartaoB, eletronicos, "Cadeira", 700.00m, "2027-03-15");
        await EstornarAsync(client, tv);

        var abril = await FaturasAsync(client, "2027-04");

        Assert.Equal([("Cartão A", 600.00m, 100.00m), ("Cartão B", 700.00m, 700.00m)],
            abril.Select(f => (f.CartaoId == cartaoB ? "Cartão B" : "Cartão A", f.ValorBruto, f.Valor)));
    }
}
