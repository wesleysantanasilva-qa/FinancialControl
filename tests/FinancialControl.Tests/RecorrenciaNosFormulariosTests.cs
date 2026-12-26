using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FinancialControl.Web;

namespace FinancialControl.Tests;

/// <summary>
/// "Repetir todo mês" nos POSTs de receitas, despesas e compras no cartão: o registro criado é a PRIMEIRA ocorrência
/// de uma recorrência criada na mesma operação. O "hoje" é o do relógio fixo (meio-dia em São Paulo do dia escolhido).
/// Datas, valores e contagens esperados escritos à mão.
/// </summary>
public class RecorrenciaNosFormulariosTests : IClassFixture<ApiComRelogioFixo>
{
    private const string SaoPaulo = "America/Sao_Paulo";

    // IDs fixos das categorias padrão (CategoriasPadrao.cs).
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");
    private static readonly Guid Lazer = new("0b6f4b3e-0001-4c3a-9a10-000000000007");

    private readonly ApiComRelogioFixo _factory;

    public RecorrenciaNosFormulariosTests(ApiComRelogioFixo factory)
    {
        _factory = factory;
        Hoje("2027-01-15");
    }

    private record IdJson(Guid Id);

    private record ReceitaJson(Guid Id, string Descricao, decimal Valor, DateOnly Data, string Status,
        string? MesReferencia, string MesEfetivo, Guid? RecorrenciaId, bool AjustadaManualmente);

    private record DespesaJson(Guid Id, string Descricao, decimal Valor, DateOnly Vencimento, string Status,
        Guid? RecorrenciaId, bool AjustadaManualmente);

    private record CompraJson(Guid Id, string Descricao, decimal Valor, DateOnly DataCompra, Guid CartaoId,
        DateOnly VencimentoFatura, int QuantidadeParcelas, Guid? RecorrenciaId, bool AjustadaManualmente);

    private record RecorrenciaJson(Guid Id, string Tipo, string Descricao, Guid CategoriaId, decimal Valor,
        string RegraDoDia, int? DiaDoMes, string? MesDeReferencia, DateOnly Inicio, DateOnly? Fim, Guid? CartaoId,
        DateOnly? ProximaOcorrencia, DateOnly? ProximaFaturaVencimento);

    private record ParcelaDaFaturaJson(Guid CompraId, string Descricao, decimal Valor, Guid? RecorrenciaId);

    private record FaturaJson(Guid CartaoId, string Mes, DateOnly Vencimento, decimal Valor,
        List<ParcelaDaFaturaJson> Parcelas);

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

    private static async Task<Guid> CartaoAsync(HttpClient client, int fechamento = 10, int vencimento = 17)
    {
        var r = await client.PostAsJsonAsync("/cartoes", new { nome = "Nubank", diaFechamento = fechamento, diaVencimento = vencimento });
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<IdJson>())!.Id;
    }

    private static object Salario3000(string data = "2027-01-29", string? mesReferencia = "2027-02",
        string? regraDoDia = "UltimoDiaUtil", string? repetirAte = null, bool? repetir = true, string status = "Prevista",
        decimal valor = 3000.00m, string descricao = "Salário") =>
        new
        {
            descricao, categoriaId = Salario, valor, data, status, mesReferencia,
            repetirTodoMes = repetir, regraDoDia, repetirAte,
        };

    private static object Despesa(string vencimento, string? regraDoDia = "DiaFixo", string? repetirAte = null,
        bool? repetir = true, decimal valor = 120.00m, string descricao = "Internet", Guid? categoriaId = null) =>
        new { descricao, categoriaId = categoriaId ?? Moradia, valor, vencimento, repetirTodoMes = repetir, regraDoDia, repetirAte };

    private static object Compra(Guid cartaoId, string dataCompra, string? repetirAte = null, bool? repetir = true,
        int? parcelas = 1, string? regraDoDia = null, decimal valor = 100.00m, string descricao = "Assinatura",
        string? mesFatura = null) =>
        new
        {
            descricao, categoriaId = Lazer, valor, dataCompra, cartaoId, mesFatura, quantidadeParcelas = parcelas,
            repetirTodoMes = repetir, regraDoDia, repetirAte,
        };

    private static async Task<T> CriarAsync<T>(HttpClient client, string url, object corpo)
    {
        var r = await client.PostAsJsonAsync(url, corpo);
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<List<ReceitaJson>> ReceitasAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<ReceitaJson>>("/receitas"))!.OrderBy(r => r.Data).ToList();

    private static async Task<List<DespesaJson>> DespesasAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<DespesaJson>>("/despesas"))!.OrderBy(d => d.Vencimento).ToList();

    private static async Task<List<CompraJson>> ComprasAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<CompraJson>>("/compras"))!.OrderBy(c => c.DataCompra).ToList();

    private static async Task<List<RecorrenciaJson>> RecorrenciasAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<RecorrenciaJson>>("/recorrencias"))!;

    private static async Task<List<FaturaJson>> FaturasAsync(HttpClient client, string mes) =>
        (await client.GetFromJsonAsync<List<FaturaJson>>($"/faturas?mes={mes}"))!;

    private static async Task AssertProblemaAsync(HttpResponseMessage r, HttpStatusCode status, string detalhe,
        string? campo = null)
    {
        Assert.Equal(status, r.StatusCode);
        var corpo = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(detalhe, corpo.GetProperty("detail").GetString());
        if (campo is not null) Assert.Equal(campo, corpo.GetProperty("campo").GetString());
    }

    // =====================================================================================================
    // Receita (hoje = 15/01/2027)
    // =====================================================================================================

    [Fact]
    public async Task Salario_no_ultimo_dia_util_com_referencia_no_mes_seguinte_gera_25_ocorrencias_ate_31_01_2029()
    {
        var client = await NovoUsuarioAsync();

        var criada = await CriarAsync<ReceitaJson>(client, "/receitas", Salario3000());

        var receitas = await ReceitasAsync(client);
        Assert.Equal(25, receitas.Count);
        Assert.All(receitas, r => Assert.Equal(criada.RecorrenciaId, r.RecorrenciaId));
        Assert.Equal(
            [
                (D("2027-01-29"), "2027-02"), (D("2027-02-26"), "2027-03"), (D("2027-03-31"), "2027-04"),
                (D("2027-04-30"), "2027-05"),
            ],
            receitas.Take(4).Select(r => (r.Data, r.MesEfetivo)));
        Assert.Equal((D("2029-01-31"), "2029-02"), (receitas[^1].Data, receitas[^1].MesEfetivo));
        // Dias da semana conferidos com DayOfWeek: sexta, sexta, quarta, sexta e quarta.
        Assert.Equal(
            [DayOfWeek.Friday, DayOfWeek.Friday, DayOfWeek.Wednesday, DayOfWeek.Friday, DayOfWeek.Wednesday],
            new[] { receitas[0], receitas[1], receitas[2], receitas[3], receitas[^1] }.Select(r => r.Data.DayOfWeek));
    }

    [Fact]
    public async Task Registro_do_formulario_e_a_primeira_ocorrencia_com_valor_status_e_sem_ajuste_manual()
    {
        var client = await NovoUsuarioAsync();

        var criada = await CriarAsync<ReceitaJson>(client, "/receitas", Salario3000(status: "Recebida"));

        Assert.NotNull(criada.RecorrenciaId);
        Assert.False(criada.AjustadaManualmente);
        Assert.Equal(("Recebida", 3000.00m, "2027-02"), (criada.Status, criada.Valor, criada.MesReferencia));
        var receitas = await ReceitasAsync(client);
        Assert.Equal(criada.Id, receitas[0].Id);
        // Só a primeira tem o status escolhido; as seguintes nascem previstas.
        Assert.Equal(["Recebida", "Prevista", "Prevista"], receitas.Take(3).Select(r => r.Status));

        var recorrencia = Assert.Single(await RecorrenciasAsync(client));
        Assert.Equal(criada.RecorrenciaId, recorrencia.Id);
        Assert.Equal(("Receita", "Salário", Salario, 3000.00m), (recorrencia.Tipo, recorrencia.Descricao,
            recorrencia.CategoriaId, recorrencia.Valor));
        Assert.Equal(("UltimoDiaUtil", (int?)null, "MesSeguinte"), (recorrencia.RegraDoDia, recorrencia.DiaDoMes,
            recorrencia.MesDeReferencia));
        Assert.Equal((D("2027-01-01"), (DateOnly?)null), (recorrencia.Inicio, recorrencia.Fim));
    }

    [Fact]
    public async Task Salario_com_repetir_ate_31_03_2027_tem_3_ocorrencias()
    {
        var client = await NovoUsuarioAsync();

        await CriarAsync<ReceitaJson>(client, "/receitas", Salario3000(repetirAte: "2027-03-31"));

        Assert.Equal([D("2027-01-29"), D("2027-02-26"), D("2027-03-31")], (await ReceitasAsync(client)).Select(r => r.Data));
        Assert.Equal(D("2027-03-31"), Assert.Single(await RecorrenciasAsync(client)).Fim);
    }

    [Fact]
    public async Task Ultimo_dia_util_com_data_28_01_2027_da_400_com_a_data_29_01_2027_e_nada_e_gravado()
    {
        var client = await NovoUsuarioAsync();

        await AssertProblemaAsync(await client.PostAsJsonAsync("/receitas", Salario3000(data: "2027-01-28")),
            HttpStatusCode.BadRequest,
            "Com \"Último dia útil\", a data deve ser o último dia útil do mês (29/01/2027).", campo: "data");

        Assert.Empty(await ReceitasAsync(client));
        Assert.Empty(await RecorrenciasAsync(client));
    }

    [Fact]
    public async Task Receita_de_100_em_dia_fixo_29_cai_em_28_02_e_tem_referencia_no_proprio_mes()
    {
        var client = await NovoUsuarioAsync();

        await CriarAsync<ReceitaJson>(client, "/receitas",
            Salario3000(valor: 100.00m, mesReferencia: "2027-01", regraDoDia: "DiaFixo", descricao: "Aluguel recebido"));

        var receitas = await ReceitasAsync(client);
        Assert.Equal(
            [(D("2027-01-29"), "2027-01"), (D("2027-02-28"), "2027-02"), (D("2027-03-29"), "2027-03"),
             (D("2027-04-29"), "2027-04")],
            receitas.Take(4).Select(r => (r.Data, r.MesEfetivo)));
        Assert.All(receitas, r => Assert.Equal(100.00m, r.Valor));
        var recorrencia = Assert.Single(await RecorrenciasAsync(client));
        Assert.Equal(("DiaFixo", (int?)29, "MesmoMes"), (recorrencia.RegraDoDia, recorrencia.DiaDoMes, recorrencia.MesDeReferencia));
    }

    [Fact]
    public async Task Receita_sem_mes_de_referencia_vira_mesmo_mes()
    {
        var client = await NovoUsuarioAsync();

        await CriarAsync<ReceitaJson>(client, "/receitas", Salario3000(mesReferencia: null, regraDoDia: null));

        Assert.Equal("MesmoMes", Assert.Single(await RecorrenciasAsync(client)).MesDeReferencia);
        Assert.Equal("2027-02", (await ReceitasAsync(client))[1].MesEfetivo);
    }

    [Fact]
    public async Task Mes_de_referencia_abril_com_data_em_janeiro_da_400()
    {
        var client = await NovoUsuarioAsync();

        await AssertProblemaAsync(await client.PostAsJsonAsync("/receitas", Salario3000(mesReferencia: "2027-04")),
            HttpStatusCode.BadRequest,
            "Para repetir todo mês, o mês de referência deve ser o mesmo mês ou o mês seguinte da data.",
            campo: "mesReferencia");
        Assert.Empty(await ReceitasAsync(client));
    }

    [Fact]
    public async Task Mes_de_referencia_anterior_ao_da_data_da_400()
    {
        var client = await NovoUsuarioAsync();

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/receitas", Salario3000(mesReferencia: "2026-12"))).StatusCode);
    }

    [Fact]
    public async Task Receita_com_data_em_dezembro_de_2026_e_repetir_da_400()
    {
        var client = await NovoUsuarioAsync();

        await AssertProblemaAsync(
            await client.PostAsJsonAsync("/receitas",
                Salario3000(data: "2026-12-31", mesReferencia: "2027-01", regraDoDia: "DiaFixo")),
            HttpStatusCode.BadRequest, "Para repetir todo mês, a data deve ser a partir do mês atual.", campo: "data");
        Assert.Empty(await ReceitasAsync(client));
    }

    [Fact]
    public async Task Receita_com_data_em_mes_futuro_comeca_nesse_mes()
    {
        var client = await NovoUsuarioAsync();

        await CriarAsync<ReceitaJson>(client, "/receitas",
            Salario3000(data: "2027-03-05", mesReferencia: null, regraDoDia: "DiaFixo"));

        var receitas = await ReceitasAsync(client);
        Assert.Equal(23, receitas.Count); // 03/2027 a 01/2029
        Assert.Equal(D("2027-03-05"), receitas[0].Data);
        Assert.Equal(D("2029-01-05"), receitas[^1].Data);
    }

    [Fact]
    public async Task Repetir_ate_antes_da_data_da_receita_da_400_e_nada_e_gravado()
    {
        var client = await NovoUsuarioAsync();

        await AssertProblemaAsync(await client.PostAsJsonAsync("/receitas", Salario3000(repetirAte: "2027-01-28")),
            HttpStatusCode.BadRequest, "\"Repetir até\" não pode ser anterior à data do lançamento.", campo: "repetirAte");

        Assert.Empty(await ReceitasAsync(client));
        Assert.Empty(await RecorrenciasAsync(client));
    }

    [Fact]
    public async Task Repetir_ate_igual_a_data_gera_so_a_primeira()
    {
        var client = await NovoUsuarioAsync();

        await CriarAsync<ReceitaJson>(client, "/receitas", Salario3000(repetirAte: "2027-01-29"));

        Assert.Single(await ReceitasAsync(client));
    }

    [Fact]
    public async Task Receita_sem_a_caixa_marcada_nao_cria_recorrencia()
    {
        var client = await NovoUsuarioAsync();

        var semCampo = await CriarAsync<ReceitaJson>(client, "/receitas",
            new { descricao = "Bônus", categoriaId = Salario, valor = 500.00m, data = "2027-01-29" });
        var comFalso = await CriarAsync<ReceitaJson>(client, "/receitas",
            Salario3000(repetir: false, regraDoDia: null, mesReferencia: "2027-04"));

        Assert.Null(semCampo.RecorrenciaId);
        Assert.Null(comFalso.RecorrenciaId);
        Assert.Equal(2, (await ReceitasAsync(client)).Count);
        Assert.Empty(await RecorrenciasAsync(client));
    }

    [Fact]
    public async Task Receita_sem_repetir_nao_precisa_de_fuso_como_antes()
    {
        var client = await _factory.NovoClienteAsync();
        client.DefaultRequestHeaders.Add(RelogioDoUsuario.Cabecalho, "Fuso/Inexistente");

        var r = await client.PostAsJsonAsync("/receitas",
            new { descricao = "Bônus", categoriaId = Salario, valor = 500.00m, data = "2027-01-29" });
        var comRepetir = await client.PostAsJsonAsync("/receitas", Salario3000());

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, comRepetir.StatusCode);
    }

    [Fact]
    public async Task Regra_ou_repetir_ate_sem_repetir_todo_mes_da_400()
    {
        var client = await NovoUsuarioAsync();

        await AssertProblemaAsync(
            await client.PostAsJsonAsync("/receitas", Salario3000(repetir: null, regraDoDia: "DiaFixo")),
            HttpStatusCode.BadRequest, "Os campos regraDoDia e repetirAte só valem com repetirTodoMes verdadeiro.");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/receitas",
            Salario3000(repetir: false, regraDoDia: null, repetirAte: "2027-06-30"))).StatusCode);
        Assert.Empty(await ReceitasAsync(client));
    }

    [Fact]
    public async Task Regra_do_dia_invalida_da_400()
    {
        var client = await NovoUsuarioAsync();

        await AssertProblemaAsync(await client.PostAsJsonAsync("/receitas", Salario3000(regraDoDia: "2")),
            HttpStatusCode.BadRequest, "Regra do dia inválida. Use DiaFixo ou UltimoDiaUtil.", campo: "regraDoDia");
    }

    [Fact]
    public async Task Erro_normal_da_receita_vem_antes_do_erro_de_repeticao()
    {
        var client = await NovoUsuarioAsync();

        await AssertProblemaAsync(
            await client.PostAsJsonAsync("/receitas", Salario3000(valor: 0m, data: "2027-01-28")),
            HttpStatusCode.BadRequest, "O valor deve ser maior que zero.");
    }

    [Fact]
    public async Task Campos_de_repeticao_no_PUT_da_receita_dao_400_e_nada_muda()
    {
        var client = await NovoUsuarioAsync();
        var receita = await CriarAsync<ReceitaJson>(client, "/receitas",
            new { descricao = "Bônus", categoriaId = Salario, valor = 500.00m, data = "2027-01-29" });

        await AssertProblemaAsync(await client.PutAsJsonAsync($"/receitas/{receita.Id}", Salario3000()),
            HttpStatusCode.BadRequest, RepeticaoEndpoints.SoAoCriar);

        Assert.Equal(500.00m, Assert.Single(await ReceitasAsync(client)).Valor);
        Assert.Empty(await RecorrenciasAsync(client));
    }

    [Fact]
    public async Task Editar_a_receita_fixa_criada_no_formulario_preserva_a_recebida_e_regera_as_futuras()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarAsync<ReceitaJson>(client, "/receitas", Salario3000(status: "Recebida"));

        var r = await client.PutAsJsonAsync($"/recorrencias/{criada.RecorrenciaId}", new
        {
            tipo = "Receita", descricao = "Salário", categoriaId = Salario, valor = 3500.00m, regraDoDia = "UltimoDiaUtil",
            mesDeReferencia = "MesSeguinte", inicio = "2027-01-01",
        });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var receitas = await ReceitasAsync(client);
        Assert.Equal(25, receitas.Count);
        Assert.Equal((criada.Id, 3000.00m, "Recebida"), (receitas[0].Id, receitas[0].Valor, receitas[0].Status));
        Assert.Equal((D("2027-02-26"), 3500.00m), (receitas[1].Data, receitas[1].Valor));
    }

    [Fact]
    public async Task Excluir_a_receita_fixa_mantem_a_recebida_desvinculada_e_remove_as_futuras()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarAsync<ReceitaJson>(client, "/receitas", Salario3000(status: "Recebida"));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/recorrencias/{criada.RecorrenciaId}")).StatusCode);

        var sobrou = Assert.Single(await ReceitasAsync(client));
        Assert.Equal((criada.Id, (Guid?)null, "Recebida"), (sobrou.Id, sobrou.RecorrenciaId, sobrou.Status));
    }

    // =====================================================================================================
    // Despesa (hoje = 15/01/2027)
    // =====================================================================================================

    [Fact]
    public async Task Internet_com_vencimento_10_02_2027_comeca_em_fevereiro_e_tem_24_ocorrencias()
    {
        var client = await NovoUsuarioAsync();

        var criada = await CriarAsync<DespesaJson>(client, "/despesas", Despesa("2027-02-10"));

        var despesas = await DespesasAsync(client);
        Assert.Equal(24, despesas.Count);
        Assert.DoesNotContain(despesas, d => d.Vencimento.Month == 1 && d.Vencimento.Year == 2027);
        Assert.Equal([D("2027-02-10"), D("2027-03-10"), D("2027-04-10")], despesas.Take(3).Select(d => d.Vencimento));
        Assert.Equal(D("2029-01-10"), despesas[^1].Vencimento);
        Assert.Equal(criada.Id, despesas[0].Id);
        Assert.All(despesas, d => Assert.Equal(("Pendente", 120.00m, criada.RecorrenciaId), (d.Status, d.Valor, d.RecorrenciaId)));
        Assert.False(criada.AjustadaManualmente);

        var recorrencia = Assert.Single(await RecorrenciasAsync(client));
        Assert.Equal(("Despesa", "DiaFixo", (int?)10, D("2027-02-01")),
            (recorrencia.Tipo, recorrencia.RegraDoDia, recorrencia.DiaDoMes, recorrencia.Inicio));
        Assert.Null(recorrencia.MesDeReferencia);
    }

    [Fact]
    public async Task Condominio_no_ultimo_dia_util_cai_em_29_01_26_02_31_03_e_30_04()
    {
        var client = await NovoUsuarioAsync();

        await CriarAsync<DespesaJson>(client, "/despesas",
            Despesa("2027-01-29", regraDoDia: "UltimoDiaUtil", valor: 800.00m, descricao: "Condomínio"));

        Assert.Equal([D("2027-01-29"), D("2027-02-26"), D("2027-03-31"), D("2027-04-30")],
            (await DespesasAsync(client)).Take(4).Select(d => d.Vencimento));
    }

    [Fact]
    public async Task Despesa_no_ultimo_dia_util_com_data_errada_da_400_com_a_data_correta()
    {
        var client = await NovoUsuarioAsync();

        await AssertProblemaAsync(
            await client.PostAsJsonAsync("/despesas", Despesa("2027-02-28", regraDoDia: "UltimoDiaUtil")),
            HttpStatusCode.BadRequest,
            "Com \"Último dia útil\", a data deve ser o último dia útil do mês (26/02/2027).", campo: "vencimento");
        Assert.Empty(await DespesasAsync(client));
    }

    [Fact]
    public async Task Despesa_com_vencimento_em_mes_anterior_e_repetir_da_400()
    {
        var client = await NovoUsuarioAsync();

        await AssertProblemaAsync(await client.PostAsJsonAsync("/despesas", Despesa("2026-12-10")),
            HttpStatusCode.BadRequest, "Para repetir todo mês, a data deve ser a partir do mês atual.", campo: "vencimento");
        Assert.Empty(await DespesasAsync(client));
    }

    [Fact]
    public async Task Despesa_ja_vencida_no_mes_atual_pode_repetir_e_a_proxima_e_a_do_mes_seguinte()
    {
        var client = await NovoUsuarioAsync();

        await CriarAsync<DespesaJson>(client, "/despesas", Despesa("2027-01-05"));

        var despesas = await DespesasAsync(client);
        Assert.Equal(25, despesas.Count);
        Assert.Equal(("Atrasada", D("2027-02-05")), (despesas[0].Status, despesas[1].Vencimento));
        Assert.Equal(D("2027-02-05"), Assert.Single(await RecorrenciasAsync(client)).ProximaOcorrencia);
    }

    [Fact]
    public async Task Repetir_ate_antes_do_vencimento_da_400_e_nada_e_gravado()
    {
        var client = await NovoUsuarioAsync();

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/despesas", Despesa("2027-02-10", repetirAte: "2027-02-09"))).StatusCode);

        Assert.Empty(await DespesasAsync(client));
        Assert.Empty(await RecorrenciasAsync(client));
    }

    [Fact]
    public async Task Despesa_sem_a_caixa_marcada_nao_cria_recorrencia()
    {
        var client = await NovoUsuarioAsync();

        var criada = await CriarAsync<DespesaJson>(client, "/despesas",
            new { descricao = "Luz", categoriaId = Moradia, valor = 90.00m, vencimento = "2027-02-10" });

        Assert.Null(criada.RecorrenciaId);
        Assert.Single(await DespesasAsync(client));
        Assert.Empty(await RecorrenciasAsync(client));
    }

    [Fact]
    public async Task Campos_de_repeticao_no_PUT_da_despesa_dao_400()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarAsync<DespesaJson>(client, "/despesas", Despesa("2027-02-10", repetir: null, regraDoDia: null));

        await AssertProblemaAsync(await client.PutAsJsonAsync($"/despesas/{criada.Id}", Despesa("2027-02-10")),
            HttpStatusCode.BadRequest, RepeticaoEndpoints.SoAoCriar);
    }

    [Fact]
    public async Task Excluir_a_despesa_fixa_mantem_a_paga_e_remove_as_futuras_pendentes()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarAsync<DespesaJson>(client, "/despesas", Despesa("2027-02-10"));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/despesas/{criada.Id}/pagamento",
            new { dataPagamento = "2027-01-15" })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/recorrencias/{criada.RecorrenciaId}")).StatusCode);

        var sobrou = Assert.Single(await DespesasAsync(client));
        Assert.Equal((criada.Id, "Paga", (Guid?)null), (sobrou.Id, sobrou.Status, sobrou.RecorrenciaId));
    }

    [Fact]
    public async Task Editar_a_despesa_fixa_regera_a_primeira_futura_nao_ajustada()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarAsync<DespesaJson>(client, "/despesas", Despesa("2027-02-10"));

        var r = await client.PutAsJsonAsync($"/recorrencias/{criada.RecorrenciaId}", new
        {
            tipo = "Despesa", descricao = "Internet", categoriaId = Moradia, valor = 150.00m, diaDoMes = 12,
            inicio = "2027-02-01",
        });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var despesas = await DespesasAsync(client);
        Assert.Equal(24, despesas.Count);
        Assert.Equal((D("2027-02-12"), 150.00m), (despesas[0].Vencimento, despesas[0].Valor));
    }

    [Fact]
    public async Task Categoria_usada_pela_despesa_fixa_do_formulario_nao_pode_ser_excluida()
    {
        var client = await NovoUsuarioAsync();
        var categoria = await CriarAsync<IdJson>(client, "/categorias", new { nome = "Assinaturas", tipo = "Despesa" });
        await CriarAsync<DespesaJson>(client, "/despesas", Despesa("2027-02-10", categoriaId: categoria.Id));

        await AssertProblemaAsync(await client.DeleteAsync($"/categorias/{categoria.Id}"), HttpStatusCode.Conflict,
            "Esta categoria está em uso e não pode ser excluída.");
    }

    // =====================================================================================================
    // Compra no cartão (fechamento dia 10, vencimento dia 17)
    // =====================================================================================================

    [Fact]
    public async Task Assinatura_de_05_03_2027_e_a_ocorrencia_de_marco_e_gera_25_sem_duplicar_marco()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var criada = await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-03-05"));

        var compras = await ComprasAsync(client);
        Assert.Equal(25, compras.Count);
        Assert.Single(compras, c => c.DataCompra.Year == 2027 && c.DataCompra.Month == 3);
        Assert.Equal(criada.Id, compras[0].Id);
        Assert.False(criada.AjustadaManualmente);
        Assert.Equal(
            [(D("2027-03-05"), D("2027-03-17")), (D("2027-04-05"), D("2027-04-17")), (D("2027-05-05"), D("2027-05-17"))],
            compras.Take(3).Select(c => (c.DataCompra, c.VencimentoFatura)));
        Assert.Equal(D("2029-03-05"), compras[^1].DataCompra);
        Assert.All(compras, c => Assert.Equal((criada.RecorrenciaId, 1, 100.00m), (c.RecorrenciaId, c.QuantidadeParcelas, c.Valor)));
    }

    [Fact]
    public async Task Compra_no_dia_do_fechamento_vai_para_a_fatura_de_17_04_e_a_de_10_04_para_17_05()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-03-10"));

        var compras = await ComprasAsync(client);
        Assert.Equal([(D("2027-03-10"), D("2027-04-17")), (D("2027-04-10"), D("2027-05-17"))],
            compras.Take(2).Select(c => (c.DataCompra, c.VencimentoFatura)));
    }

    [Fact]
    public async Task Compra_em_31_01_2027_repetida_cai_no_ultimo_dia_dos_meses_curtos()
    {
        Hoje("2027-01-31");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-01-31"));

        Assert.Equal(
            [
                (D("2027-01-31"), D("2027-02-17")), (D("2027-02-28"), D("2027-03-17")), (D("2027-03-31"), D("2027-04-17")),
                (D("2027-04-30"), D("2027-05-17")),
            ],
            (await ComprasAsync(client)).Take(4).Select(c => (c.DataCompra, c.VencimentoFatura)));
    }

    [Fact]
    public async Task Compra_com_repetir_ate_30_06_2027_tem_4_ocorrencias_de_marco_a_junho()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-03-05", repetirAte: "2027-06-30"));

        Assert.Equal([D("2027-03-05"), D("2027-04-05"), D("2027-05-05"), D("2027-06-05")],
            (await ComprasAsync(client)).Select(c => c.DataCompra));
    }

    [Fact]
    public async Task Compra_parcelada_em_3_com_repetir_da_400()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        await AssertProblemaAsync(await client.PostAsJsonAsync("/compras", Compra(cartao, "2027-03-05", parcelas: 3)),
            HttpStatusCode.BadRequest, "Para repetir todo mês, a compra deve ser à vista (1 parcela).",
            campo: "quantidadeParcelas");
        Assert.Empty(await ComprasAsync(client));
    }

    [Fact]
    public async Task Compra_de_28_02_2027_no_mes_anterior_com_repetir_da_400()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        await AssertProblemaAsync(await client.PostAsJsonAsync("/compras", Compra(cartao, "2027-02-28")),
            HttpStatusCode.BadRequest, "Para repetir todo mês, a data da compra deve ser no mês atual.",
            campo: "dataCompra");
        Assert.Empty(await ComprasAsync(client));
    }

    [Fact]
    public async Task Compra_com_data_futura_e_repetir_continua_recusada()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        await AssertProblemaAsync(await client.PostAsJsonAsync("/compras", Compra(cartao, "2027-03-21")),
            HttpStatusCode.BadRequest, "A data da compra não pode ser futura.");
    }

    [Fact]
    public async Task Compra_com_repetir_ate_01_03_2027_antes_da_compra_da_400_e_nenhuma_compra_e_criada()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-03-01", repetir: null, descricao: "Mercado"));
        var antes = (await ComprasAsync(client)).Count;

        await AssertProblemaAsync(await client.PostAsJsonAsync("/compras", Compra(cartao, "2027-03-05", repetirAte: "2027-03-01")),
            HttpStatusCode.BadRequest, "\"Repetir até\" não pode ser anterior à data do lançamento.", campo: "repetirAte");

        Assert.Equal(1, antes);
        Assert.Equal("Mercado", Assert.Single(await ComprasAsync(client)).Descricao);
        Assert.Empty(await RecorrenciasAsync(client));
    }

    [Fact]
    public async Task Compra_com_ultimo_dia_util_da_400()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        await AssertProblemaAsync(
            await client.PostAsJsonAsync("/compras", Compra(cartao, "2027-03-05", regraDoDia: "UltimoDiaUtil")),
            HttpStatusCode.BadRequest, "Compra recorrente no cartão só aceita \"Dia fixo\".", campo: "regraDoDia");
    }

    [Fact]
    public async Task Fatura_que_vence_17_04_2027_tem_100_e_mostra_a_assinatura_como_recorrente()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var criada = await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-03-05"));

        var fatura = Assert.Single(await FaturasAsync(client, "2027-04"));

        Assert.Equal((D("2027-04-17"), 100.00m), (fatura.Vencimento, fatura.Valor));
        var parcela = Assert.Single(fatura.Parcelas);
        Assert.Equal(("Assinatura", 100.00m, criada.RecorrenciaId), (parcela.Descricao, parcela.Valor, parcela.RecorrenciaId));
        // A fatura de março traz a própria compra do formulário, também como recorrente.
        var marco = Assert.Single((await FaturasAsync(client, "2027-03")).Single().Parcelas);
        Assert.Equal((criada.Id, criada.RecorrenciaId), (marco.CompraId, marco.RecorrenciaId));
    }

    [Fact]
    public async Task Fatura_com_compra_avulsa_mostra_recorrencia_nula()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-03-12", repetir: null));

        var parcela = Assert.Single(Assert.Single(await FaturasAsync(client, "2027-04")).Parcelas);

        Assert.Null(parcela.RecorrenciaId);
    }

    [Fact]
    public async Task Lista_de_recorrencias_mostra_o_cartao_e_o_vencimento_da_proxima_fatura()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-03-05"));

        var recorrencia = Assert.Single(await RecorrenciasAsync(client));

        Assert.Equal(("CompraCartao", cartao, D("2027-03-01")), (recorrencia.Tipo, recorrencia.CartaoId, recorrencia.Inicio));
        Assert.Equal((D("2027-04-05"), D("2027-04-17")), (recorrencia.ProximaOcorrencia, recorrencia.ProximaFaturaVencimento));
        var umaSo = await client.GetFromJsonAsync<RecorrenciaJson>($"/recorrencias/{recorrencia.Id}");
        Assert.Equal(D("2027-04-17"), umaSo!.ProximaFaturaVencimento);
    }

    [Fact]
    public async Task Proxima_fatura_vem_da_compra_gravada_mesmo_com_ajuste_manual()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-03-05"));
        var abril = (await ComprasAsync(client))[1];

        var editada = await client.PutAsJsonAsync($"/compras/{abril.Id}", new
        {
            descricao = "Assinatura", categoriaId = Lazer, valor = 100.00m, dataCompra = "2027-04-05", cartaoId = cartao,
            mesFatura = "2027-05", quantidadeParcelas = 1,
        });

        Assert.Equal(HttpStatusCode.OK, editada.StatusCode);
        Assert.Equal(D("2027-05-17"), Assert.Single(await RecorrenciasAsync(client)).ProximaFaturaVencimento);
    }

    [Fact]
    public async Task Sem_ocorrencia_futura_gravada_a_proxima_fatura_e_calculada_pela_regra_do_cartao()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        // Início além da janela (03/2029): nada gravado ainda; a próxima pela regra é 12/06/2029 (depois do fechamento).
        await CriarAsync<IdJson>(client, "/recorrencias", new
        {
            tipo = "CompraCartao", descricao = "Seguro", categoriaId = Lazer, valor = 50.00m, diaDoMes = 12,
            inicio = "2029-06-12", cartaoId = cartao,
        });

        var recorrencia = Assert.Single(await RecorrenciasAsync(client));

        Assert.Equal((D("2029-06-12"), D("2029-07-17")), (recorrencia.ProximaOcorrencia, recorrencia.ProximaFaturaVencimento));
    }

    [Fact]
    public async Task Receita_e_despesa_fixas_nao_tem_vencimento_de_fatura()
    {
        var client = await NovoUsuarioAsync();
        await CriarAsync<DespesaJson>(client, "/despesas", Despesa("2027-02-10"));

        Assert.Null(Assert.Single(await RecorrenciasAsync(client)).ProximaFaturaVencimento);
    }

    [Fact]
    public async Task Compra_sem_a_caixa_marcada_nao_cria_recorrencia()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var criada = await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-02-28", repetir: false, parcelas: 3));

        Assert.Null(criada.RecorrenciaId);
        Assert.Single(await ComprasAsync(client));
        Assert.Empty(await RecorrenciasAsync(client));
    }

    [Fact]
    public async Task Compra_com_ajuste_manual_da_fatura_mantem_o_ajuste_so_na_primeira()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var criada = await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-03-05", mesFatura: "2027-04"));

        var compras = await ComprasAsync(client);
        Assert.Equal(D("2027-04-17"), criada.VencimentoFatura);
        // A ocorrência de abril segue a regra do cartão e também vence em 17/04: a fatura de abril tem as duas.
        Assert.Equal((D("2027-04-05"), D("2027-04-17")), (compras[1].DataCompra, compras[1].VencimentoFatura));
        Assert.Equal(200.00m, Assert.Single(await FaturasAsync(client, "2027-04")).Valor);
    }

    [Fact]
    public async Task Excluir_a_compra_recorrente_mantem_a_de_fatura_paga_e_remove_as_futuras()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var criada = await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-03-05"));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/faturas/{cartao}/2027-03/pagamento",
            new { dataPagamento = "2027-03-17" })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/recorrencias/{criada.RecorrenciaId}")).StatusCode);

        var sobrou = Assert.Single(await ComprasAsync(client));
        Assert.Equal((criada.Id, (Guid?)null), (sobrou.Id, sobrou.RecorrenciaId));
    }

    private const string FaturaPagaProxima1704 =
        "Uma parcela desta compra cairia numa fatura já paga deste cartão. Escolha outro mês da fatura " +
        "ou desfaça o pagamento dessa fatura antes. A próxima fatura em aberto vence em 17/04/2027.";

    /// <summary>Hoje 20/03/2027: a fatura de março (fecha 10/03, vence 17/03) tem uma compra avulsa e está paga.</summary>
    private async Task<(HttpClient Client, Guid Cartao)> FaturaDeMarcoPagaAsync()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-03-01", repetir: null, descricao: "Avulsa"));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/faturas/{cartao}/2027-03/pagamento",
            new { dataPagamento = "2027-03-17" })).StatusCode);
        return (client, cartao);
    }

    [Fact]
    public async Task Compra_repetida_de_05_03_2027_com_a_fatura_de_marco_paga_da_409_com_17_04_2027_e_nada_gravado()
    {
        var (client, cartao) = await FaturaDeMarcoPagaAsync();

        await AssertProblemaAsync(await client.PostAsJsonAsync("/compras", Compra(cartao, "2027-03-05")),
            HttpStatusCode.Conflict, FaturaPagaProxima1704);

        Assert.Equal(["Avulsa"], (await ComprasAsync(client)).Select(c => c.Descricao));
        Assert.Empty(await RecorrenciasAsync(client));
    }

    [Fact]
    public async Task Compra_repetida_com_mes_da_fatura_ajustado_para_marco_pago_da_409_com_17_04_2027_e_nada_gravado()
    {
        var (client, cartao) = await FaturaDeMarcoPagaAsync();

        // Pela regra, 15/03 iria para a fatura de abril; o ajuste manual a põe na de março, já paga.
        await AssertProblemaAsync(
            await client.PostAsJsonAsync("/compras", Compra(cartao, "2027-03-15", mesFatura: "2027-03")),
            HttpStatusCode.Conflict, FaturaPagaProxima1704);

        Assert.Equal(["Avulsa"], (await ComprasAsync(client)).Select(c => c.Descricao));
        Assert.Empty(await RecorrenciasAsync(client));
    }

    [Fact]
    public async Task Compra_sem_repetir_de_05_03_2027_com_a_fatura_de_marco_paga_da_409_com_17_04_2027_e_nada_gravado()
    {
        var (client, cartao) = await FaturaDeMarcoPagaAsync();

        await AssertProblemaAsync(await client.PostAsJsonAsync("/compras", Compra(cartao, "2027-03-05", repetir: null)),
            HttpStatusCode.Conflict, FaturaPagaProxima1704);

        Assert.Equal(["Avulsa"], (await ComprasAsync(client)).Select(c => c.Descricao));
        Assert.Empty(await RecorrenciasAsync(client));
    }

    [Fact]
    public async Task Compra_sem_repetir_ajustada_para_fevereiro_com_fevereiro_e_marco_pagos_aponta_17_04_2027()
    {
        var (client, cartao) = await FaturaDeMarcoPagaAsync();
        // Fevereiro (fecha 10/02, vence 17/02) também com uma compra avulsa e paga: a próxima em aberto pula março.
        await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-02-01", repetir: null, descricao: "Avulsa de fevereiro"));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/faturas/{cartao}/2027-02/pagamento",
            new { dataPagamento = "2027-02-17" })).StatusCode);

        await AssertProblemaAsync(
            await client.PostAsJsonAsync("/compras", Compra(cartao, "2027-03-05", repetir: null, mesFatura: "2027-02")),
            HttpStatusCode.Conflict, FaturaPagaProxima1704);

        Assert.Equal(2, (await ComprasAsync(client)).Count);
    }
    [Fact]
    public async Task Cartao_usado_pela_compra_recorrente_do_formulario_nao_pode_ser_excluido()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-03-05"));

        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/cartoes/{cartao}")).StatusCode);
    }

    [Fact]
    public async Task Campos_de_repeticao_no_PUT_da_compra_dao_400()
    {
        Hoje("2027-03-20");
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var criada = await CriarAsync<CompraJson>(client, "/compras", Compra(cartao, "2027-03-05", repetir: null));

        await AssertProblemaAsync(await client.PutAsJsonAsync($"/compras/{criada.Id}", Compra(cartao, "2027-03-05")),
            HttpStatusCode.BadRequest, RepeticaoEndpoints.SoAoCriar);
    }

    // =====================================================================================================
    // Isolamento entre usuários
    // =====================================================================================================

    [Fact]
    public async Task Usuario_B_nao_ve_nem_usa_a_recorrencia_criada_pelo_formulario_do_A()
    {
        Hoje("2027-03-20");
        var a = await NovoUsuarioAsync();
        var b = await NovoUsuarioAsync();
        var cartaoA = await CartaoAsync(a);
        var compra = await CriarAsync<CompraJson>(a, "/compras", Compra(cartaoA, "2027-03-05"));
        var receita = await CriarAsync<ReceitaJson>(a, "/receitas", Salario3000(data: "2027-03-31", mesReferencia: null));
        var id = compra.RecorrenciaId!.Value;

        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/recorrencias/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.PutAsJsonAsync($"/recorrencias/{id}", new
        {
            tipo = "CompraCartao", descricao = "X", categoriaId = Lazer, valor = 1.00m, diaDoMes = 5,
            inicio = "2027-03-01", cartaoId = cartaoA,
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.DeleteAsync($"/recorrencias/{receita.RecorrenciaId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/compras/{compra.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/receitas/{receita.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await b.PostAsJsonAsync("/compras", Compra(cartaoA, "2027-03-05"))).StatusCode);
        Assert.Empty(await RecorrenciasAsync(b));
        Assert.Empty(await ComprasAsync(b));
        Assert.Empty(await ReceitasAsync(b));
        Assert.Equal(2, (await RecorrenciasAsync(a)).Count);
    }
}
