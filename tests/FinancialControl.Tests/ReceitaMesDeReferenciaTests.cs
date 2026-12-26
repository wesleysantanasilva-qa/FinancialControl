using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinancialControl.Web;

namespace FinancialControl.Tests;

/// <summary>
/// Mês de referência da receita: com ele, a receita entra na lista (?mes=) e no saldo desse mês, e não no da data.
/// Sem ele, vale o mês da data. Relógio fixo: hoje é 17/12/2026 em São Paulo.
/// Os valores esperados foram calculados à mão e ficam escritos nos testes.
/// </summary>
public class ReceitaMesDeReferenciaTests : IClassFixture<ApiComRelogioFixo>
{
    private const string Senha = "Senha@123";
    private const string SaoPaulo = "America/Sao_Paulo";
    private const string MensagemFormatoInvalido = "Mês de referência inválido. Use o formato AAAA-MM.";

    // IDs fixos das categorias padrão (CategoriasPadrao.cs).
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");

    private readonly ApiComRelogioFixo _factory;

    public ReceitaMesDeReferenciaTests(ApiComRelogioFixo factory)
    {
        _factory = factory;
        _factory.Relogio.Agora = ApiComRelogioFixo.Inicio;
    }

    private record ReceitaJson(Guid Id, string Descricao, decimal Valor, DateOnly Data, string Status,
        string? MesReferencia, string? MesEfetivo);

    private record SaldoJson(string Mes, decimal ReceitasPrevistas, decimal ReceitasRecebidas, decimal TotalReceitas,
        decimal DespesasPendentes, decimal DespesasAtrasadas, decimal DespesasPagas, decimal TotalDespesas,
        decimal SaldoProjetado, decimal SaldoRealizado);

    private static SaldoJson Zerado(string mes) => new(mes, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m);

    private async Task<HttpClient> NovoUsuarioAsync()
    {
        var client = _factory.CreateClient();
        var email = $"{Guid.NewGuid():N}@exemplo.com";
        (await client.PostAsJsonAsync("/auth/register", new { email, password = Senha })).EnsureSuccessStatusCode();
        var login = await (await client.PostAsJsonAsync("/auth/login", new { email, password = Senha }))
            .Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        client.DefaultRequestHeaders.Add(RelogioDoUsuario.Cabecalho, SaoPaulo);
        return client;
    }

    private static object Corpo(string descricao = "Salário", decimal valor = 5000.00m, string data = "2027-01-31",
        string status = "Recebida", string? mesReferencia = null) =>
        new { descricao, categoriaId = Salario, valor, data, status, mesReferencia };

    private static async Task<ReceitaJson> CriarOkAsync(HttpClient client, object corpo)
    {
        var response = await client.PostAsJsonAsync("/receitas", corpo);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ReceitaJson>())!;
    }

    private static async Task<List<Guid>> IdsDoMesAsync(HttpClient client, string mes) =>
        (await client.GetFromJsonAsync<List<ReceitaJson>>($"/receitas?mes={mes}"))!.Select(r => r.Id).ToList();

    private static async Task<SaldoJson> SaldoAsync(HttpClient client, string mes)
    {
        var response = await client.GetAsync($"/saldo?mes={mes}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SaldoJson>())!;
    }

    private static async Task<string?> DetalheAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    // ---- O bug: salário recebido em 31/01 que é de fevereiro ----

    [Fact]
    public async Task Receita_recebida_em_31_01_com_referencia_2027_02_entra_no_saldo_de_fevereiro_e_nao_no_de_janeiro()
    {
        var client = await NovoUsuarioAsync();
        await CriarOkAsync(client, Corpo(valor: 5000.00m, data: "2027-01-31", mesReferencia: "2027-02"));

        Assert.Equal(new SaldoJson("2027-02",
            ReceitasPrevistas: 0m,
            ReceitasRecebidas: 5000.00m,
            TotalReceitas: 5000.00m,
            DespesasPendentes: 0m,
            DespesasAtrasadas: 0m,
            DespesasPagas: 0m,
            TotalDespesas: 0m,
            SaldoProjetado: 5000.00m,
            SaldoRealizado: 5000.00m), await SaldoAsync(client, "2027-02"));
        Assert.Equal(Zerado("2027-01"), await SaldoAsync(client, "2027-01"));
    }

    [Fact]
    public async Task Receita_recebida_em_31_01_com_referencia_2027_02_aparece_na_lista_de_fevereiro_e_nao_na_de_janeiro()
    {
        var client = await NovoUsuarioAsync();
        var salario = await CriarOkAsync(client, Corpo(data: "2027-01-31", mesReferencia: "2027-02"));

        Assert.Equal([salario.Id], await IdsDoMesAsync(client, "2027-02"));
        Assert.Empty(await IdsDoMesAsync(client, "2027-01"));
    }

    // ---- Sem mês de referência: vale o mês da data ----

    [Fact]
    public async Task Receita_de_31_01_sem_mes_de_referencia_fica_em_janeiro_na_lista_e_no_saldo()
    {
        var client = await NovoUsuarioAsync();
        var receita = await CriarOkAsync(client, Corpo(valor: 5000.00m, data: "2027-01-31", mesReferencia: null));

        Assert.Null(receita.MesReferencia);
        Assert.Equal("2027-01", receita.MesEfetivo);
        Assert.Equal([receita.Id], await IdsDoMesAsync(client, "2027-01"));
        Assert.Empty(await IdsDoMesAsync(client, "2027-02"));
        Assert.Equal(5000.00m, (await SaldoAsync(client, "2027-01")).SaldoRealizado);
        Assert.Equal(Zerado("2027-02"), await SaldoAsync(client, "2027-02"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Mes_de_referencia_vazio_vale_como_nao_informado(string vazio)
    {
        var client = await NovoUsuarioAsync();

        var receita = await CriarOkAsync(client, Corpo(data: "2027-01-31", mesReferencia: vazio));

        Assert.Null(receita.MesReferencia);
        Assert.Equal("2027-01", receita.MesEfetivo);
        Assert.Equal([receita.Id], await IdsDoMesAsync(client, "2027-01"));
    }

    [Fact]
    public async Task Mes_de_referencia_igual_ao_mes_da_data_mantem_a_receita_no_mesmo_mes()
    {
        var client = await NovoUsuarioAsync();

        var receita = await CriarOkAsync(client, Corpo(data: "2027-01-31", mesReferencia: "2027-01"));

        Assert.Equal("2027-01", receita.MesReferencia);
        Assert.Equal([receita.Id], await IdsDoMesAsync(client, "2027-01"));
        Assert.Empty(await IdsDoMesAsync(client, "2027-02"));
    }

    // ---- Virada de ano ----

    [Fact]
    public async Task Receita_de_31_12_com_referencia_2027_01_entra_em_janeiro_de_2027_e_nao_em_dezembro_de_2026()
    {
        var client = await NovoUsuarioAsync();
        var receita = await CriarOkAsync(client,
            Corpo(valor: 4200.00m, data: "2026-12-31", status: "Prevista", mesReferencia: "2027-01"));

        Assert.Equal("2027-01", receita.MesReferencia);
        Assert.Equal("2027-01", receita.MesEfetivo);
        Assert.Equal(new DateOnly(2026, 12, 31), receita.Data);
        Assert.Equal([receita.Id], await IdsDoMesAsync(client, "2027-01"));
        Assert.Empty(await IdsDoMesAsync(client, "2026-12"));
        Assert.Equal(new SaldoJson("2027-01",
            ReceitasPrevistas: 4200.00m,
            ReceitasRecebidas: 0m,
            TotalReceitas: 4200.00m,
            DespesasPendentes: 0m,
            DespesasAtrasadas: 0m,
            DespesasPagas: 0m,
            TotalDespesas: 0m,
            SaldoProjetado: 4200.00m,
            SaldoRealizado: 0m), await SaldoAsync(client, "2027-01"));
        Assert.Equal(Zerado("2026-12"), await SaldoAsync(client, "2026-12"));
    }

    // ---- Saldo projetado e realizado juntos ----

    [Fact]
    public async Task Saldo_de_fevereiro_soma_receitas_por_referencia_e_pela_data_e_desconta_as_despesas()
    {
        var client = await NovoUsuarioAsync();
        await CriarOkAsync(client, Corpo("Salário", 5000.00m, "2027-01-31", "Recebida", "2027-02"));
        await CriarOkAsync(client, Corpo("Bônus", 1500.00m, "2027-01-31", "Prevista", "2027-02"));
        await CriarOkAsync(client, Corpo("Freela", 250.00m, "2027-02-15", "Recebida", null));
        await CriarOkAsync(client, Corpo("Aluguel antigo", 999.99m, "2027-02-28", "Recebida", "2027-03"));
        var despesa = await client.PostAsJsonAsync("/despesas",
            new { descricao = "Aluguel", categoriaId = Moradia, valor = 300.00m, vencimento = "2027-02-10" });
        Assert.Equal(HttpStatusCode.Created, despesa.StatusCode);

        var fevereiro = await SaldoAsync(client, "2027-02");

        Assert.Equal(new SaldoJson("2027-02",
            ReceitasPrevistas: 1500.00m,   // Bônus
            ReceitasRecebidas: 5250.00m,   // 5000,00 + 250,00 (a de 28/02 é de março)
            TotalReceitas: 6750.00m,       // 1500,00 + 5250,00
            DespesasPendentes: 300.00m,
            DespesasAtrasadas: 0m,
            DespesasPagas: 0m,
            TotalDespesas: 300.00m,
            SaldoProjetado: 6450.00m,      // 6750,00 − 300,00
            SaldoRealizado: 5250.00m), fevereiro); // 5250,00 − 0
        Assert.Equal(Zerado("2027-01"), await SaldoAsync(client, "2027-01"));
        Assert.Equal(999.99m, (await SaldoAsync(client, "2027-03")).ReceitasRecebidas);
    }

    // ---- Formato inválido ----

    [Theory]
    [InlineData("2027-13")]
    [InlineData("2027-2")]
    [InlineData("2027-00")]
    [InlineData("27-02")]
    [InlineData("2027/02")]
    [InlineData("2027-02-01")]
    [InlineData("fevereiro")]
    public async Task Mes_de_referencia_em_formato_invalido_e_recusado_ao_criar(string mesReferencia)
    {
        var client = await NovoUsuarioAsync();

        var response = await client.PostAsJsonAsync("/receitas", Corpo(mesReferencia: mesReferencia));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(MensagemFormatoInvalido, await DetalheAsync(response));
        Assert.Empty((await client.GetFromJsonAsync<List<ReceitaJson>>("/receitas"))!);
    }

    [Theory]
    [InlineData("2027-13")]
    [InlineData("2027-2")]
    public async Task Mes_de_referencia_em_formato_invalido_e_recusado_ao_editar_sem_alterar_a_receita(
        string mesReferencia)
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client, Corpo(mesReferencia: "2027-02"));

        var response = await client.PutAsJsonAsync($"/receitas/{criada.Id}",
            Corpo(descricao: "Outra", mesReferencia: mesReferencia));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(MensagemFormatoInvalido, await DetalheAsync(response));
        Assert.Equal(criada, await client.GetFromJsonAsync<ReceitaJson>($"/receitas/{criada.Id}"));
    }

    // ---- Editar ----

    [Fact]
    public async Task Editar_definindo_mes_de_referencia_move_a_receita_para_o_mes_informado()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client, Corpo(data: "2027-01-31", mesReferencia: null));

        var response = await client.PutAsJsonAsync($"/receitas/{criada.Id}",
            Corpo(data: "2027-01-31", mesReferencia: "2027-02"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("2027-02", (await response.Content.ReadFromJsonAsync<ReceitaJson>())!.MesReferencia);
        Assert.Equal([criada.Id], await IdsDoMesAsync(client, "2027-02"));
        Assert.Empty(await IdsDoMesAsync(client, "2027-01"));
    }

    [Fact]
    public async Task Editar_sem_mes_de_referencia_limpa_a_referencia_e_volta_ao_mes_da_data()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client, Corpo(data: "2027-01-31", mesReferencia: "2027-02"));

        var response = await client.PutAsJsonAsync($"/receitas/{criada.Id}",
            Corpo(data: "2027-01-31", mesReferencia: null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var editada = (await response.Content.ReadFromJsonAsync<ReceitaJson>())!;
        Assert.Null(editada.MesReferencia);
        Assert.Equal("2027-01", editada.MesEfetivo);
        Assert.Equal([criada.Id], await IdsDoMesAsync(client, "2027-01"));
        Assert.Empty(await IdsDoMesAsync(client, "2027-02"));
    }

    // ---- Isolamento entre usuários ----

    [Fact]
    public async Task Receita_com_mes_de_referencia_de_outro_usuario_nao_entra_na_lista_nem_no_saldo()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        var daAna = await CriarOkAsync(ana, Corpo(valor: 5000.00m, data: "2027-01-31", mesReferencia: "2027-02"));
        var doBruno = await CriarOkAsync(bruno, Corpo(valor: 1200.00m, data: "2027-01-31", mesReferencia: "2027-02"));

        Assert.Equal([doBruno.Id], await IdsDoMesAsync(bruno, "2027-02"));
        Assert.Equal([daAna.Id], await IdsDoMesAsync(ana, "2027-02"));
        Assert.Equal(1200.00m, (await SaldoAsync(bruno, "2027-02")).TotalReceitas);
        Assert.Equal(5000.00m, (await SaldoAsync(ana, "2027-02")).TotalReceitas);
        Assert.Equal(HttpStatusCode.NotFound, (await bruno.GetAsync($"/receitas/{daAna.Id}")).StatusCode);
    }
}
