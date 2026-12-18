using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinancialControl.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialControl.Tests;

/// <summary>API com o relógio das despesas parado num instante conhecido (o Identity segue no relógio real).</summary>
public class ApiComRelogioFixo : ApiFactory
{
    // 18/12/2026 01:30 UTC = 17/12/2026 22:30 em São Paulo. Em UTC já seria o dia 18.
    public static readonly DateTimeOffset Inicio = new(2026, 12, 18, 1, 30, 0, TimeSpan.Zero);

    public RelogioFixo Relogio { get; } = new(Inicio);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s => s.AddSingleton(new RelogioDoUsuario(Relogio)));
    }
}

public class DespesasTests : IClassFixture<ApiComRelogioFixo>
{
    private const string Senha = "Senha@123";
    private const string SaoPaulo = "America/Sao_Paulo";

    // Hoje em São Paulo no relógio fixo.
    private static readonly DateOnly Hoje = new(2026, 12, 17);
    private static readonly DateOnly Ontem = Hoje.AddDays(-1);
    private static readonly DateOnly Amanha = Hoje.AddDays(1);

    // IDs fixos das categorias padrão (CategoriasPadrao.cs).
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");
    private static readonly Guid Alimentacao = new("0b6f4b3e-0001-4c3a-9a10-000000000004");

    private readonly ApiComRelogioFixo _factory;

    public DespesasTests(ApiComRelogioFixo factory)
    {
        _factory = factory;
        // Os testes de uma classe rodam em sequência; cada um começa no mesmo instante.
        _factory.Relogio.Agora = ApiComRelogioFixo.Inicio;
    }

    private record DespesaJson(Guid Id, string Descricao, Guid CategoriaId, decimal Valor, DateOnly Vencimento,
        string Status, DateOnly? DataPagamento);

    private record CategoriaJson(Guid Id, string Nome, string Tipo, bool Padrao);

    private async Task<HttpClient> NovoUsuarioAsync(string? fuso = SaoPaulo)
    {
        var client = _factory.CreateClient();
        var email = $"{Guid.NewGuid():N}@exemplo.com";
        (await client.PostAsJsonAsync("/auth/register", new { email, password = Senha })).EnsureSuccessStatusCode();
        var login = await (await client.PostAsJsonAsync("/auth/login", new { email, password = Senha }))
            .Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        if (fuso is not null) client.DefaultRequestHeaders.Add(RelogioDoUsuario.Cabecalho, fuso);
        return client;
    }

    private static string Iso(DateOnly data) => data.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static object Corpo(string? descricao = "Aluguel", Guid? categoriaId = null, decimal? valor = 1500m,
        string? vencimento = "2026-12-10") =>
        new { descricao, categoriaId = categoriaId ?? Moradia, valor, vencimento };

    private static Task<HttpResponseMessage> CriarAsync(HttpClient client, object corpo) =>
        client.PostAsJsonAsync("/despesas", corpo);

    private static async Task<DespesaJson> CriarOkAsync(HttpClient client, object? corpo = null)
    {
        var response = await CriarAsync(client, corpo ?? Corpo());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DespesaJson>())!;
    }

    private static Task<DespesaJson> CriarComVencimentoAsync(HttpClient client, DateOnly vencimento,
        string descricao = "Conta") =>
        CriarOkAsync(client, Corpo(descricao, vencimento: Iso(vencimento)));

    private static async Task<DespesaJson> ObterAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<DespesaJson>($"/despesas/{id}"))!;

    private static async Task<List<DespesaJson>> ListarAsync(HttpClient client, string? mes = null) =>
        (await client.GetFromJsonAsync<List<DespesaJson>>(mes is null ? "/despesas" : $"/despesas?mes={mes}"))!;

    private static Task<HttpResponseMessage> PagarAsync(HttpClient client, Guid id, string? data = null) =>
        data is null
            ? client.PostAsync($"/despesas/{id}/pagamento", null)
            : client.PostAsJsonAsync($"/despesas/{id}/pagamento", new { dataPagamento = data });

    private static async Task<string?> DetalheAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    private static async Task<CategoriaJson> CriarCategoriaAsync(HttpClient client, string nome, string tipo)
    {
        var response = await client.PostAsJsonAsync("/categorias", new { nome, tipo });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CategoriaJson>())!;
    }

    // ---- Criar ----

    [Fact]
    public async Task Cria_despesa_pendente_com_todos_os_campos()
    {
        var client = await NovoUsuarioAsync();

        var criada = await CriarOkAsync(client, Corpo("  Aluguel de dezembro  ", Moradia, 1500.5m, "2026-12-20"));

        Assert.Equal("Aluguel de dezembro", criada.Descricao);
        Assert.Equal(Moradia, criada.CategoriaId);
        Assert.Equal(1500.50m, criada.Valor);
        Assert.Equal(new DateOnly(2026, 12, 20), criada.Vencimento);
        Assert.Equal("Pendente", criada.Status);
        Assert.Null(criada.DataPagamento);
        Assert.Equal(criada, await ObterAsync(client, criada.Id));
    }

    [Fact]
    public async Task Status_enviado_na_criacao_e_ignorado_e_a_despesa_nasce_pendente()
    {
        var client = await NovoUsuarioAsync();

        var criada = await CriarOkAsync(client, new
        {
            descricao = "Mercado", categoriaId = Alimentacao, valor = 80m, vencimento = "2026-12-20",
            status = "Paga", dataPagamento = "2026-12-01",
        });

        Assert.Equal("Pendente", criada.Status);
        Assert.Null(criada.DataPagamento);
    }

    // ---- Campos obrigatórios ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Descricao_vazia_e_recusada(string? descricao)
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, Corpo(descricao: descricao));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Informe a descrição da despesa.", await DetalheAsync(response));
        Assert.Empty(await ListarAsync(client));
    }

    [Fact]
    public async Task Descricao_com_200_caracteres_e_aceita_e_com_201_e_recusada()
    {
        var client = await NovoUsuarioAsync();

        await CriarOkAsync(client, Corpo(descricao: new string('a', 200)));
        var longa = await CriarAsync(client, Corpo(descricao: new string('a', 201)));

        Assert.Equal(HttpStatusCode.BadRequest, longa.StatusCode);
        Assert.Equal("A descrição deve ter no máximo 200 caracteres.", await DetalheAsync(longa));
        Assert.Single(await ListarAsync(client));
    }

    [Fact]
    public async Task Categoria_ausente_e_recusada()
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client,
            new { descricao = "Aluguel", categoriaId = (Guid?)null, valor = 10m, vencimento = "2026-12-10" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Informe a categoria da despesa.", await DetalheAsync(response));
    }

    [Fact]
    public async Task Valor_ausente_e_recusado()
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, Corpo(valor: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Informe o valor da despesa.", await DetalheAsync(response));
    }

    [Fact]
    public async Task Vencimento_ausente_e_recusado()
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, Corpo(vencimento: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Informe o vencimento da despesa.", await DetalheAsync(response));
    }

    // ---- Valor ----

    [Theory]
    [InlineData("0")]
    [InlineData("0.00")]
    [InlineData("-0.01")]
    [InlineData("-100")]
    public async Task Valor_zero_ou_negativo_e_recusado(string valor)
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, Corpo(valor: decimal.Parse(valor, CultureInfo.InvariantCulture)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("O valor deve ser maior que zero.", await DetalheAsync(response));
        Assert.Empty(await ListarAsync(client));
    }

    [Theory]
    [InlineData("10.123")]
    [InlineData("0.001")]
    public async Task Valor_com_mais_de_2_casas_decimais_e_recusado(string valor)
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, Corpo(valor: decimal.Parse(valor, CultureInfo.InvariantCulture)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("O valor deve ter no máximo 2 casas decimais.", await DetalheAsync(response));
    }

    [Fact]
    public async Task Valor_minimo_de_um_centavo_e_aceito()
    {
        var client = await NovoUsuarioAsync();

        var criada = await CriarOkAsync(client, Corpo(valor: 0.01m));

        Assert.Equal(0.01m, criada.Valor);
    }

    [Fact]
    public async Task Valor_maximo_das_receitas_e_aceito_e_um_centavo_acima_e_recusado()
    {
        var client = await NovoUsuarioAsync();

        var maximo = await CriarOkAsync(client, Corpo(valor: 999_999_999_999.99m));
        var acima = await CriarAsync(client, Corpo(valor: 1_000_000_000_000m));

        Assert.Equal(999_999_999_999.99m, maximo.Valor);
        Assert.Equal(HttpStatusCode.BadRequest, acima.StatusCode);
        Assert.Equal("O valor está acima do máximo permitido (R$ 999.999.999.999,99).", await DetalheAsync(acima));
    }

    // ---- Categoria ----

    [Fact]
    public async Task Categoria_de_despesa_padrao_ou_do_proprio_usuario_e_aceita()
    {
        var client = await NovoUsuarioAsync();
        var pets = await CriarCategoriaAsync(client, "Pets", "Despesa");

        var padrao = await CriarOkAsync(client, Corpo(categoriaId: Alimentacao));
        var propria = await CriarOkAsync(client, Corpo(categoriaId: pets.Id));

        Assert.Equal(Alimentacao, padrao.CategoriaId);
        Assert.Equal(pets.Id, propria.CategoriaId);
    }

    [Fact]
    public async Task Categoria_de_receita_e_recusada()
    {
        var client = await NovoUsuarioAsync();
        var propriaDeReceita = await CriarCategoriaAsync(client, "Freelas", "Receita");

        var padrao = await CriarAsync(client, Corpo(categoriaId: Salario));
        var propria = await CriarAsync(client, Corpo(categoriaId: propriaDeReceita.Id));

        Assert.Equal(HttpStatusCode.BadRequest, padrao.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, propria.StatusCode);
        Assert.Equal("Categoria inválida: escolha uma categoria de despesa.", await DetalheAsync(padrao));
        Assert.Empty(await ListarAsync(client));
    }

    [Fact]
    public async Task Categoria_de_despesa_de_outro_usuario_e_recusada()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        var daAna = await CriarCategoriaAsync(ana, "Pets", "Despesa");

        var response = await CriarAsync(bruno, Corpo(categoriaId: daAna.Id));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Categoria inválida: escolha uma categoria de despesa.", await DetalheAsync(response));
        Assert.Empty(await ListarAsync(bruno));
    }

    [Fact]
    public async Task Categoria_inexistente_e_recusada()
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, Corpo(categoriaId: Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Atrasada x pendente (data local do usuário) ----

    [Fact]
    public async Task Pendente_que_venceu_ontem_aparece_atrasada()
    {
        var client = await NovoUsuarioAsync();

        var despesa = await CriarComVencimentoAsync(client, Ontem);

        Assert.Equal("Atrasada", despesa.Status);
        Assert.Equal("Atrasada", (await ObterAsync(client, despesa.Id)).Status);
    }

    [Fact]
    public async Task Pendente_que_vence_hoje_no_fuso_do_usuario_continua_pendente_mesmo_ja_sendo_amanha_em_utc()
    {
        var client = await NovoUsuarioAsync(SaoPaulo);

        var despesa = await CriarComVencimentoAsync(client, Hoje);

        Assert.Equal("Pendente", despesa.Status);
        Assert.Equal("Pendente", (await ListarAsync(client)).Single().Status);
    }

    [Fact]
    public async Task Pendente_que_vence_amanha_continua_pendente()
    {
        var client = await NovoUsuarioAsync();

        var despesa = await CriarComVencimentoAsync(client, Amanha);

        Assert.Equal("Pendente", despesa.Status);
    }

    [Fact]
    public async Task Lista_mostra_ontem_atrasada_e_hoje_e_amanha_pendentes()
    {
        var client = await NovoUsuarioAsync();
        await CriarComVencimentoAsync(client, Ontem, "Ontem");
        await CriarComVencimentoAsync(client, Hoje, "Hoje");
        await CriarComVencimentoAsync(client, Amanha, "Amanhã");

        var lista = await ListarAsync(client);

        Assert.Equal(["Atrasada", "Pendente", "Pendente"], lista.Select(d => d.Status));
        Assert.Equal(["Ontem", "Hoje", "Amanhã"], lista.Select(d => d.Descricao));
    }

    [Fact]
    public async Task Em_fuso_ja_no_dia_seguinte_a_despesa_de_hoje_em_sao_paulo_aparece_atrasada()
    {
        var client = await NovoUsuarioAsync("Asia/Tokyo"); // lá já é 18/12

        var despesa = await CriarComVencimentoAsync(client, Hoje);

        Assert.Equal("Atrasada", despesa.Status);
    }

    [Fact]
    public async Task Sem_cabecalho_de_fuso_usa_o_horario_de_brasilia()
    {
        var client = await NovoUsuarioAsync(fuso: null);

        var hoje = await CriarComVencimentoAsync(client, Hoje);
        var ontem = await CriarComVencimentoAsync(client, Ontem);

        Assert.Equal("Pendente", hoje.Status);
        Assert.Equal("Atrasada", ontem.Status);
    }

    [Fact]
    public async Task Fuso_invalido_e_recusado()
    {
        var client = await NovoUsuarioAsync("Marte/Olympus");

        var listar = await client.GetAsync("/despesas");
        var criar = await CriarAsync(client, Corpo());

        Assert.Equal(HttpStatusCode.BadRequest, listar.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, criar.StatusCode);
        Assert.Equal("Fuso horário inválido no cabeçalho X-Fuso-Horario.", await DetalheAsync(listar));
    }

    [Fact]
    public async Task Despesa_que_vence_hoje_passa_a_atrasada_quando_o_dia_vira_sem_ser_alterada()
    {
        var client = await NovoUsuarioAsync();
        var despesa = await CriarComVencimentoAsync(client, Hoje);
        Assert.Equal("Pendente", despesa.Status);

        _factory.Relogio.Agora = _factory.Relogio.Agora.AddHours(3); // 01:30 de 18/12 em São Paulo

        Assert.Equal("Atrasada", (await ObterAsync(client, despesa.Id)).Status);
    }

    // ---- Pagamento ----

    [Fact]
    public async Task Marcar_como_paga_sem_data_registra_hoje_na_data_local_do_usuario()
    {
        var client = await NovoUsuarioAsync();
        var despesa = await CriarComVencimentoAsync(client, Ontem);

        var response = await PagarAsync(client, despesa.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var paga = await ObterAsync(client, despesa.Id);
        Assert.Equal("Paga", paga.Status);
        Assert.Equal(Hoje, paga.DataPagamento); // 17/12 em São Paulo, não 18/12 de UTC
    }

    [Fact]
    public async Task Marcar_como_paga_com_corpo_sem_data_tambem_usa_hoje()
    {
        var client = await NovoUsuarioAsync();
        var despesa = await CriarComVencimentoAsync(client, Hoje);

        var response = await client.PostAsJsonAsync($"/despesas/{despesa.Id}/pagamento", new { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Hoje, (await response.Content.ReadFromJsonAsync<DespesaJson>())!.DataPagamento);
    }

    [Fact]
    public async Task Marcar_como_paga_com_data_passada_registra_a_data_informada()
    {
        var client = await NovoUsuarioAsync();
        var despesa = await CriarComVencimentoAsync(client, Amanha);

        var response = await PagarAsync(client, despesa.Id, "2026-12-01");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var paga = await ObterAsync(client, despesa.Id);
        Assert.Equal("Paga", paga.Status);
        Assert.Equal(new DateOnly(2026, 12, 1), paga.DataPagamento);
    }

    [Fact]
    public async Task Pagamento_com_data_de_hoje_e_aceito_e_com_data_de_amanha_e_recusado()
    {
        var client = await NovoUsuarioAsync();
        var despesa = await CriarComVencimentoAsync(client, Hoje);

        var amanha = await PagarAsync(client, despesa.Id, Iso(Amanha));
        Assert.Equal(HttpStatusCode.BadRequest, amanha.StatusCode);
        Assert.Equal("A data do pagamento não pode ser futura.", await DetalheAsync(amanha));
        Assert.Equal("Pendente", (await ObterAsync(client, despesa.Id)).Status);

        var hoje = await PagarAsync(client, despesa.Id, Iso(Hoje));
        Assert.Equal(HttpStatusCode.OK, hoje.StatusCode);
        Assert.Equal(Hoje, (await ObterAsync(client, despesa.Id)).DataPagamento);
    }

    [Fact]
    public async Task Pagar_despesa_ja_paga_troca_a_data_do_pagamento()
    {
        var client = await NovoUsuarioAsync();
        var despesa = await CriarComVencimentoAsync(client, Hoje);
        await PagarAsync(client, despesa.Id, "2026-12-01");

        var response = await PagarAsync(client, despesa.Id, "2026-12-05");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new DateOnly(2026, 12, 5), (await ObterAsync(client, despesa.Id)).DataPagamento);
    }

    [Fact]
    public async Task Desfazer_pagamento_volta_a_pendente_e_apaga_a_data()
    {
        var client = await NovoUsuarioAsync();
        var despesa = await CriarComVencimentoAsync(client, Amanha);
        await PagarAsync(client, despesa.Id);

        var response = await client.DeleteAsync($"/despesas/{despesa.Id}/pagamento");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var desfeita = await ObterAsync(client, despesa.Id);
        Assert.Equal("Pendente", desfeita.Status);
        Assert.Null(desfeita.DataPagamento);
    }

    [Fact]
    public async Task Desfazer_pagamento_de_despesa_vencida_volta_a_aparecer_atrasada()
    {
        var client = await NovoUsuarioAsync();
        var despesa = await CriarComVencimentoAsync(client, Ontem);
        await PagarAsync(client, despesa.Id);
        Assert.Equal("Paga", (await ObterAsync(client, despesa.Id)).Status);

        await client.DeleteAsync($"/despesas/{despesa.Id}/pagamento");

        Assert.Equal("Atrasada", (await ObterAsync(client, despesa.Id)).Status);
    }

    [Fact]
    public async Task Desfazer_pagamento_de_despesa_pendente_nao_muda_nada()
    {
        var client = await NovoUsuarioAsync();
        var despesa = await CriarComVencimentoAsync(client, Amanha);

        var response = await client.DeleteAsync($"/despesas/{despesa.Id}/pagamento");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(despesa, await ObterAsync(client, despesa.Id));
    }

    // ---- Editar ----

    [Fact]
    public async Task Edita_todos_os_campos_da_despesa()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client);

        var response = await client.PutAsJsonAsync($"/despesas/{criada.Id}",
            Corpo(" Mercado ", Alimentacao, 234.56m, "2026-12-30"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            new DespesaJson(criada.Id, "Mercado", Alimentacao, 234.56m, new DateOnly(2026, 12, 30), "Pendente", null),
            await ObterAsync(client, criada.Id));
    }

    [Fact]
    public async Task Editar_despesa_paga_mantem_o_pagamento()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client);
        await PagarAsync(client, criada.Id, "2026-12-10");

        await client.PutAsJsonAsync($"/despesas/{criada.Id}", Corpo("Aluguel corrigido", valor: 1600m));

        var editada = await ObterAsync(client, criada.Id);
        Assert.Equal("Aluguel corrigido", editada.Descricao);
        Assert.Equal("Paga", editada.Status);
        Assert.Equal(new DateOnly(2026, 12, 10), editada.DataPagamento);
    }

    [Fact]
    public async Task Editar_vencimento_para_ontem_faz_a_despesa_aparecer_atrasada()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarComVencimentoAsync(client, Amanha);

        var response = await client.PutAsJsonAsync($"/despesas/{criada.Id}", Corpo(vencimento: Iso(Ontem)));

        Assert.Equal("Atrasada", (await response.Content.ReadFromJsonAsync<DespesaJson>())!.Status);
    }

    [Fact]
    public async Task Editar_com_valor_invalido_ou_categoria_de_receita_nao_altera_a_despesa()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client);

        var valorInvalido = await client.PutAsJsonAsync($"/despesas/{criada.Id}", Corpo(valor: 10.123m));
        var categoriaReceita = await client.PutAsJsonAsync($"/despesas/{criada.Id}", Corpo(categoriaId: Salario));
        var semVencimento = await client.PutAsJsonAsync($"/despesas/{criada.Id}", Corpo(vencimento: null));

        Assert.Equal(HttpStatusCode.BadRequest, valorInvalido.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, categoriaReceita.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, semVencimento.StatusCode);
        Assert.Equal(criada, await ObterAsync(client, criada.Id));
    }

    // ---- Excluir ----

    [Fact]
    public async Task Exclui_despesa()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client);

        var response = await client.DeleteAsync($"/despesas/{criada.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/despesas/{criada.Id}")).StatusCode);
        Assert.Empty(await ListarAsync(client));
    }

    [Fact]
    public async Task Despesa_inexistente_retorna_404_em_todas_as_operacoes()
    {
        var client = await NovoUsuarioAsync();
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/despesas/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/despesas/{id}", Corpo())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/despesas/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PagarAsync(client, id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/despesas/{id}/pagamento")).StatusCode);
    }

    // ---- Listar e filtrar pelo mês do vencimento ----

    [Fact]
    public async Task Lista_vazia_para_usuario_sem_despesas()
    {
        var client = await NovoUsuarioAsync();

        Assert.Empty(await ListarAsync(client));
    }

    [Fact]
    public async Task Filtro_por_mes_traz_so_as_despesas_que_vencem_no_mes_incluindo_primeiro_e_ultimo_dia()
    {
        var client = await NovoUsuarioAsync();
        var ultimoDeNovembro = await CriarOkAsync(client, Corpo("Nov", vencimento: "2026-11-30"));
        var primeiroDeDezembro = await CriarOkAsync(client, Corpo("Dez 1", vencimento: "2026-12-01"));
        var ultimoDeDezembro = await CriarOkAsync(client, Corpo("Dez 31", vencimento: "2026-12-31"));
        var janeiro = await CriarOkAsync(client, Corpo("Jan", vencimento: "2027-01-01"));

        var dezembro = await ListarAsync(client, "2026-12");
        var todas = await ListarAsync(client);

        Assert.Equal([primeiroDeDezembro.Id, ultimoDeDezembro.Id], dezembro.Select(d => d.Id));
        Assert.Equal([ultimoDeNovembro.Id, primeiroDeDezembro.Id, ultimoDeDezembro.Id, janeiro.Id],
            todas.Select(d => d.Id));
    }

    [Fact]
    public async Task Filtro_de_janeiro_traz_so_a_despesa_de_primeiro_de_janeiro()
    {
        var client = await NovoUsuarioAsync();
        await CriarOkAsync(client, Corpo("Dez 31", vencimento: "2026-12-31"));
        var primeiroDeJaneiro = await CriarOkAsync(client, Corpo("Jan 1", vencimento: "2027-01-01"));
        await CriarOkAsync(client, Corpo("Fev 1", vencimento: "2027-02-01"));

        var janeiro = await ListarAsync(client, "2027-01");

        Assert.Equal([primeiroDeJaneiro.Id], janeiro.Select(d => d.Id));
    }

    [Fact]
    public async Task Filtro_usa_o_vencimento_e_nao_a_data_do_pagamento()
    {
        var client = await NovoUsuarioAsync();
        var venceEmJaneiro = await CriarOkAsync(client, Corpo("Adiantada", vencimento: "2027-01-10"));
        await PagarAsync(client, venceEmJaneiro.Id, "2026-12-15");

        Assert.Empty(await ListarAsync(client, "2026-12"));
        Assert.Equal([venceEmJaneiro.Id], (await ListarAsync(client, "2027-01")).Select(d => d.Id));
    }

    [Fact]
    public async Task Mes_sem_despesas_retorna_lista_vazia()
    {
        var client = await NovoUsuarioAsync();
        await CriarOkAsync(client, Corpo(vencimento: "2026-12-05"));

        Assert.Empty(await ListarAsync(client, "2026-10"));
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("2026-00")]
    [InlineData("dezembro")]
    [InlineData("2026-12-01")]
    public async Task Mes_em_formato_invalido_e_recusado(string mes)
    {
        var client = await NovoUsuarioAsync();

        var response = await client.GetAsync($"/despesas?mes={mes}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Mês inválido. Use o formato AAAA-MM.", await DetalheAsync(response));
    }

    // ---- Isolamento entre usuários ----

    [Fact]
    public async Task Usuario_nao_ve_despesas_de_outro_usuario()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        var daAna = await CriarOkAsync(ana, Corpo("Da Ana"));
        var doBruno = await CriarOkAsync(bruno, Corpo("Do Bruno"));

        Assert.Equal([doBruno.Id], (await ListarAsync(bruno)).Select(d => d.Id));
        Assert.Equal([doBruno.Id], (await ListarAsync(bruno, "2026-12")).Select(d => d.Id));
        Assert.Equal([daAna.Id], (await ListarAsync(ana)).Select(d => d.Id));
    }

    [Fact]
    public async Task Acessar_despesa_de_outro_usuario_pelo_id_retorna_404_e_nao_altera_nada()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        var daAna = await CriarOkAsync(ana);

        var obter = await bruno.GetAsync($"/despesas/{daAna.Id}");
        var editar = await bruno.PutAsJsonAsync($"/despesas/{daAna.Id}", Corpo("Do Bruno"));
        var pagar = await PagarAsync(bruno, daAna.Id);
        var excluir = await bruno.DeleteAsync($"/despesas/{daAna.Id}");

        Assert.Equal(HttpStatusCode.NotFound, obter.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, editar.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, pagar.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, excluir.StatusCode);
        Assert.Equal(daAna, await ObterAsync(ana, daAna.Id));
    }

    [Fact]
    public async Task Desfazer_pagamento_de_despesa_de_outro_usuario_retorna_404()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        var daAna = await CriarOkAsync(ana);
        await PagarAsync(ana, daAna.Id, "2026-12-10");

        var response = await bruno.DeleteAsync($"/despesas/{daAna.Id}/pagamento");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Paga", (await ObterAsync(ana, daAna.Id)).Status);
    }

    // ---- Categoria em uso ----

    [Fact]
    public async Task Categoria_com_despesas_vinculadas_nao_pode_ser_excluida()
    {
        var client = await NovoUsuarioAsync();
        var pets = await CriarCategoriaAsync(client, "Pets", "Despesa");
        await CriarOkAsync(client, Corpo(categoriaId: pets.Id));

        var response = await client.DeleteAsync($"/categorias/{pets.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Esta categoria está em uso e não pode ser excluída.", await DetalheAsync(response));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/categorias/{pets.Id}")).StatusCode);
    }

    [Fact]
    public async Task Categoria_com_despesa_paga_tambem_esta_em_uso()
    {
        var client = await NovoUsuarioAsync();
        var pets = await CriarCategoriaAsync(client, "Pets", "Despesa");
        var despesa = await CriarOkAsync(client, Corpo(categoriaId: pets.Id));
        await PagarAsync(client, despesa.Id);

        var response = await client.DeleteAsync($"/categorias/{pets.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Categoria_volta_a_poder_ser_excluida_quando_suas_despesas_sao_removidas()
    {
        var client = await NovoUsuarioAsync();
        var pets = await CriarCategoriaAsync(client, "Pets", "Despesa");
        var despesa = await CriarOkAsync(client, Corpo(categoriaId: pets.Id));
        await client.DeleteAsync($"/despesas/{despesa.Id}");

        var response = await client.DeleteAsync($"/categorias/{pets.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Categoria_sem_despesas_continua_podendo_ser_excluida()
    {
        var client = await NovoUsuarioAsync();
        var pets = await CriarCategoriaAsync(client, "Pets", "Despesa");
        await CriarOkAsync(client, Corpo(categoriaId: Moradia));

        var response = await client.DeleteAsync($"/categorias/{pets.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // ---- Login obrigatório ----

    [Fact]
    public async Task Endpoints_de_despesa_exigem_login()
    {
        var anonimo = _factory.CreateClient();
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync("/despesas")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync($"/despesas/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CriarAsync(anonimo, Corpo())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.PutAsJsonAsync($"/despesas/{id}", Corpo())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.DeleteAsync($"/despesas/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PagarAsync(anonimo, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.DeleteAsync($"/despesas/{id}/pagamento")).StatusCode);
    }
}
