using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FinancialControl.Web;

namespace FinancialControl.Tests;

/// <summary>
/// GET /planejamento (US12). Relógio fixo: hoje é 20/03/2027 em São Paulo (meio-dia), salvo onde o teste muda.
/// Cartão A: fecha dia 25 e vence dia 30, então compras de 01 a 24/03 caem na fatura que vence em 30/03/2027.
/// Valores esperados calculados à mão e escritos nos testes.
/// </summary>
public class PlanejamentoTests : IClassFixture<ApiComRelogioFixo>
{
    private const string SaoPaulo = "America/Sao_Paulo";

    // IDs fixos das categorias padrão (CategoriasPadrao.cs).
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");
    private static readonly Guid Lazer = new("0b6f4b3e-0001-4c3a-9a10-000000000007");

    private readonly ApiComRelogioFixo _factory;

    public PlanejamentoTests(ApiComRelogioFixo factory)
    {
        _factory = factory;
        Hoje("2027-03-20");
    }

    private record IdJson(Guid Id);

    private record ConsumoJson(decimal Despesas, decimal Faturas, decimal Total);

    private record InvestimentosJson(decimal Aportes, decimal? Percentual);

    private record VencimentoJson(string Tipo, string Descricao, DateOnly Vencimento, decimal Valor, string Status,
        Guid? CartaoId, string? CartaoNome);

    private record VencimentosJson(decimal TotalAPagar, List<VencimentoJson> Itens);

    private record VariacaoJson(decimal Atual, decimal Anterior, decimal Diferenca, decimal? VariacaoPercentual);

    private record ComparacaoJson(string MesAnterior, VariacaoJson Receitas, VariacaoJson Consumo,
        VariacaoJson SaldoProjetado);

    private record CategoriaJson(Guid? CategoriaId, string Nome, decimal Valor, decimal Percentual);

    private record CategoriasJson(List<CategoriaJson> Itens);

    private record ParteJson(decimal Valor, decimal? Percentual);

    private record FixoVariavelJson(ParteJson Fixo, ParteJson Variavel);

    private record PlanejamentoJson(string Mes, decimal TotalReceitas, ConsumoJson Consumo, decimal? PercentualConsumo,
        string? Nivel, bool SemReceita, InvestimentosJson Investimentos, decimal SaldoProjetado,
        VencimentosJson Vencimentos, ComparacaoJson Comparacao, CategoriasJson Categorias, FixoVariavelJson FixoVariavel);

    private record SaldoJson(string Mes, decimal SaldoProjetado);

    private record DespesaJson(Guid Id, string Descricao, Guid? RecorrenciaId);

    private record CompraJson(Guid Id, string Descricao, Guid? RecorrenciaId);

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

    private static async Task<T> CriarAsync<T>(HttpClient client, string url, object corpo)
    {
        var r = await client.PostAsJsonAsync(url, corpo);
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<Guid> CartaoAAsync(HttpClient client) =>
        (await CriarAsync<IdJson>(client, "/cartoes", new { nome = "Cartão A", diaFechamento = 25, diaVencimento = 30 })).Id;

    private static async Task<Guid> CategoriaMercadoAsync(HttpClient client) =>
        (await CriarAsync<IdJson>(client, "/categorias", new { nome = "Mercado", tipo = "Despesa" })).Id;

    private static Task<IdJson> ReceitaAsync(HttpClient client, decimal valor, string data, string status,
        string? mesReferencia = null) =>
        CriarAsync<IdJson>(client, "/receitas",
            new { descricao = "Salário", categoriaId = Salario, valor, data, status, mesReferencia });

    private static Task<IdJson> DespesaAsync(HttpClient client, string descricao, decimal valor, string vencimento,
        Guid categoriaId, bool repetir = false) =>
        CriarAsync<IdJson>(client, "/despesas",
            new { descricao, categoriaId, valor, vencimento, repetirTodoMes = repetir ? true : (bool?)null });

    private static Task<IdJson> CompraAsync(HttpClient client, Guid cartaoId, string descricao, decimal valor,
        string dataCompra, Guid categoriaId, bool repetir = false, string? mesFatura = null) =>
        CriarAsync<IdJson>(client, "/compras",
            new
            {
                descricao, categoriaId, valor, dataCompra, cartaoId, mesFatura, quantidadeParcelas = 1,
                repetirTodoMes = repetir ? true : (bool?)null,
            });

    private static async Task PagarDespesaAsync(HttpClient client, Guid id, string data)
    {
        var r = await client.PostAsJsonAsync($"/despesas/{id}/pagamento", new { dataPagamento = data });
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
    }

    private static async Task<PlanejamentoJson> PlanejamentoAsync(HttpClient client, string? mes)
    {
        var r = await client.GetAsync(mes is null ? "/planejamento" : $"/planejamento?mes={mes}");
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<PlanejamentoJson>())!;
    }

    /// <summary>
    /// Cenário principal do mês 2027-03 (hoje 20/03/2027) e o mês anterior 2027-02. Devolve o cartão A.
    /// </summary>
    private static async Task<Guid> CenarioPrincipalAsync(HttpClient client)
    {
        var cartao = await CartaoAAsync(client);
        var mercado = await CategoriaMercadoAsync(client);

        // Março: receitas 4.000,00 (recebida) + 1.000,00 (prevista).
        await ReceitaAsync(client, 4000.00m, "2027-03-05", "Recebida");
        await ReceitaAsync(client, 1000.00m, "2027-03-25", "Prevista");

        // Despesas: Aluguel (recorrente, paga), Reparo (avulsa, atrasada), Academia (recorrente, pendente).
        var aluguel = await DespesaAsync(client, "Aluguel", 1200.00m, "2027-03-05", Moradia, repetir: true);
        await PagarDespesaAsync(client, aluguel.Id, "2027-03-05");
        await DespesaAsync(client, "Reparo", 300.00m, "2027-03-10", Moradia);
        await DespesaAsync(client, "Academia", 500.00m, "2027-03-22", Lazer, repetir: true);

        // Fatura do cartão A que vence em 30/03 (aberta até 25/03): Supermercado (avulsa) + Assinatura (recorrente).
        await CompraAsync(client, cartao, "Supermercado", 700.00m, "2027-03-05", mercado);
        await CompraAsync(client, cartao, "Assinatura", 300.00m, "2027-03-06", Lazer, repetir: true);
        // Compra de 400,00 com fatura ajustada para abril: não entra em março.
        await CompraAsync(client, cartao, "Notebook", 400.00m, "2027-03-07", mercado, mesFatura: "2027-04");

        // Fevereiro: receitas 4.000,00 e despesas 3.600,00.
        await ReceitaAsync(client, 4000.00m, "2027-02-05", "Recebida");
        await DespesaAsync(client, "Aluguel antigo", 2000.00m, "2027-02-05", Moradia);
        await DespesaAsync(client, "Viagem", 1600.00m, "2027-02-15", Lazer);
        return cartao;
    }

    // =====================================================================================================
    // Cenário principal
    // =====================================================================================================

    [Fact]
    public async Task Cenario_principal_compromete_60_porcento_normal_com_consumo_de_3000()
    {
        var client = await NovoUsuarioAsync();
        await CenarioPrincipalAsync(client);

        var p = await PlanejamentoAsync(client, "2027-03");

        Assert.Equal("2027-03", p.Mes);
        Assert.Equal(5000.00m, p.TotalReceitas);
        Assert.Equal(new ConsumoJson(2000.00m, 1000.00m, 3000.00m), p.Consumo);
        Assert.Equal(60.00m, p.PercentualConsumo);
        Assert.Equal("Normal", p.Nivel);
        Assert.False(p.SemReceita);
        Assert.Equal(new InvestimentosJson(0.00m, 0.00m), p.Investimentos);
        Assert.Equal(2000.00m, p.SaldoProjetado);
    }

    [Fact]
    public async Task Cenario_principal_lista_os_3_vencimentos_em_aberto_e_total_a_pagar_1800()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CenarioPrincipalAsync(client);

        var v = (await PlanejamentoAsync(client, "2027-03")).Vencimentos;

        Assert.Equal(
        [
            new VencimentoJson("Despesa", "Reparo", D("2027-03-10"), 300.00m, "Atrasada", null, null),
            new VencimentoJson("Despesa", "Academia", D("2027-03-22"), 500.00m, "Pendente", null, null),
            new VencimentoJson("Fatura", "Fatura Cartão A", D("2027-03-30"), 1000.00m, "Aberta", cartao, "Cartão A"),
        ], v.Itens);
        Assert.Equal(1800.00m, v.TotalAPagar);
    }

    [Fact]
    public async Task Cenario_principal_soma_categorias_pelas_compras_da_fatura_e_separa_fixo_de_variavel()
    {
        var client = await NovoUsuarioAsync();
        await CenarioPrincipalAsync(client);

        var p = await PlanejamentoAsync(client, "2027-03");

        Assert.Equal(
        [
            ("Moradia", 1500.00m, 50.00m),  // Aluguel 1.200 + Reparo 300
            ("Lazer", 800.00m, 26.67m),     // Academia 500 + Assinatura 300
            ("Mercado", 700.00m, 23.33m),   // Supermercado
        ], p.Categorias.Itens.Select(c => (c.Nome, c.Valor, c.Percentual)));
        Assert.Equal(Moradia, p.Categorias.Itens[0].CategoriaId);
        Assert.DoesNotContain(p.Categorias.Itens, c => c.Nome.Contains("Fatura"));
        Assert.Equal(new FixoVariavelJson(new ParteJson(2000.00m, 66.67m), new ParteJson(1000.00m, 33.33m)),
            p.FixoVariavel);
    }

    [Fact]
    public async Task Cenario_principal_compara_com_fevereiro()
    {
        var client = await NovoUsuarioAsync();
        await CenarioPrincipalAsync(client);

        var c = (await PlanejamentoAsync(client, "2027-03")).Comparacao;

        Assert.Equal("2027-02", c.MesAnterior);
        Assert.Equal(new VariacaoJson(5000.00m, 4000.00m, 1000.00m, 25.00m), c.Receitas);
        Assert.Equal(new VariacaoJson(3000.00m, 3600.00m, -600.00m, -16.67m), c.Consumo);
        Assert.Equal(new VariacaoJson(2000.00m, 400.00m, 1600.00m, 400.00m), c.SaldoProjetado);
    }

    [Fact]
    public async Task Invariantes_saldo_igual_ao_do_saldo_e_somas_iguais_ao_consumo()
    {
        var client = await NovoUsuarioAsync();
        await CenarioPrincipalAsync(client);

        foreach (var mes in new[] { "2027-02", "2027-03", "2027-04" })
        {
            var p = await PlanejamentoAsync(client, mes);
            var saldo = (await client.GetFromJsonAsync<SaldoJson>($"/saldo?mes={mes}"))!;

            Assert.Equal(p.TotalReceitas - p.Consumo.Total - p.Investimentos.Aportes, p.SaldoProjetado);
            Assert.Equal(saldo.SaldoProjetado, p.SaldoProjetado);
            Assert.Equal(p.Consumo.Total, p.Categorias.Itens.Sum(c => c.Valor));
            Assert.Equal(p.Consumo.Total, p.FixoVariavel.Fixo.Valor + p.FixoVariavel.Variavel.Valor);
        }
    }

    [Fact]
    public async Task Abril_tem_a_compra_de_400_e_a_assinatura_da_recorrencia()
    {
        var client = await NovoUsuarioAsync();
        await CenarioPrincipalAsync(client);

        var p = await PlanejamentoAsync(client, "2027-04");

        // Abril: fatura com Notebook 400 + Assinatura 300; despesas Aluguel 1.200 e Academia 500 (ocorrências).
        Assert.Equal(new ConsumoJson(1700.00m, 700.00m, 2400.00m), p.Consumo);
        Assert.Equal(2000.00m, p.FixoVariavel.Fixo.Valor); // 1.200 + 500 + 300
        Assert.True(p.SemReceita);
        Assert.Null(p.PercentualConsumo);
    }

    [Fact]
    public async Task Fatura_paga_continua_no_consumo_e_nas_categorias_mas_sai_dos_vencimentos()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CenarioPrincipalAsync(client);
        Hoje("2027-03-26"); // a fatura fechou em 25/03 e pode ser paga
        var r = await client.PostAsJsonAsync($"/faturas/{cartao}/2027-03/pagamento", new { dataPagamento = "2027-03-26" });
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());

        var p = await PlanejamentoAsync(client, "2027-03");

        Assert.Equal(new ConsumoJson(2000.00m, 1000.00m, 3000.00m), p.Consumo);
        Assert.Equal(800.00m, p.Categorias.Itens.Single(c => c.Nome == "Lazer").Valor);
        Assert.Equal(700.00m, p.Categorias.Itens.Single(c => c.Nome == "Mercado").Valor);
        Assert.Equal(
        [
            new VencimentoJson("Despesa", "Reparo", D("2027-03-10"), 300.00m, "Atrasada", null, null),
            new VencimentoJson("Despesa", "Academia", D("2027-03-22"), 500.00m, "Atrasada", null, null),
        ], p.Vencimentos.Itens);
        Assert.Equal(800.00m, p.Vencimentos.TotalAPagar);
    }

    [Fact]
    public async Task Fatura_fechada_aparece_com_status_fechada()
    {
        var client = await NovoUsuarioAsync();
        await CenarioPrincipalAsync(client);
        Hoje("2027-03-26");

        var fatura = (await PlanejamentoAsync(client, "2027-03")).Vencimentos.Itens.Single(i => i.Tipo == "Fatura");

        Assert.Equal("Fechada", fatura.Status);
    }

    // =====================================================================================================
    // Meses sem receita, vazios e sem mês anterior
    // =====================================================================================================

    [Fact]
    public async Task Mes_sem_receita_e_com_despesa_de_500_fica_sem_receita_e_mantem_o_consumo()
    {
        var client = await NovoUsuarioAsync();
        await DespesaAsync(client, "Conserto", 500.00m, "2027-05-10", Moradia);

        var p = await PlanejamentoAsync(client, "2027-05");

        Assert.True(p.SemReceita);
        Assert.Null(p.PercentualConsumo);
        Assert.Null(p.Nivel);
        Assert.Null(p.Investimentos.Percentual);
        Assert.Equal(new ConsumoJson(500.00m, 0.00m, 500.00m), p.Consumo);
        Assert.Equal(-500.00m, p.SaldoProjetado);
    }

    [Fact]
    public async Task Mes_totalmente_vazio_tem_tudo_zerado_e_percentuais_nulos()
    {
        var client = await NovoUsuarioAsync();

        var p = await PlanejamentoAsync(client, "2027-06");

        Assert.True(p.SemReceita);
        Assert.Equal(0.00m, p.TotalReceitas);
        Assert.Equal(new ConsumoJson(0.00m, 0.00m, 0.00m), p.Consumo);
        Assert.Null(p.PercentualConsumo);
        Assert.Null(p.Nivel);
        Assert.Empty(p.Vencimentos.Itens);
        Assert.Equal(0.00m, p.Vencimentos.TotalAPagar);
        Assert.Empty(p.Categorias.Itens);
        Assert.Equal(new FixoVariavelJson(new ParteJson(0.00m, null), new ParteJson(0.00m, null)), p.FixoVariavel);
        Assert.Equal(new VariacaoJson(0.00m, 0.00m, 0.00m, null), p.Comparacao.Receitas);
        Assert.Equal(new VariacaoJson(0.00m, 0.00m, 0.00m, null), p.Comparacao.Consumo);
        Assert.Equal(new VariacaoJson(0.00m, 0.00m, 0.00m, null), p.Comparacao.SaldoProjetado);
    }

    [Fact]
    public async Task Mes_anterior_sem_dados_deixa_as_variacoes_nulas_sem_erro()
    {
        var client = await NovoUsuarioAsync();
        await ReceitaAsync(client, 3000.00m, "2027-07-05", "Prevista");
        await DespesaAsync(client, "Conta", 1000.00m, "2027-07-10", Moradia);

        var c = (await PlanejamentoAsync(client, "2027-07")).Comparacao;

        Assert.Equal("2027-06", c.MesAnterior);
        Assert.Equal(new VariacaoJson(3000.00m, 0.00m, 3000.00m, null), c.Receitas);
        Assert.Equal(new VariacaoJson(1000.00m, 0.00m, 1000.00m, null), c.Consumo);
        Assert.Equal(new VariacaoJson(2000.00m, 0.00m, 2000.00m, null), c.SaldoProjetado);
    }

    [Fact]
    public async Task Sem_o_parametro_usa_o_mes_atual_do_usuario()
    {
        var client = await NovoUsuarioAsync();
        await ReceitaAsync(client, 1000.00m, "2027-03-05", "Recebida");

        var p = await PlanejamentoAsync(client, null);

        Assert.Equal("2027-03", p.Mes);
        Assert.Equal(1000.00m, p.TotalReceitas);
    }

    // =====================================================================================================
    // Mês de referência, recorrências excluídas e geradas sob demanda
    // =====================================================================================================

    [Fact]
    public async Task Receita_de_dezembro_com_referencia_em_janeiro_conta_so_em_janeiro()
    {
        var client = await NovoUsuarioAsync();
        await ReceitaAsync(client, 3000.00m, "2026-12-28", "Recebida", mesReferencia: "2027-01");

        Assert.Equal(0.00m, (await PlanejamentoAsync(client, "2026-12")).TotalReceitas);
        var janeiro = await PlanejamentoAsync(client, "2027-01");
        Assert.Equal(3000.00m, janeiro.TotalReceitas);
        Assert.Equal(new VariacaoJson(3000.00m, 0.00m, 3000.00m, null), janeiro.Comparacao.Receitas);
    }

    [Fact]
    public async Task Ocorrencias_de_recorrencias_excluidas_continuam_contando_como_fixo()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAAsync(client);
        await DespesaAsync(client, "Internet", 150.00m, "2027-03-05", Moradia, repetir: true);
        await CompraAsync(client, cartao, "Streaming", 50.00m, "2027-03-05", Lazer, repetir: true);
        await DespesaAsync(client, "Farmácia", 100.00m, "2027-03-08", Moradia);

        var recorrencias = (await client.GetFromJsonAsync<List<IdJson>>("/recorrencias"))!;
        Assert.Equal(2, recorrencias.Count);
        foreach (var r in recorrencias)
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/recorrencias/{r.Id}")).StatusCode);

        // As de 05/03 (antes de hoje) ficaram, desvinculadas; as futuras foram removidas.
        var despesas = (await client.GetFromJsonAsync<List<DespesaJson>>("/despesas"))!;
        Assert.All(despesas, d => Assert.Null(d.RecorrenciaId));
        Assert.Equal(["Farmácia", "Internet"], despesas.Select(d => d.Descricao).Order());
        var compra = Assert.Single((await client.GetFromJsonAsync<List<CompraJson>>("/compras"))!);
        Assert.Null(compra.RecorrenciaId);

        var p = await PlanejamentoAsync(client, "2027-03");

        Assert.Equal(300.00m, p.Consumo.Total);                                       // 150 + 50 + 100
        Assert.Equal(new ParteJson(200.00m, 66.67m), p.FixoVariavel.Fixo);            // 150 + 50
        Assert.Equal(new ParteJson(100.00m, 33.33m), p.FixoVariavel.Variavel);
    }

    [Fact]
    public async Task Recorrencias_geradas_sob_demanda_entram_no_mes_certo()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAAsync(client);
        await CriarAsync<IdJson>(client, "/recorrencias", new
        {
            tipo = "Despesa", descricao = "Condomínio", categoriaId = Moradia, valor = 450.00m, diaDoMes = 10,
            inicio = "2027-03-01",
        });
        await CriarAsync<IdJson>(client, "/recorrencias", new
        {
            tipo = "CompraCartao", descricao = "Música", categoriaId = Lazer, valor = 25.00m, diaDoMes = 5,
            inicio = "2027-03-01", cartaoId = cartao,
        });

        // Hoje 20/03/2027: a janela vai até 2029-03; abril de 2029 ainda não tem ocorrências.
        Assert.Equal(0.00m, (await PlanejamentoAsync(client, "2029-04")).Consumo.Total);

        // Um mês depois, a janela chega a 2029-04: o próprio /planejamento gera as ocorrências.
        Hoje("2027-04-20");
        var p = await PlanejamentoAsync(client, "2029-04");

        Assert.Equal(new ConsumoJson(450.00m, 25.00m, 475.00m), p.Consumo);
        Assert.Equal(new ParteJson(475.00m, 100.00m), p.FixoVariavel.Fixo);
        Assert.Equal(
        [
            new VencimentoJson("Despesa", "Condomínio", D("2029-04-10"), 450.00m, "Pendente", null, null),
            new VencimentoJson("Fatura", "Fatura Cartão A", D("2029-04-30"), 25.00m, "Aberta", cartao, "Cartão A"),
        ], p.Vencimentos.Itens);
        // E o mês anterior (2029-03, já gerado antes) tem as mesmas duas ocorrências.
        Assert.Equal(new VariacaoJson(475.00m, 475.00m, 0.00m, 0.00m), p.Comparacao.Consumo);
    }

    [Fact]
    public async Task Mais_de_7_categorias_agrupam_as_menores_em_outras_categorias()
    {
        var client = await NovoUsuarioAsync();
        var valores = new[] { 800m, 700m, 600m, 500m, 400m, 300m, 200m, 100m };
        for (var i = 0; i < valores.Length; i++)
        {
            var categoria = (await CriarAsync<IdJson>(client, "/categorias", new { nome = $"Cat {i + 1}", tipo = "Despesa" })).Id;
            await DespesaAsync(client, $"Gasto {i + 1}", valores[i], "2027-08-10", categoria);
        }

        var itens = (await PlanejamentoAsync(client, "2027-08")).Categorias.Itens;

        Assert.Equal(
        [
            ("Cat 1", 800.00m, 22.22m), ("Cat 2", 700.00m, 19.44m), ("Cat 3", 600.00m, 16.67m),
            ("Cat 4", 500.00m, 13.89m), ("Cat 5", 400.00m, 11.11m), ("Cat 6", 300.00m, 8.33m),
            ("Outras categorias", 300.00m, 8.33m),
        ], itens.Select(c => (c.Nome, c.Valor, c.Percentual)));
        Assert.Null(itens[^1].CategoriaId);
    }

    // =====================================================================================================
    // Validações e isolamento
    // =====================================================================================================

    [Theory]
    [InlineData("2027-13")]
    [InlineData("2027-3")]
    [InlineData("marco")]
    [InlineData("0001-01")]
    public async Task Mes_invalido_da_400(string mes)
    {
        var client = await NovoUsuarioAsync();
        var r = await client.GetAsync($"/planejamento?mes={mes}");
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("Mês inválido. Use o formato AAAA-MM.",
            (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Fuso_invalido_da_400()
    {
        var client = await _factory.NovoClienteAsync();
        client.DefaultRequestHeaders.Add(RelogioDoUsuario.Cabecalho, "Marte/Olimpo");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/planejamento?mes=2027-03")).StatusCode);
    }

    [Fact]
    public async Task Sem_login_da_401() =>
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _factory.CreateClient().GetAsync("/planejamento?mes=2027-03")).StatusCode);

    [Fact]
    public async Task Usuario_b_nao_ve_os_dados_do_usuario_a()
    {
        var a = await NovoUsuarioAsync();
        await CenarioPrincipalAsync(a);
        var b = await NovoUsuarioAsync();

        var p = await PlanejamentoAsync(b, "2027-03");

        Assert.Equal(0.00m, p.TotalReceitas);
        Assert.Equal(0.00m, p.Consumo.Total);
        Assert.Empty(p.Vencimentos.Itens);
        Assert.Empty(p.Categorias.Itens);
        Assert.Equal(0.00m, p.Comparacao.Receitas.Anterior);
    }
}
