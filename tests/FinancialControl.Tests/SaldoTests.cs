using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinancialControl.Web;

namespace FinancialControl.Tests;

/// <summary>
/// GET /saldo. Relógio fixo: hoje é 17/12/2026 em São Paulo (18/12/2026 01:30 UTC).
/// Os valores esperados foram calculados à mão e ficam escritos nos testes.
/// </summary>
public class SaldoTests : IClassFixture<ApiComRelogioFixo>
{
    private const string Senha = "Senha@123";
    private const string SaoPaulo = "America/Sao_Paulo";

    // IDs fixos das categorias padrão (CategoriasPadrao.cs).
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");

    private readonly ApiComRelogioFixo _factory;

    public SaldoTests(ApiComRelogioFixo factory)
    {
        _factory = factory;
        _factory.Relogio.Agora = ApiComRelogioFixo.Inicio;
    }

    private record SaldoJson(string Mes, decimal ReceitasPrevistas, decimal ReceitasRecebidas, decimal TotalReceitas,
        decimal DespesasPendentes, decimal DespesasAtrasadas, decimal DespesasPagas, decimal TotalDespesas,
        decimal SaldoProjetado, decimal SaldoRealizado);

    private record IdJson(Guid Id);

    private static SaldoJson Zerado(string mes) => new(mes, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m);

    private async Task<HttpClient> NovoUsuarioAsync(string? fuso = SaoPaulo)
    {
        var client = _factory.CreateClient();
        var email = $"{Guid.NewGuid():N}@exemplo.com";
        await _factory.CriarUsuarioAsync(email, Senha);
        var login = await (await client.PostAsJsonAsync("/auth/login", new { email, password = Senha }))
            .Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        if (fuso is not null) client.DefaultRequestHeaders.Add(RelogioDoUsuario.Cabecalho, fuso);
        return client;
    }

    private static async Task ReceitaAsync(HttpClient client, decimal valor, string data, string status)
    {
        var r = await client.PostAsJsonAsync("/receitas",
            new { descricao = "Receita", categoriaId = Salario, valor, data, status });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
    }

    private static async Task<Guid> DespesaAsync(HttpClient client, decimal valor, string vencimento)
    {
        var r = await client.PostAsJsonAsync("/despesas",
            new { descricao = "Despesa", categoriaId = Moradia, valor, vencimento });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<IdJson>())!.Id;
    }

    private static async Task DespesaPagaAsync(HttpClient client, decimal valor, string vencimento,
        string dataPagamento = "2026-12-10")
    {
        var id = await DespesaAsync(client, valor, vencimento);
        var r = await client.PostAsJsonAsync($"/despesas/{id}/pagamento", new { dataPagamento });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    private static async Task<SaldoJson> SaldoAsync(HttpClient client, string? mes)
    {
        var response = await client.GetAsync(mes is null ? "/saldo" : $"/saldo?mes={mes}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SaldoJson>())!;
    }

    private static async Task CenarioDeReferenciaAsync(HttpClient client)
    {
        await ReceitaAsync(client, 3000.00m, "2026-12-05", "Recebida");
        await ReceitaAsync(client, 2000.00m, "2026-12-20", "Prevista");
        await DespesaPagaAsync(client, 1200.50m, "2026-12-10");
        await DespesaAsync(client, 800.25m, "2026-12-20");   // vence depois de hoje: pendente
        await DespesaAsync(client, 300.00m, "2026-12-15");   // venceu antes de hoje: atrasada
    }

    private static async Task<string?> DetalheAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    // ---- Cenário de referência ----

    [Fact]
    public async Task Cenario_de_referencia_retorna_projetado_2699_25_realizado_1799_50_e_os_totais()
    {
        var client = await NovoUsuarioAsync();
        await CenarioDeReferenciaAsync(client);

        var saldo = await SaldoAsync(client, "2026-12");

        Assert.Equal(new SaldoJson("2026-12",
            ReceitasPrevistas: 2000.00m,
            ReceitasRecebidas: 3000.00m,
            TotalReceitas: 5000.00m,
            DespesasPendentes: 800.25m,
            DespesasAtrasadas: 300.00m,
            DespesasPagas: 1200.50m,
            TotalDespesas: 2300.75m,
            SaldoProjetado: 2699.25m,
            SaldoRealizado: 1799.50m), saldo);
    }

    [Fact]
    public async Task Valores_saem_no_json_como_numero_com_centavos()
    {
        var client = await NovoUsuarioAsync();
        await CenarioDeReferenciaAsync(client);

        var json = await client.GetFromJsonAsync<JsonElement>("/saldo?mes=2026-12");

        Assert.Equal(JsonValueKind.Number, json.GetProperty("saldoProjetado").ValueKind);
        Assert.Equal("2699.25", json.GetProperty("saldoProjetado").GetRawText());
        Assert.Equal("1799.50", json.GetProperty("saldoRealizado").GetRawText());
    }

    [Fact]
    public async Task Despesa_atrasada_passa_de_pendente_para_atrasada_sem_mudar_o_projetado()
    {
        var client = await NovoUsuarioAsync();
        await ReceitaAsync(client, 1000.00m, "2026-12-01", "Recebida");
        await DespesaAsync(client, 250.00m, "2026-12-18");

        var antes = await SaldoAsync(client, "2026-12");
        _factory.Relogio.Agora = ApiComRelogioFixo.Inicio.AddDays(1); // hoje passa a ser 18/12: vence hoje
        var noDia = await SaldoAsync(client, "2026-12");
        _factory.Relogio.Agora = ApiComRelogioFixo.Inicio.AddDays(2); // hoje passa a ser 19/12: atrasada
        var depois = await SaldoAsync(client, "2026-12");

        Assert.Equal((250.00m, 0m, 750.00m), (antes.DespesasPendentes, antes.DespesasAtrasadas, antes.SaldoProjetado));
        Assert.Equal((250.00m, 0m, 750.00m), (noDia.DespesasPendentes, noDia.DespesasAtrasadas, noDia.SaldoProjetado));
        Assert.Equal((0m, 250.00m, 750.00m), (depois.DespesasPendentes, depois.DespesasAtrasadas, depois.SaldoProjetado));
        Assert.Equal(1000.00m, depois.SaldoRealizado);
    }

    [Fact]
    public async Task Pagar_e_desfazer_pagamento_move_o_valor_no_realizado()
    {
        var client = await NovoUsuarioAsync();
        await ReceitaAsync(client, 500.00m, "2026-12-01", "Recebida");
        var id = await DespesaAsync(client, 120.40m, "2026-12-20");

        Assert.Equal(500.00m, (await SaldoAsync(client, "2026-12")).SaldoRealizado);
        await client.PostAsync($"/despesas/{id}/pagamento", null);
        Assert.Equal(379.60m, (await SaldoAsync(client, "2026-12")).SaldoRealizado);   // 500,00 − 120,40
        await client.DeleteAsync($"/despesas/{id}/pagamento");
        Assert.Equal(500.00m, (await SaldoAsync(client, "2026-12")).SaldoRealizado);
    }

    // ---- Casos de borda ----

    [Fact]
    public async Task Centavos_somam_sem_erro_de_arredondamento()
    {
        var client = await NovoUsuarioAsync();
        await ReceitaAsync(client, 0.10m, "2026-12-01", "Recebida");
        await ReceitaAsync(client, 0.20m, "2026-12-02", "Recebida");

        var saldo = await SaldoAsync(client, "2026-12");

        Assert.Equal(0.30m, saldo.ReceitasRecebidas);
        Assert.Equal(0.30m, saldo.SaldoProjetado);
        Assert.Equal(0.30m, saldo.SaldoRealizado);
    }

    [Fact]
    public async Task Saldo_negativo_e_devolvido_negativo()
    {
        var client = await NovoUsuarioAsync();
        await ReceitaAsync(client, 100.00m, "2026-12-01", "Recebida");
        await DespesaPagaAsync(client, 250.75m, "2026-12-05");

        var saldo = await SaldoAsync(client, "2026-12");

        Assert.Equal(-150.75m, saldo.SaldoProjetado);   // 100,00 − 250,75
        Assert.Equal(-150.75m, saldo.SaldoRealizado);
    }

    [Fact]
    public async Task Mes_sem_lancamentos_retorna_tudo_zero()
    {
        var client = await NovoUsuarioAsync();
        await CenarioDeReferenciaAsync(client); // tudo em dezembro

        Assert.Equal(Zerado("2026-11"), await SaldoAsync(client, "2026-11"));
    }

    [Fact]
    public async Task Usuario_sem_nenhum_lancamento_tem_saldo_zero()
    {
        var client = await NovoUsuarioAsync();

        Assert.Equal(Zerado("2026-12"), await SaldoAsync(client, "2026-12"));
    }

    [Fact]
    public async Task Receita_em_31_12_e_despesa_em_01_01_caem_em_meses_diferentes()
    {
        var client = await NovoUsuarioAsync();
        await ReceitaAsync(client, 500.00m, "2026-12-31", "Prevista");
        await DespesaAsync(client, 200.00m, "2027-01-01");

        var dezembro = await SaldoAsync(client, "2026-12");
        var janeiro = await SaldoAsync(client, "2027-01");

        Assert.Equal(new SaldoJson("2026-12", 500.00m, 0m, 500.00m, 0m, 0m, 0m, 0m, 500.00m, 0m), dezembro);
        Assert.Equal(new SaldoJson("2027-01", 0m, 0m, 0m, 200.00m, 0m, 0m, 200.00m, -200.00m, 0m), janeiro);
    }

    [Fact]
    public async Task Receita_em_01_12_e_despesa_em_30_11_caem_em_meses_diferentes()
    {
        var client = await NovoUsuarioAsync();
        await ReceitaAsync(client, 80.00m, "2026-12-01", "Recebida");
        await DespesaPagaAsync(client, 30.00m, "2026-11-30");

        Assert.Equal(80.00m, (await SaldoAsync(client, "2026-12")).SaldoRealizado);
        Assert.Equal(-30.00m, (await SaldoAsync(client, "2026-11")).SaldoRealizado);
    }

    // ---- Isolamento ----

    [Fact]
    public async Task Lancamentos_de_outro_usuario_nao_entram_na_conta()
    {
        var eu = await NovoUsuarioAsync();
        var outro = await NovoUsuarioAsync();
        await CenarioDeReferenciaAsync(outro);
        await ReceitaAsync(eu, 100.00m, "2026-12-01", "Recebida");

        var meu = await SaldoAsync(eu, "2026-12");
        var dele = await SaldoAsync(outro, "2026-12");

        Assert.Equal(new SaldoJson("2026-12", 0m, 100.00m, 100.00m, 0m, 0m, 0m, 0m, 100.00m, 100.00m), meu);
        Assert.Equal(2699.25m, dele.SaldoProjetado);
        Assert.Equal(1799.50m, dele.SaldoRealizado);
    }

    // ---- Parâmetro mes ----

    [Fact]
    public async Task Sem_parametro_usa_o_mes_atual_no_fuso_do_usuario()
    {
        // 01/01/2027 01:30 UTC: em São Paulo ainda é 31/12/2026; em Tóquio já é 01/01/2027.
        _factory.Relogio.Agora = new DateTimeOffset(2027, 1, 1, 1, 30, 0, TimeSpan.Zero);
        var saoPaulo = await NovoUsuarioAsync(SaoPaulo);
        var toquio = await NovoUsuarioAsync("Asia/Tokyo");
        await ReceitaAsync(saoPaulo, 10.00m, "2026-12-31", "Recebida");
        await ReceitaAsync(toquio, 10.00m, "2026-12-31", "Recebida");

        var deSaoPaulo = await SaldoAsync(saoPaulo, null);
        var deToquio = await SaldoAsync(toquio, null);

        Assert.Equal("2026-12", deSaoPaulo.Mes);
        Assert.Equal(10.00m, deSaoPaulo.SaldoRealizado);
        Assert.Equal(Zerado("2027-01"), deToquio);
    }

    [Fact]
    public async Task Sem_cabecalho_de_fuso_usa_Sao_Paulo()
    {
        _factory.Relogio.Agora = new DateTimeOffset(2027, 1, 1, 1, 30, 0, TimeSpan.Zero);
        var client = await NovoUsuarioAsync(fuso: null);

        Assert.Equal("2026-12", (await SaldoAsync(client, null)).Mes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("%20")]
    public async Task Parametro_vazio_usa_o_mes_atual(string mes)
    {
        var client = await NovoUsuarioAsync();

        Assert.Equal("2026-12", (await SaldoAsync(client, mes)).Mes);
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("2026-00")]
    [InlineData("2026-1")]
    [InlineData("26-12")]
    [InlineData("2026%2F12")]
    [InlineData("12-2026")]
    [InlineData("2026-12-01")]
    [InlineData("dezembro")]
    public async Task Mes_em_formato_invalido_retorna_400(string mes)
    {
        var client = await NovoUsuarioAsync();

        var response = await client.GetAsync($"/saldo?mes={mes}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Mês inválido. Use o formato AAAA-MM.", await DetalheAsync(response));
    }

    [Fact]
    public async Task Fuso_invalido_retorna_400()
    {
        var client = await NovoUsuarioAsync("Fuso/Inexistente");

        var response = await client.GetAsync("/saldo?mes=2026-12");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Sem_login_retorna_401()
    {
        var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/saldo")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/saldo?mes=2026-12")).StatusCode);
    }

    // ---- Faturas de cartão (US07) ----

    [Fact]
    public async Task Cenario_de_referencia_com_compra_de_250_no_cartao_da_projetado_2449_25_realizado_1799_50()
    {
        var client = await NovoUsuarioAsync();
        await CenarioDeReferenciaAsync(client);
        var cartao = await client.PostAsJsonAsync("/cartoes", new { nome = "Nubank", diaFechamento = 10, diaVencimento = 17 });
        var cartaoId = (await cartao.Content.ReadFromJsonAsync<IdJson>())!.Id;
        var compra = await client.PostAsJsonAsync("/compras", new
        {
            descricao = "Mercado", categoriaId = Moradia, valor = 250.00m, dataCompra = "2026-12-09", cartaoId,
        });
        Assert.Equal(HttpStatusCode.Created, compra.StatusCode);

        var saldo = await client.GetFromJsonAsync<JsonElement>("/saldo?mes=2026-12");

        Assert.Equal("2026-12", saldo.GetProperty("mes").GetString());
        Assert.Equal("5000.00", saldo.GetProperty("totalReceitas").GetRawText());
        Assert.Equal("2300.75", saldo.GetProperty("totalDespesas").GetRawText()); // a compra não é despesa avulsa
        Assert.Equal("250.00", saldo.GetProperty("faturasCartao").GetRawText());
        Assert.Equal("2449.25", saldo.GetProperty("saldoProjetado").GetRawText()); // 5000,00 − 2300,75 − 250,00
        Assert.Equal("1799.50", saldo.GetProperty("saldoRealizado").GetRawText()); // não muda: fatura não é paga
    }

    [Fact]
    public async Task Sem_compras_as_faturas_de_cartao_ficam_zero()
    {
        var client = await NovoUsuarioAsync();
        await CenarioDeReferenciaAsync(client);

        var saldo = await client.GetFromJsonAsync<JsonElement>("/saldo?mes=2026-12");

        Assert.Equal(0m, saldo.GetProperty("faturasCartao").GetDecimal());
        Assert.Equal(2699.25m, saldo.GetProperty("saldoProjetado").GetDecimal());
    }
}
