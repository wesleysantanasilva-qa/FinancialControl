using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FinancialControl.Infrastructure;
using FinancialControl.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialControl.Tests;

/// <summary>
/// Compras parceladas pela API (US08). Relógio fixo: hoje é 17/12/2026 em São Paulo.
/// Valores e vencimentos esperados foram escritos à mão.
/// </summary>
public class ComprasParceladasTests : IClassFixture<ApiComRelogioFixo>
{
    private const string SaoPaulo = "America/Sao_Paulo";

    // IDs fixos das categorias padrão (CategoriasPadrao.cs).
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");
    private static readonly Guid Alimentacao = new("0b6f4b3e-0001-4c3a-9a10-000000000004");

    private readonly ApiComRelogioFixo _factory;

    public ComprasParceladasTests(ApiComRelogioFixo factory)
    {
        _factory = factory;
        _factory.Relogio.Agora = ApiComRelogioFixo.Inicio;
    }

    private record ParcelaJson(int Numero, decimal Valor, DateOnly Vencimento, string MesFatura, bool Travada,
        bool PodeAjustar);

    private record CompraJson(Guid Id, string Descricao, decimal Valor, DateOnly DataCompra, Guid CartaoId,
        DateOnly VencimentoFatura, string MesFatura, string? MesFaturaAjustado, int QuantidadeParcelas,
        List<ParcelaJson> Parcelas);

    private record IdJson(Guid Id);

    private async Task<HttpClient> NovoUsuarioAsync()
    {
        var client = await _factory.NovoClienteAsync();
        client.DefaultRequestHeaders.Add(RelogioDoUsuario.Cabecalho, SaoPaulo);
        return client;
    }

    private static async Task<Guid> CartaoAsync(HttpClient client, int fechamento = 10, int vencimento = 17)
    {
        var r = await client.PostAsJsonAsync("/cartoes",
            new { nome = $"Cartão {Guid.NewGuid():N}"[..20], diaFechamento = fechamento, diaVencimento = vencimento });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<IdJson>())!.Id;
    }

    private static object Corpo(Guid cartaoId, decimal valor = 250.00m, int? quantidadeParcelas = 3,
        string dataCompra = "2026-12-09", string? mesFatura = null, string descricao = "Geladeira") =>
        new { descricao, categoriaId = Alimentacao, valor, dataCompra, cartaoId, mesFatura, quantidadeParcelas };

    private static async Task<CompraJson> CriarOkAsync(HttpClient client, object corpo)
    {
        var r = await client.PostAsJsonAsync("/compras", corpo);
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<CompraJson>())!;
    }

    private static Task<HttpResponseMessage> AjustarAsync(HttpClient client, Guid id, int numero, decimal? valor) =>
        client.PutAsJsonAsync($"/compras/{id}/parcelas/{numero}", new { valor });

    private static async Task<CompraJson> AjustarOkAsync(HttpClient client, Guid id, int numero, decimal valor)
    {
        var r = await AjustarAsync(client, id, numero, valor);
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<CompraJson>())!;
    }

    private static async Task<CompraJson> ObterAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<CompraJson>($"/compras/{id}"))!;

    private static decimal[] Valores(CompraJson c) => c.Parcelas.Select(p => p.Valor).ToArray();

    private static DateOnly[] Vencimentos(CompraJson c) => c.Parcelas.Select(p => p.Vencimento).ToArray();

    private static async Task AssertErroAsync(HttpResponseMessage response, HttpStatusCode status, string detalhe)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(detalhe, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
    }

    private static async Task<JsonElement> SaldoAsync(HttpClient client, string mes) =>
        await client.GetFromJsonAsync<JsonElement>($"/saldo?mes={mes}");

    private async Task<int> ParcelasNoBancoAsync(Guid compraId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Set<Domain.Compras.Parcela>().CountAsync(p => p.CompraId == compraId);
    }

    /// <summary>Trava a parcela direto no banco, sem passar pelo pagamento de fatura (testado em FaturasTests).</summary>
    private async Task TravarNoBancoAsync(Guid compraId, int numero)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var linhas = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "Parcelas" SET "Travada" = TRUE WHERE "CompraId" = {compraId} AND "Numero" = {numero}""");
        Assert.Equal(1, linhas);
    }

    // ---- Criar ----

    [Fact]
    public async Task Cria_compra_de_250_em_3x_com_as_parcelas_e_os_vencimentos()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17);

        var compra = await CriarOkAsync(client, Corpo(cartao, 250.00m, 3));

        Assert.Equal(250.00m, compra.Valor);
        Assert.Equal(3, compra.QuantidadeParcelas);
        Assert.Equal(new DateOnly(2026, 12, 17), compra.VencimentoFatura);
        Assert.Equal("2026-12", compra.MesFatura);
        Assert.Equal(
            [
                new ParcelaJson(1, 83.34m, new DateOnly(2026, 12, 17), "2026-12", false, true),
                new ParcelaJson(2, 83.33m, new DateOnly(2027, 1, 17), "2027-01", false, true),
                new ParcelaJson(3, 83.33m, new DateOnly(2027, 2, 17), "2027-02", false, false), // a última não aceita ajuste
            ],
            compra.Parcelas);
        Assert.Equal(compra.Parcelas, (await ObterAsync(client, compra.Id)).Parcelas);
    }

    [Fact]
    public async Task Sem_o_numero_de_parcelas_a_compra_e_a_vista()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var compra = await CriarOkAsync(client, Corpo(cartao, 250.00m, quantidadeParcelas: null));

        Assert.Equal(1, compra.QuantidadeParcelas);
        Assert.Equal([new ParcelaJson(1, 250.00m, new DateOnly(2026, 12, 17), "2026-12", false, false)], compra.Parcelas);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(49)]
    [InlineData(-3)]
    public async Task Numero_de_parcelas_fora_de_1_a_48_retorna_400(int quantidade)
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var r = await client.PostAsJsonAsync("/compras", Corpo(cartao, 100.00m, quantidade));

        await AssertErroAsync(r, HttpStatusCode.BadRequest, "O número de parcelas vai de 1 a 48.");
    }

    [Fact]
    public async Task Compra_em_48x_e_aceita_com_a_ultima_parcela_em_novembro_de_2030()
    {
        var client = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(client, Corpo(await CartaoAsync(client), 1000.00m, 48));

        Assert.Equal(48, compra.Parcelas.Count);
        Assert.Equal(20.99m, compra.Parcelas[0].Valor);
        Assert.All(compra.Parcelas.Skip(1), p => Assert.Equal(20.83m, p.Valor));
        Assert.Equal(new DateOnly(2030, 11, 17), compra.Parcelas[47].Vencimento);
    }

    [Fact]
    public async Task Cinco_centavos_em_5x_e_aceito_e_em_6x_retorna_400()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var aceita = await CriarOkAsync(client, Corpo(cartao, 0.05m, 5));
        var recusada = await client.PostAsJsonAsync("/compras", Corpo(cartao, 0.05m, 6));

        Assert.Equal([0.01m, 0.01m, 0.01m, 0.01m, 0.01m], Valores(aceita));
        await AssertErroAsync(recusada, HttpStatusCode.BadRequest,
            "O valor não dá para dividir nesse número de parcelas: cada parcela precisa ser de pelo menos R$ 0,01.");
    }

    [Fact]
    public async Task Vencimento_31_cai_no_ultimo_dia_de_fevereiro_e_volta_para_31()
    {
        var client = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(client, Corpo(await CartaoAsync(client, 10, 31), 100.00m, 4));

        Assert.Equal([new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 31), new DateOnly(2027, 2, 28),
            new DateOnly(2027, 3, 31)], Vencimentos(compra));
    }

    [Fact]
    public async Task Ajuste_manual_do_mes_vale_para_a_1a_parcela_e_as_demais_acompanham()
    {
        var client = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(client, Corpo(await CartaoAsync(client, 10, 17), 90.00m, 3, mesFatura: "2027-03"));

        Assert.Equal("2027-03", compra.MesFaturaAjustado);
        Assert.Equal([new DateOnly(2027, 3, 17), new DateOnly(2027, 4, 17), new DateOnly(2027, 5, 17)],
            Vencimentos(compra));
    }

    [Fact]
    public async Task Compra_parcelada_com_data_futura_ou_cartao_inativo_e_recusada()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var futura = await client.PostAsJsonAsync("/compras", Corpo(cartao, dataCompra: "2026-12-18"));
        await client.PostAsync($"/cartoes/{cartao}/inativar", null);
        var inativo = await client.PostAsJsonAsync("/compras", Corpo(cartao));

        await AssertErroAsync(futura, HttpStatusCode.BadRequest, "A data da compra não pode ser futura.");
        await AssertErroAsync(inativo, HttpStatusCode.BadRequest, "Este cartão está inativo e não aceita novas compras.");
    }

    // ---- Lista ----

    [Fact]
    public async Task Filtro_por_mes_traz_as_compras_com_alguma_parcela_vencendo_no_mes()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17);
        var parcelada = await CriarOkAsync(client, Corpo(cartao, 250.00m, 3, descricao: "Parcelada")); // dez, jan, fev
        var avista = await CriarOkAsync(client, Corpo(cartao, 40.00m, 1, descricao: "À vista"));       // dez

        async Task<Guid[]> IdsAsync(string mes) =>
            (await client.GetFromJsonAsync<List<CompraJson>>($"/compras?mes={mes}"))!.Select(c => c.Id).ToArray();

        Assert.Equal(new[] { parcelada.Id, avista.Id }.Order(), (await IdsAsync("2026-12")).Order());
        Assert.Equal([parcelada.Id], await IdsAsync("2027-01"));
        Assert.Equal([parcelada.Id], await IdsAsync("2027-02"));
        Assert.Empty(await IdsAsync("2027-03"));
        Assert.Empty(await IdsAsync("2026-11"));
    }

    [Fact]
    public async Task Lista_devolve_cada_compra_com_todas_as_parcelas_mesmo_filtrando_pelo_mes()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17);
        await CriarOkAsync(client, Corpo(cartao, 250.00m, 3));

        var janeiro = (await client.GetFromJsonAsync<List<CompraJson>>($"/compras?mes=2027-01&cartaoId={cartao}"))!;
        var outroCartao = (await client.GetFromJsonAsync<List<CompraJson>>(
            $"/compras?mes=2027-01&cartaoId={await CartaoAsync(client)}"))!;

        var compra = Assert.Single(janeiro);
        Assert.Equal([83.34m, 83.33m, 83.33m], Valores(compra));
        Assert.Empty(outroCartao);
    }

    // ---- Saldo ----

    private static async Task CenarioDeReferenciaAsync(HttpClient client)
    {
        async Task Post(string url, object corpo) =>
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(url, corpo)).StatusCode);

        await Post("/receitas", new { descricao = "Salário", categoriaId = Salario, valor = 3000.00m, data = "2026-12-05", status = "Recebida" });
        await Post("/receitas", new { descricao = "Freela", categoriaId = Salario, valor = 2000.00m, data = "2026-12-20", status = "Prevista" });
        var paga = await client.PostAsJsonAsync("/despesas",
            new { descricao = "Aluguel", categoriaId = Moradia, valor = 1200.50m, vencimento = "2026-12-10" });
        var idPaga = (await paga.Content.ReadFromJsonAsync<IdJson>())!.Id;
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync($"/despesas/{idPaga}/pagamento", new { dataPagamento = "2026-12-10" })).StatusCode);
        await Post("/despesas", new { descricao = "Luz", categoriaId = Moradia, valor = 800.25m, vencimento = "2026-12-20" });
        await Post("/despesas", new { descricao = "Água", categoriaId = Moradia, valor = 300.00m, vencimento = "2026-12-15" });
    }

    [Fact]
    public async Task Cenario_de_referencia_com_250_em_3x_distribui_as_parcelas_pelos_meses()
    {
        var client = await NovoUsuarioAsync();
        await CenarioDeReferenciaAsync(client);
        await CriarOkAsync(client, Corpo(await CartaoAsync(client, 10, 17), 250.00m, 3));

        var dezembro = await SaldoAsync(client, "2026-12");
        var janeiro = await SaldoAsync(client, "2027-01");
        var fevereiro = await SaldoAsync(client, "2027-02");

        Assert.Equal(83.34m, dezembro.GetProperty("faturasCartao").GetDecimal());
        Assert.Equal(2615.91m, dezembro.GetProperty("saldoProjetado").GetDecimal());   // 5000,00 − 2300,75 − 83,34
        Assert.Equal(1799.50m, dezembro.GetProperty("saldoRealizado").GetDecimal());   // 3000,00 − 1200,50
        Assert.Equal(83.33m, janeiro.GetProperty("faturasCartao").GetDecimal());
        Assert.Equal(-83.33m, janeiro.GetProperty("saldoProjetado").GetDecimal());
        Assert.Equal(0m, janeiro.GetProperty("saldoRealizado").GetDecimal());
        Assert.Equal(83.33m, fevereiro.GetProperty("faturasCartao").GetDecimal());
        Assert.Equal(-83.33m, fevereiro.GetProperty("saldoProjetado").GetDecimal());
    }

    [Fact]
    public async Task Cenario_de_referencia_com_250_a_vista_continua_dando_2449_25()
    {
        var client = await NovoUsuarioAsync();
        await CenarioDeReferenciaAsync(client);
        await CriarOkAsync(client, Corpo(await CartaoAsync(client, 10, 17), 250.00m, 1));

        var dezembro = await SaldoAsync(client, "2026-12");
        var janeiro = await SaldoAsync(client, "2027-01");

        Assert.Equal(250.00m, dezembro.GetProperty("faturasCartao").GetDecimal());
        Assert.Equal(2449.25m, dezembro.GetProperty("saldoProjetado").GetDecimal());
        Assert.Equal(0m, janeiro.GetProperty("faturasCartao").GetDecimal());
    }

    [Fact]
    public async Task Parcela_ajustada_muda_o_saldo_de_cada_mes()
    {
        var client = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(client, Corpo(await CartaoAsync(client, 10, 17), 250.00m, 3));

        await AjustarOkAsync(client, compra.Id, 1, 100.00m);

        Assert.Equal(100.00m, (await SaldoAsync(client, "2026-12")).GetProperty("faturasCartao").GetDecimal());
        Assert.Equal(75.00m, (await SaldoAsync(client, "2027-01")).GetProperty("faturasCartao").GetDecimal());
        Assert.Equal(75.00m, (await SaldoAsync(client, "2027-02")).GetProperty("faturasCartao").GetDecimal());
    }

    // ---- Ajuste manual de parcela (250,00 em 3x = 83,34 / 83,33 / 83,33) ----

    [Fact]
    public async Task Ajustar_a_parcela_1_para_100_deixa_75_e_75()
    {
        var client = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(client, Corpo(await CartaoAsync(client)));

        var ajustada = await AjustarOkAsync(client, compra.Id, 1, 100.00m);

        Assert.Equal([100.00m, 75.00m, 75.00m], Valores(ajustada));
        Assert.Equal(250.00m, ajustada.Valor);
        Assert.Equal(Vencimentos(compra), Vencimentos(ajustada));
        Assert.Equal([100.00m, 75.00m, 75.00m], Valores(await ObterAsync(client, compra.Id)));
    }

    [Fact]
    public async Task Ajustar_a_parcela_2_para_83_passa_a_diferenca_para_a_3()
    {
        var client = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(client, Corpo(await CartaoAsync(client)));

        var ajustada = await AjustarOkAsync(client, compra.Id, 2, 83.00m);

        Assert.Equal([83.34m, 83.00m, 83.66m], Valores(ajustada));
    }

    [Fact]
    public async Task Ajustar_a_ultima_parcela_retorna_400()
    {
        var client = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(client, Corpo(await CartaoAsync(client)));

        var r = await AjustarAsync(client, compra.Id, 3, 80.00m);

        await AssertErroAsync(r, HttpStatusCode.BadRequest,
            "Não há parcelas depois desta para receber a diferença. Ajuste uma parcela anterior ou edite a compra.");
        Assert.Equal([83.34m, 83.33m, 83.33m], Valores(await ObterAsync(client, compra.Id)));
    }

    [Fact]
    public async Task Ajustar_a_parcela_2_para_250_retorna_400_e_nada_muda()
    {
        var client = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(client, Corpo(await CartaoAsync(client)));

        var r = await AjustarAsync(client, compra.Id, 2, 250.00m);

        await AssertErroAsync(r, HttpStatusCode.BadRequest,
            "Com esse valor, alguma das parcelas seguintes ficaria abaixo de R$ 0,01.");
        Assert.Equal([83.34m, 83.33m, 83.33m], Valores(await ObterAsync(client, compra.Id)));
    }

    [Theory]
    [InlineData("0", "O valor deve ser maior que zero.")]
    [InlineData("-10.00", "O valor deve ser maior que zero.")]
    [InlineData("10.001", "O valor deve ter no máximo 2 casas decimais.")]
    public async Task Ajuste_com_valor_invalido_retorna_400(string valor, string mensagem)
    {
        var client = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(client, Corpo(await CartaoAsync(client)));

        var r = await AjustarAsync(client, compra.Id, 1,
            decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture));

        await AssertErroAsync(r, HttpStatusCode.BadRequest, mensagem);
    }

    [Fact]
    public async Task Ajuste_sem_valor_retorna_400()
    {
        var client = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(client, Corpo(await CartaoAsync(client)));

        var r = await AjustarAsync(client, compra.Id, 1, null);

        await AssertErroAsync(r, HttpStatusCode.BadRequest, "Informe o valor da compra.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public async Task Ajuste_de_parcela_inexistente_retorna_404(int numero)
    {
        var client = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(client, Corpo(await CartaoAsync(client)));

        var r = await AjustarAsync(client, compra.Id, numero, 10.00m);

        await AssertErroAsync(r, HttpStatusCode.NotFound, "Parcela não encontrada.");
    }

    [Fact]
    public async Task Parcela_travada_recusa_ajuste_com_409()
    {
        var client = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(client, Corpo(await CartaoAsync(client)));
        await TravarNoBancoAsync(compra.Id, 1);

        var r = await AjustarAsync(client, compra.Id, 1, 100.00m);

        await AssertErroAsync(r, HttpStatusCode.Conflict, "Esta parcela está numa fatura já paga e não pode ser alterada.");
        var atual = await ObterAsync(client, compra.Id);
        Assert.True(atual.Parcelas[0].Travada);
        Assert.Equal([false, true, false], atual.Parcelas.Select(p => p.PodeAjustar));
        Assert.Equal([83.34m, 83.33m, 83.33m], Valores(atual));
    }

    [Fact]
    public async Task Com_a_ultima_parcela_travada_a_penultima_tambem_nao_pode_ser_ajustada()
    {
        var client = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(client, Corpo(await CartaoAsync(client)));
        await TravarNoBancoAsync(compra.Id, 3);

        var atual = await ObterAsync(client, compra.Id);
        var r = await AjustarAsync(client, compra.Id, 2, 80.00m);

        Assert.Equal([true, false, false], atual.Parcelas.Select(p => p.PodeAjustar));
        await AssertErroAsync(r, HttpStatusCode.BadRequest,
            "Não há parcelas depois desta para receber a diferença. Ajuste uma parcela anterior ou edite a compra.");
    }

    [Fact]
    public async Task Compra_com_parcela_travada_recusa_mudar_as_parcelas_e_ser_excluida_com_409()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var compra = await CriarOkAsync(client, Corpo(cartao));
        await TravarNoBancoAsync(compra.Id, 1);

        var editarValor = await client.PutAsJsonAsync($"/compras/{compra.Id}", Corpo(cartao, 300.00m, 3));
        var excluir = await client.DeleteAsync($"/compras/{compra.Id}");
        var editarNome = await client.PutAsJsonAsync($"/compras/{compra.Id}", Corpo(cartao, descricao: "Geladeira nova"));

        await AssertErroAsync(editarValor, HttpStatusCode.Conflict, "Esta parcela está numa fatura já paga e não pode ser alterada.");
        await AssertErroAsync(excluir, HttpStatusCode.Conflict, "Esta parcela está numa fatura já paga e não pode ser alterada.");
        Assert.Equal(HttpStatusCode.OK, editarNome.StatusCode);
        var atual = await ObterAsync(client, compra.Id);
        Assert.Equal("Geladeira nova", atual.Descricao);
        Assert.Equal([83.34m, 83.33m, 83.33m], Valores(atual));
    }

    // ---- Editar e excluir ----

    [Fact]
    public async Task Editar_a_compra_gera_as_parcelas_de_novo_com_os_novos_vencimentos()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17);
        var compra = await CriarOkAsync(client, Corpo(cartao, 250.00m, 3));
        await AjustarOkAsync(client, compra.Id, 1, 100.00m);

        // 10/12 é o dia do fechamento: a 1ª parcela vai para 17/01/2027. 100,00 em 4x = 25,00 cada.
        var r = await client.PutAsJsonAsync($"/compras/{compra.Id}", Corpo(cartao, 100.00m, 4, dataCompra: "2026-12-10"));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var editada = (await r.Content.ReadFromJsonAsync<CompraJson>())!;
        Assert.Equal(
            [
                new ParcelaJson(1, 25.00m, new DateOnly(2027, 1, 17), "2027-01", false, true),
                new ParcelaJson(2, 25.00m, new DateOnly(2027, 2, 17), "2027-02", false, true),
                new ParcelaJson(3, 25.00m, new DateOnly(2027, 3, 17), "2027-03", false, true),
                new ParcelaJson(4, 25.00m, new DateOnly(2027, 4, 17), "2027-04", false, false),
            ],
            editada.Parcelas);
        Assert.Equal(editada.Parcelas, (await ObterAsync(client, compra.Id)).Parcelas);
        Assert.Equal(4, await ParcelasNoBancoAsync(compra.Id));
        Assert.Equal(0m, (await SaldoAsync(client, "2026-12")).GetProperty("faturasCartao").GetDecimal());
        Assert.Equal(25.00m, (await SaldoAsync(client, "2027-04")).GetProperty("faturasCartao").GetDecimal());
    }

    [Fact]
    public async Task Editar_para_menos_parcelas_apaga_as_que_sobram()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17);
        var compra = await CriarOkAsync(client, Corpo(cartao, 250.00m, 3));

        var r = await client.PutAsJsonAsync($"/compras/{compra.Id}", Corpo(cartao, 250.00m, 1));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal([250.00m], Valores((await r.Content.ReadFromJsonAsync<CompraJson>())!));
        Assert.Equal(1, await ParcelasNoBancoAsync(compra.Id));
        Assert.Equal(0m, (await SaldoAsync(client, "2027-01")).GetProperty("faturasCartao").GetDecimal());
    }

    [Fact]
    public async Task Editar_com_numero_de_parcelas_invalido_retorna_400_e_nada_muda()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var compra = await CriarOkAsync(client, Corpo(cartao, 250.00m, 3));

        var r = await client.PutAsJsonAsync($"/compras/{compra.Id}", Corpo(cartao, 250.00m, 49));

        await AssertErroAsync(r, HttpStatusCode.BadRequest, "O número de parcelas vai de 1 a 48.");
        Assert.Equal([83.34m, 83.33m, 83.33m], Valores(await ObterAsync(client, compra.Id)));
    }

    [Fact]
    public async Task Excluir_a_compra_apaga_todas_as_parcelas()
    {
        var client = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(client, Corpo(await CartaoAsync(client), 250.00m, 3));
        Assert.Equal(3, await ParcelasNoBancoAsync(compra.Id));

        var r = await client.DeleteAsync($"/compras/{compra.Id}");

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Equal(0, await ParcelasNoBancoAsync(compra.Id));
        Assert.Equal(0m, (await SaldoAsync(client, "2027-01")).GetProperty("faturasCartao").GetDecimal());
    }

    // ---- Isolamento ----

    [Fact]
    public async Task Compra_e_parcela_de_outro_usuario_retornam_404()
    {
        var dono = await NovoUsuarioAsync();
        var outro = await NovoUsuarioAsync();
        var compra = await CriarOkAsync(dono, Corpo(await CartaoAsync(dono), 250.00m, 3));

        var obter = await outro.GetAsync($"/compras/{compra.Id}");
        var ajustar = await AjustarAsync(outro, compra.Id, 1, 100.00m);
        var editar = await outro.PutAsJsonAsync($"/compras/{compra.Id}", Corpo(await CartaoAsync(outro)));
        var excluir = await outro.DeleteAsync($"/compras/{compra.Id}");

        await AssertErroAsync(obter, HttpStatusCode.NotFound, "Compra não encontrada.");
        await AssertErroAsync(ajustar, HttpStatusCode.NotFound, "Compra não encontrada.");
        await AssertErroAsync(editar, HttpStatusCode.NotFound, "Compra não encontrada.");
        await AssertErroAsync(excluir, HttpStatusCode.NotFound, "Compra não encontrada.");
        Assert.Empty((await outro.GetFromJsonAsync<List<CompraJson>>("/compras?mes=2027-01"))!);
        Assert.Equal(0m, (await SaldoAsync(outro, "2027-01")).GetProperty("faturasCartao").GetDecimal());
        Assert.Equal([83.34m, 83.33m, 83.33m], Valores(await ObterAsync(dono, compra.Id)));
    }

    [Fact]
    public async Task Ajuste_de_parcela_sem_login_retorna_401()
    {
        var r = await AjustarAsync(_factory.CreateClient(), Guid.NewGuid(), 1, 10.00m);

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }
}
