using System.Net;
using System.Net.Http.Json;
using FinancialControl.Web;

namespace FinancialControl.Tests;

/// <summary>
/// Receitas fixas e regra "último dia útil" pela API (US11 parte 2). As ocorrências de receita são receitas reais
/// (prevista ao nascer), contam no saldo pelo mês de referência e seguem as regras de edição e exclusão da parte 1.
/// O "hoje" é controlado pelo relógio fixo (meio-dia em São Paulo do dia escolhido). Datas, meses, valores e
/// contagens esperados escritos à mão.
/// </summary>
public class ReceitasFixasTests : IClassFixture<ApiComRelogioFixo>
{
    private const string SaoPaulo = "America/Sao_Paulo";

    // IDs fixos das categorias padrão (CategoriasPadrao.cs).
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");
    private static readonly Guid Lazer = new("0b6f4b3e-0001-4c3a-9a10-000000000007");

    private readonly ApiComRelogioFixo _factory;

    public ReceitasFixasTests(ApiComRelogioFixo factory)
    {
        _factory = factory;
        Hoje("2027-01-05");
    }

    private record IdJson(Guid Id);

    private record RecorrenciaJson(Guid Id, string Tipo, string Descricao, Guid CategoriaId, decimal Valor,
        string RegraDoDia, int? DiaDoMes, string? MesDeReferencia, DateOnly Inicio, DateOnly? Fim, Guid? CartaoId,
        DateOnly? ProximaOcorrencia);

    private record ReceitaJson(Guid Id, string Descricao, Guid CategoriaId, decimal Valor, DateOnly Data, string Status,
        string? MesReferencia, string MesEfetivo, Guid? RecorrenciaId, bool AjustadaManualmente);

    private record DespesaJson(Guid Id, decimal Valor, DateOnly Vencimento, Guid? RecorrenciaId);

    private record CompraJson(Guid Id, decimal Valor, DateOnly DataCompra, DateOnly VencimentoFatura, string MesFatura,
        Guid? RecorrenciaId);

    private record SaldoJson(string Mes, decimal ReceitasPrevistas, decimal ReceitasRecebidas, decimal TotalReceitas,
        decimal SaldoProjetado, decimal SaldoRealizado);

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

    /// <summary>Salário: receita fixa no último dia útil, referência no mês seguinte, desde 01/01/2027.</summary>
    private static object CorpoSalario(decimal? valor = 3000.00m, string? regraDoDia = "UltimoDiaUtil",
        int? dia = null, string? mesDeReferencia = "MesSeguinte", string? inicio = "2027-01-01",
        Guid? categoriaId = null, string descricao = "Salário") =>
        new
        {
            tipo = "Receita", descricao, categoriaId = categoriaId ?? Salario, valor, regraDoDia, diaDoMes = dia,
            mesDeReferencia, inicio, fim = (string?)null,
        };

    private static async Task<RecorrenciaJson> CriarAsync(HttpClient client, object corpo)
    {
        var r = await client.PostAsJsonAsync("/recorrencias", corpo);
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<RecorrenciaJson>())!;
    }

    private static async Task<RecorrenciaJson> EditarAsync(HttpClient client, Guid id, object corpo)
    {
        var r = await client.PutAsJsonAsync($"/recorrencias/{id}", corpo);
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<RecorrenciaJson>())!;
    }

    private static async Task<List<ReceitaJson>> ReceitasAsync(HttpClient client, string? mes = null) =>
        (await client.GetFromJsonAsync<List<ReceitaJson>>(mes is null ? "/receitas" : $"/receitas?mes={mes}"))!;

    private static async Task<List<ReceitaJson>> OcorrenciasAsync(HttpClient client, Guid recorrenciaId) =>
        (await ReceitasAsync(client)).Where(r => r.RecorrenciaId == recorrenciaId).OrderBy(r => r.Data).ToList();

    private static async Task<SaldoJson> SaldoAsync(HttpClient client, string mes) =>
        (await client.GetFromJsonAsync<SaldoJson>($"/saldo?mes={mes}"))!;

    /// <summary>Edita a receita pela API mantendo os outros campos (como a tela faz).</summary>
    private static async Task AlterarReceitaAsync(HttpClient client, ReceitaJson receita, string? status = null,
        decimal? valor = null)
    {
        var r = await client.PutAsJsonAsync($"/receitas/{receita.Id}", new
        {
            descricao = receita.Descricao, categoriaId = receita.CategoriaId, valor = valor ?? receita.Valor,
            data = receita.Data, status = status ?? receita.Status, mesReferencia = receita.MesReferencia,
        });
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
    }

    private static async Task ReceberAsync(HttpClient client, ReceitaJson receita) =>
        await AlterarReceitaAsync(client, receita, status: "Recebida");

    private static async Task AssertProblemaAsync(HttpResponseMessage r, HttpStatusCode status, string detalhe)
    {
        Assert.Equal(status, r.StatusCode);
        Assert.Equal(detalhe, (await r.Content.ReadFromJsonAsync<ProblemaJson>())!.Detail);
    }

    private static List<(DateOnly, decimal, string, string, bool)> Resumo(IEnumerable<ReceitaJson> receitas) =>
        receitas.Select(r => (r.Data, r.Valor, r.Status, r.MesEfetivo, r.AjustadaManualmente)).ToList();

    // ---- Criação e datas ----

    [Fact]
    public async Task Ultimo_dia_util_com_mes_seguinte_gera_as_receitas_previstas_com_a_referencia_do_mes_seguinte()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoSalario());

        var ocorrencias = await OcorrenciasAsync(client, r.Id);

        Assert.Equal(
            [
                (D("2027-01-29"), 3000.00m, "Prevista", "2027-02", false),
                (D("2027-02-26"), 3000.00m, "Prevista", "2027-03", false),
                (D("2027-03-31"), 3000.00m, "Prevista", "2027-04", false),
                (D("2027-04-30"), 3000.00m, "Prevista", "2027-05", false),
            ],
            Resumo(ocorrencias.Take(4)));
        // A referência fica gravada em cada receita (o mesmo campo das receitas avulsas).
        Assert.Equal(["2027-02", "2027-03", "2027-04", "2027-05"], ocorrencias.Take(4).Select(o => o.MesReferencia));
        Assert.Equal(("Receita", "UltimoDiaUtil", (int?)null, "MesSeguinte", (DateOnly?)D("2027-01-29")),
            (r.Tipo, r.RegraDoDia, r.DiaDoMes, r.MesDeReferencia, r.ProximaOcorrencia));
    }

    [Fact]
    public async Task Dia_fixo_31_com_mesmo_mes_gera_31_01_28_02_31_03_e_30_04_com_referencia_no_proprio_mes()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoSalario(valor: 500.00m, regraDoDia: "DiaFixo", dia: 31,
            mesDeReferencia: "MesmoMes", inicio: "2027-01-31", descricao: "Aluguel recebido"));

        var ocorrencias = await OcorrenciasAsync(client, r.Id);

        Assert.Equal(
            [
                (D("2027-01-31"), 500.00m, "Prevista", "2027-01", false),
                (D("2027-02-28"), 500.00m, "Prevista", "2027-02", false),
                (D("2027-03-31"), 500.00m, "Prevista", "2027-03", false),
                (D("2027-04-30"), 500.00m, "Prevista", "2027-04", false),
            ],
            Resumo(ocorrencias.Take(4)));
        Assert.Equal(("DiaFixo", (int?)31, "MesmoMes"), (r.RegraDoDia, r.DiaDoMes, r.MesDeReferencia));
    }

    [Fact]
    public async Task Sem_regra_do_dia_e_sem_mes_de_referencia_vale_dia_fixo_e_mesmo_mes()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoSalario(regraDoDia: null, dia: 5, mesDeReferencia: null,
            inicio: "2027-01-05"));

        var ocorrencias = await OcorrenciasAsync(client, r.Id);

        Assert.Equal(("DiaFixo", (int?)5, "MesmoMes"), (r.RegraDoDia, r.DiaDoMes, r.MesDeReferencia));
        Assert.Equal([(D("2027-01-05"), "2027-01"), (D("2027-02-05"), "2027-02")],
            ocorrencias.Take(2).Select(o => (o.Data, o.MesEfetivo)));
    }

    [Fact]
    public async Task Despesa_fixa_no_ultimo_dia_util_vence_29_01_26_02_e_31_03_de_2027()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, new
        {
            tipo = "Despesa", descricao = "Internet", categoriaId = Moradia, valor = 100.00m,
            regraDoDia = "UltimoDiaUtil", inicio = "2027-01-01",
        });

        var despesas = (await client.GetFromJsonAsync<List<DespesaJson>>("/despesas"))!
            .Where(d => d.RecorrenciaId == r.Id).OrderBy(d => d.Vencimento).Take(3).ToList();

        Assert.Equal([(D("2027-01-29"), 100.00m), (D("2027-02-26"), 100.00m), (D("2027-03-31"), 100.00m)],
            despesas.Select(d => (d.Vencimento, d.Valor)));
        Assert.Equal(("UltimoDiaUtil", (int?)null, (string?)null), (r.RegraDoDia, r.DiaDoMes, r.MesDeReferencia));
    }

    [Fact]
    public async Task Compra_recorrente_no_ultimo_dia_util_segue_a_regra_da_fatura()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await client.PostAsJsonAsync("/cartoes", new { nome = "Nubank", diaFechamento = 10, diaVencimento = 17 });
        var cartaoId = (await cartao.Content.ReadFromJsonAsync<IdJson>())!.Id;
        var r = await CriarAsync(client, new
        {
            tipo = "CompraCartao", descricao = "Streaming", categoriaId = Lazer, valor = 39.90m,
            regraDoDia = "UltimoDiaUtil", inicio = "2027-01-01", cartaoId,
        });

        var compras = (await client.GetFromJsonAsync<List<CompraJson>>("/compras"))!
            .Where(c => c.RecorrenciaId == r.Id).OrderBy(c => c.DataCompra).Take(3).ToList();

        // Compra no dia do fechamento (10) ou depois vai para a fatura seguinte: 29/01 → fecha 10/02, vence 17/02.
        Assert.Equal(
            [
                (D("2027-01-29"), D("2027-02-17"), "2027-02"),
                (D("2027-02-26"), D("2027-03-17"), "2027-03"),
                (D("2027-03-31"), D("2027-04-17"), "2027-04"),
            ],
            compras.Select(c => (c.DataCompra, c.VencimentoFatura, c.MesFatura)));
    }

    // ---- Janela ----

    [Fact]
    public async Task Com_hoje_05_01_2027_e_sem_fim_existem_25_ocorrencias_e_garantir_de_novo_nao_cria_nenhuma()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoSalario());

        var primeira = await OcorrenciasAsync(client, r.Id);
        await SaldoAsync(client, "2027-06");
        await client.GetAsync("/recorrencias");
        var segunda = await OcorrenciasAsync(client, r.Id);

        Assert.Equal(25, primeira.Count);
        Assert.Equal(D("2027-01-29"), primeira[0].Data);
        Assert.Equal(D("2029-01-31"), primeira[^1].Data); // 31/01/2029 é quarta
        Assert.Equal(primeira.Select(o => o.Id), segunda.Select(o => o.Id));
    }

    // ---- Saldo ----

    [Fact]
    public async Task Receita_recebida_conta_no_mes_de_referencia_e_a_prevista_no_projetado_sem_contar_duas_vezes()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoSalario());
        var janeiro = (await OcorrenciasAsync(client, r.Id))[0];
        Assert.Equal(D("2027-01-29"), janeiro.Data);

        await ReceberAsync(client, janeiro);

        var jan = await SaldoAsync(client, "2027-01");
        var fev = await SaldoAsync(client, "2027-02");
        var mar = await SaldoAsync(client, "2027-03");
        Assert.Equal((0.00m, 0.00m, 0.00m, 0.00m, 0.00m),
            (jan.ReceitasPrevistas, jan.ReceitasRecebidas, jan.TotalReceitas, jan.SaldoProjetado, jan.SaldoRealizado));
        Assert.Equal((0.00m, 3000.00m, 3000.00m, 3000.00m, 3000.00m),
            (fev.ReceitasPrevistas, fev.ReceitasRecebidas, fev.TotalReceitas, fev.SaldoProjetado, fev.SaldoRealizado));
        Assert.Equal((3000.00m, 0.00m, 3000.00m, 3000.00m, 0.00m),
            (mar.ReceitasPrevistas, mar.ReceitasRecebidas, mar.TotalReceitas, mar.SaldoProjetado, mar.SaldoRealizado));
    }

    [Fact]
    public async Task Lista_de_receitas_do_mes_filtra_pelo_mes_de_referencia()
    {
        var client = await NovoUsuarioAsync();
        await CriarAsync(client, CorpoSalario());

        Assert.Empty(await ReceitasAsync(client, "2027-01"));
        var fevereiro = await ReceitasAsync(client, "2027-02");
        Assert.Equal([(D("2027-01-29"), "2027-02")], fevereiro.Select(r => (r.Data, r.MesEfetivo)));
    }

    // ---- Recebimento e ajuste manual das ocorrências ----

    [Fact]
    public async Task Marcar_uma_ocorrencia_como_recebida_nao_afeta_as_outras_nem_a_marca_como_ajustada()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoSalario());
        var ocorrencias = await OcorrenciasAsync(client, r.Id);

        await ReceberAsync(client, ocorrencias[1]);

        var depois = await OcorrenciasAsync(client, r.Id);
        Assert.Equal(["Prevista", "Recebida", "Prevista"], depois.Take(3).Select(o => o.Status));
        Assert.All(depois, o => Assert.False(o.AjustadaManualmente));
    }

    [Fact]
    public async Task Excluir_uma_ocorrencia_sozinha_da_409_e_nao_remove_nada()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoSalario());
        var primeira = (await OcorrenciasAsync(client, r.Id))[0];

        await AssertProblemaAsync(await client.DeleteAsync($"/receitas/{primeira.Id}"), HttpStatusCode.Conflict,
            "Exclua ou edite a recorrência.");
        Assert.Equal(25, (await OcorrenciasAsync(client, r.Id)).Count);
    }

    // ---- Edição ----

    /// <summary>
    /// Salário de 3.000,00 (último dia útil, mês seguinte) criado em 05/01/2027; 29/01 e 26/02 recebidas; 30/04
    /// ajustada à mão para 3.100,00; depois o "hoje" passa a 20/03/2027.
    /// </summary>
    private async Task<(HttpClient Client, Guid Id)> SalarioComHistoricoAsync()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoSalario());
        var ocorrencias = await OcorrenciasAsync(client, r.Id);
        Assert.Equal([D("2027-01-29"), D("2027-02-26"), D("2027-03-31"), D("2027-04-30")],
            ocorrencias.Take(4).Select(o => o.Data));
        await ReceberAsync(client, ocorrencias[0]);
        await ReceberAsync(client, ocorrencias[1]);
        await AlterarReceitaAsync(client, ocorrencias[3], valor: 3100.00m);
        Hoje("2027-03-20");
        return (client, r.Id);
    }

    [Fact]
    public async Task Editar_o_valor_mantem_as_recebidas_e_a_ajustada_e_muda_so_as_futuras()
    {
        var (client, id) = await SalarioComHistoricoAsync();

        await EditarAsync(client, id, CorpoSalario(valor: 3200.00m));

        var ocorrencias = await OcorrenciasAsync(client, id);
        Assert.Equal(
            [
                (D("2027-01-29"), 3000.00m, "Recebida", "2027-02", false),
                (D("2027-02-26"), 3000.00m, "Recebida", "2027-03", false),
                (D("2027-03-31"), 3200.00m, "Prevista", "2027-04", false),
                (D("2027-04-30"), 3100.00m, "Prevista", "2027-05", true),
                (D("2027-05-31"), 3200.00m, "Prevista", "2027-06", false),
            ],
            Resumo(ocorrencias.Take(5)));
        // Janela com hoje 20/03/2027: de janeiro/2027 a março/2029, uma por mês.
        Assert.Equal(27, ocorrencias.Count);
        Assert.All(ocorrencias.Skip(4), o => Assert.Equal(3200.00m, o.Valor));
    }

    [Fact]
    public async Task Trocar_mes_seguinte_por_mesmo_mes_muda_a_referencia_so_das_futuras_nao_recebidas_e_nao_ajustadas()
    {
        var (client, id) = await SalarioComHistoricoAsync();

        var editada = await EditarAsync(client, id, CorpoSalario(mesDeReferencia: "MesmoMes"));

        var ocorrencias = await OcorrenciasAsync(client, id);
        Assert.Equal("MesmoMes", editada.MesDeReferencia);
        Assert.Equal(
            [
                (D("2027-01-29"), 3000.00m, "Recebida", "2027-02", false),
                (D("2027-02-26"), 3000.00m, "Recebida", "2027-03", false),
                (D("2027-03-31"), 3000.00m, "Prevista", "2027-03", false),
                (D("2027-04-30"), 3100.00m, "Prevista", "2027-05", true),
                (D("2027-05-31"), 3000.00m, "Prevista", "2027-05", false),
            ],
            Resumo(ocorrencias.Take(5)));

        // Março passa a ter a receita recebida de 26/02 e a prevista de 31/03; abril fica sem nenhuma.
        var mar = await SaldoAsync(client, "2027-03");
        Assert.Equal((3000.00m, 3000.00m, 6000.00m), (mar.ReceitasPrevistas, mar.ReceitasRecebidas, mar.TotalReceitas));
        Assert.Equal(0.00m, (await SaldoAsync(client, "2027-04")).TotalReceitas);
    }

    [Fact]
    public async Task Trocar_dia_fixo_por_ultimo_dia_util_muda_so_as_futuras_e_mantem_a_do_mes_que_ja_passou()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoSalario(regraDoDia: "DiaFixo", dia: 10, mesDeReferencia: "MesmoMes",
            inicio: "2027-01-10"));
        Hoje("2027-01-15");

        var editada = await EditarAsync(client, r.Id, CorpoSalario(regraDoDia: "UltimoDiaUtil", mesDeReferencia: "MesmoMes",
            inicio: "2027-01-10"));

        // Janeiro já tem a de 10/01 (passado): não ganha outra em 29/01. As futuras passam ao último dia útil.
        var ocorrencias = await OcorrenciasAsync(client, r.Id);
        Assert.Equal([D("2027-01-10"), D("2027-02-26"), D("2027-03-31")], ocorrencias.Take(3).Select(o => o.Data));
        // A próxima vem das ocorrências gravadas: 26/02/2027 (pela regra seria 29/01, que não existe porque janeiro
        // já tem a de 10/01). Vale na resposta da edição, na lista e na consulta por id.
        Assert.Equal(("UltimoDiaUtil", (int?)null, (DateOnly?)D("2027-02-26")),
            (editada.RegraDoDia, editada.DiaDoMes, editada.ProximaOcorrencia));
        var lista = (await client.GetFromJsonAsync<List<RecorrenciaJson>>("/recorrencias"))!;
        Assert.Equal([D("2027-02-26")], lista.Select(x => x.ProximaOcorrencia!.Value));
        Assert.Equal(D("2027-02-26"),
            (await client.GetFromJsonAsync<RecorrenciaJson>($"/recorrencias/{r.Id}"))!.ProximaOcorrencia);
    }

    [Fact]
    public async Task Sem_ocorrencia_gravada_a_proxima_e_calculada_pela_regra()
    {
        var client = await NovoUsuarioAsync();
        // Início além da janela (até jan/2029): nada é gravado; a próxima vem da regra. 31/01/2030 é quinta.
        var r = await CriarAsync(client, CorpoSalario(inicio: "2030-01-01"));

        Assert.Empty(await OcorrenciasAsync(client, r.Id));
        Assert.Equal(D("2030-01-31"), r.ProximaOcorrencia);
        Assert.Equal(D("2030-01-31"),
            (await client.GetFromJsonAsync<RecorrenciaJson>($"/recorrencias/{r.Id}"))!.ProximaOcorrencia);
    }

    [Fact]
    public async Task Editar_dia_25_para_dia_5_com_hoje_20_03_remove_a_de_marco_sem_recriar_e_a_proxima_e_05_04()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoSalario(regraDoDia: "DiaFixo", dia: 25, mesDeReferencia: "MesmoMes",
            inicio: "2027-03-01"));
        Assert.Equal(D("2027-03-25"), (await OcorrenciasAsync(client, r.Id))[0].Data);

        var editada = await EditarAsync(client, r.Id, CorpoSalario(regraDoDia: "DiaFixo", dia: 5,
            mesDeReferencia: "MesmoMes", inicio: "2027-03-01"));

        var ocorrencias = await OcorrenciasAsync(client, r.Id);
        Assert.Equal([D("2027-04-05"), D("2027-05-05")], ocorrencias.Take(2).Select(o => o.Data));
        Assert.Empty(await ReceitasAsync(client, "2027-03"));
        Assert.Equal(D("2027-04-05"), editada.ProximaOcorrencia);
    }

    // ---- Exclusão ----

    [Fact]
    public async Task Excluir_remove_as_futuras_inclusive_a_ajustada_e_mantem_as_recebidas_sem_vinculo()
    {
        var (client, id) = await SalarioComHistoricoAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/recorrencias/{id}")).StatusCode);

        var receitas = (await ReceitasAsync(client)).OrderBy(r => r.Data).ToList();
        Assert.Equal(
            [
                (D("2027-01-29"), 3000.00m, "Recebida", "2027-02", false),
                (D("2027-02-26"), 3000.00m, "Recebida", "2027-03", false),
            ],
            Resumo(receitas));
        Assert.All(receitas, r => Assert.Null(r.RecorrenciaId));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/recorrencias/{id}")).StatusCode);
    }

    [Fact]
    public async Task Excluir_mantem_a_ocorrencia_de_hoje_prevista_como_receita_normal()
    {
        var (client, id) = await SalarioComHistoricoAsync();
        Hoje("2027-03-31");

        await client.DeleteAsync($"/recorrencias/{id}");

        var receitas = (await ReceitasAsync(client)).OrderBy(r => r.Data).ToList();
        Assert.Equal([(D("2027-01-29"), "Recebida"), (D("2027-02-26"), "Recebida"), (D("2027-03-31"), "Prevista")],
            receitas.Select(r => (r.Data, r.Status)));
        Assert.All(receitas, r => Assert.Null(r.RecorrenciaId));
        // A receita que ficou continua podendo ser excluída sozinha, como qualquer receita.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/receitas/{receitas[2].Id}")).StatusCode);
    }

    // ---- Validações ----

    public static TheoryData<object, string> CorposInvalidos() => new()
    {
        { CorpoSalario(categoriaId: Moradia), "Categoria inválida: escolha uma categoria de receita." },
        { CorpoSalario(categoriaId: Guid.NewGuid()), "Categoria inválida: escolha uma categoria de receita." },
        { new { tipo = "Receita", descricao = "Salário", valor = 3000.00m, regraDoDia = "UltimoDiaUtil", inicio = "2027-01-01" },
            "Informe a categoria da recorrência." },
        { CorpoSalario(dia: 10), "Com \"Último dia útil\", não informe o dia do mês." },
        { CorpoSalario(regraDoDia: "Ultimo"), "Regra do dia inválida. Use DiaFixo ou UltimoDiaUtil." },
        { CorpoSalario(regraDoDia: "2"), "Regra do dia inválida. Use DiaFixo ou UltimoDiaUtil." },
        { CorpoSalario(regraDoDia: ""), "Regra do dia inválida. Use DiaFixo ou UltimoDiaUtil." },
        { CorpoSalario(regraDoDia: "DiaFixo", dia: null), "Informe o dia do mês." },
        { CorpoSalario(regraDoDia: "DiaFixo", dia: 32), "O dia do mês vai de 1 a 31." },
        { CorpoSalario(mesDeReferencia: "Proximo"), "Mês de referência inválido. Use MesmoMes ou MesSeguinte." },
        { CorpoSalario(mesDeReferencia: "2027-02"), "Mês de referência inválido. Use MesmoMes ou MesSeguinte." },
        { CorpoSalario(inicio: "2026-12-31"), "A data de início não pode ser anterior ao mês atual." },
        { CorpoSalario(valor: 0m), "O valor deve ser maior que zero." },
        {
            new { tipo = "Despesa", descricao = "Internet", categoriaId = Moradia, valor = 100.00m, diaDoMes = 10,
                mesDeReferencia = "MesSeguinte", inicio = "2027-01-10" },
            "O mês de referência só vale para receita fixa."
        },
        {
            new { tipo = "Despesa", descricao = "Internet", categoriaId = Moradia, valor = 100.00m, diaDoMes = 10,
                mesDeReferencia = "MesmoMes", inicio = "2027-01-10" },
            "O mês de referência só vale para receita fixa."
        },
        {
            new { tipo = "CompraCartao", descricao = "Streaming", categoriaId = Lazer, valor = 39.90m, diaDoMes = 15,
                mesDeReferencia = "MesSeguinte", inicio = "2027-01-15", cartaoId = Guid.NewGuid() },
            "O mês de referência só vale para receita fixa."
        },
    };

    [Theory]
    [MemberData(nameof(CorposInvalidos))]
    public async Task Dados_invalidos_dao_400_com_mensagem_e_nao_criam_nada(object corpo, string mensagem)
    {
        var client = await NovoUsuarioAsync();

        await AssertProblemaAsync(await client.PostAsJsonAsync("/recorrencias", corpo), HttpStatusCode.BadRequest, mensagem);

        Assert.Empty((await client.GetFromJsonAsync<List<RecorrenciaJson>>("/recorrencias"))!);
        Assert.Empty(await ReceitasAsync(client));
    }

    [Fact]
    public async Task Editar_com_dia_do_mes_no_ultimo_dia_util_ou_trocando_o_tipo_e_recusado_e_nao_muda_nada()
    {
        var client = await NovoUsuarioAsync();
        var r = await CriarAsync(client, CorpoSalario());
        var antes = await OcorrenciasAsync(client, r.Id);

        await AssertProblemaAsync(await client.PutAsJsonAsync($"/recorrencias/{r.Id}", CorpoSalario(dia: 5)),
            HttpStatusCode.BadRequest, "Com \"Último dia útil\", não informe o dia do mês.");
        await AssertProblemaAsync(await client.PutAsJsonAsync($"/recorrencias/{r.Id}", new
            {
                tipo = "Despesa", descricao = "Salário", categoriaId = Moradia, valor = 3000.00m,
                regraDoDia = "UltimoDiaUtil", inicio = "2027-01-01",
            }),
            HttpStatusCode.BadRequest, "O tipo da recorrência não pode ser alterado.");

        Assert.Equal(antes.Select(o => (o.Id, o.Valor)), (await OcorrenciasAsync(client, r.Id)).Select(o => (o.Id, o.Valor)));
    }

    [Fact]
    public async Task Categoria_de_receita_usada_por_recorrencia_nao_pode_ser_excluida()
    {
        var client = await NovoUsuarioAsync();
        var categoria = await client.PostAsJsonAsync("/categorias", new { nome = "Aluguel recebido", tipo = "Receita" });
        var categoriaId = (await categoria.Content.ReadFromJsonAsync<IdJson>())!.Id;
        // Início além da janela: nenhuma ocorrência é gerada, só a recorrência usa a categoria.
        await CriarAsync(client, CorpoSalario(categoriaId: categoriaId, inicio: "2030-01-01"));
        Assert.Empty(await ReceitasAsync(client));

        await AssertProblemaAsync(await client.DeleteAsync($"/categorias/{categoriaId}"), HttpStatusCode.Conflict,
            "Esta categoria está em uso e não pode ser excluída.");
    }

    // ---- Isolamento ----

    [Fact]
    public async Task Receita_fixa_de_outro_usuario_da_404_e_nao_muda()
    {
        var dono = await NovoUsuarioAsync();
        var outro = await NovoUsuarioAsync();
        var r = await CriarAsync(dono, CorpoSalario());
        var ocorrencia = (await OcorrenciasAsync(dono, r.Id))[0];

        Assert.Equal(HttpStatusCode.NotFound, (await outro.GetAsync($"/recorrencias/{r.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await outro.PutAsJsonAsync($"/recorrencias/{r.Id}", CorpoSalario(valor: 1m))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outro.DeleteAsync($"/recorrencias/{r.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outro.GetAsync($"/receitas/{ocorrencia.Id}")).StatusCode);

        Assert.Empty(await ReceitasAsync(outro));
        Assert.Equal(0.00m, (await SaldoAsync(outro, "2027-02")).TotalReceitas);
        Assert.Equal(25, (await OcorrenciasAsync(dono, r.Id)).Count);
        Assert.All(await OcorrenciasAsync(dono, r.Id), o => Assert.Equal(3000.00m, o.Valor));
    }
}
