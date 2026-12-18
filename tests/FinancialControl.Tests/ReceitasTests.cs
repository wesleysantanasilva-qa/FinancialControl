using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace FinancialControl.Tests;

public class ReceitasTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Senha = "Senha@123";

    // IDs fixos das categorias padrão (CategoriasPadrao.cs).
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid OutrasReceitas = new("0b6f4b3e-0001-4c3a-9a10-000000000002");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");

    private record ReceitaJson(Guid Id, string Descricao, Guid CategoriaId, decimal Valor, DateOnly Data, string Status);

    private record CategoriaJson(Guid Id, string Nome, string Tipo, bool Padrao);

    private async Task<HttpClient> NovoUsuarioAsync()
    {
        var client = factory.CreateClient();
        var email = $"{Guid.NewGuid():N}@exemplo.com";
        (await client.PostAsJsonAsync("/auth/register", new { email, password = Senha })).EnsureSuccessStatusCode();
        var login = await (await client.PostAsJsonAsync("/auth/login", new { email, password = Senha }))
            .Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        return client;
    }

    private static object Corpo(string? descricao = "Salário de dezembro", Guid? categoriaId = null,
        decimal? valor = 5000m, string? data = "2026-12-05", string? status = null) =>
        new { descricao, categoriaId = categoriaId ?? Salario, valor, data, status };

    private static Task<HttpResponseMessage> CriarAsync(HttpClient client, object corpo) =>
        client.PostAsJsonAsync("/receitas", corpo);

    private static async Task<ReceitaJson> CriarOkAsync(HttpClient client, object? corpo = null)
    {
        var response = await CriarAsync(client, corpo ?? Corpo());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ReceitaJson>())!;
    }

    private static async Task<List<ReceitaJson>> ListarAsync(HttpClient client, string? mes = null) =>
        (await client.GetFromJsonAsync<List<ReceitaJson>>(mes is null ? "/receitas" : $"/receitas?mes={mes}"))!;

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
    public async Task Cria_receita_com_todos_os_campos()
    {
        var client = await NovoUsuarioAsync();

        var criada = await CriarOkAsync(client, Corpo("  Salário de dezembro  ", Salario, 5000.5m, "2026-12-05"));

        Assert.Equal("Salário de dezembro", criada.Descricao);
        Assert.Equal(Salario, criada.CategoriaId);
        Assert.Equal(5000.50m, criada.Valor);
        Assert.Equal(new DateOnly(2026, 12, 5), criada.Data);
        Assert.Equal(criada, await client.GetFromJsonAsync<ReceitaJson>($"/receitas/{criada.Id}"));
    }

    [Fact]
    public async Task Receita_nasce_como_prevista_quando_status_nao_e_informado()
    {
        var client = await NovoUsuarioAsync();

        var criada = await CriarOkAsync(client, Corpo(status: null));

        Assert.Equal("Prevista", criada.Status);
    }

    [Theory]
    [InlineData("Recebida", "Recebida")]
    [InlineData("recebida", "Recebida")]
    [InlineData("Prevista", "Prevista")]
    public async Task Receita_nasce_com_o_status_informado(string status, string esperado)
    {
        var client = await NovoUsuarioAsync();

        var criada = await CriarOkAsync(client, Corpo(status: status));

        Assert.Equal(esperado, criada.Status);
    }

    [Theory]
    [InlineData("Paga")]
    [InlineData("1")]
    [InlineData("")]
    public async Task Status_invalido_e_recusado(string status)
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, Corpo(status: status));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Status inválido: use Prevista ou Recebida.", await DetalheAsync(response));
        Assert.Empty(await ListarAsync(client));
    }

    [Fact]
    public async Task Categoria_de_receita_do_proprio_usuario_e_aceita()
    {
        var client = await NovoUsuarioAsync();
        var freelas = await CriarCategoriaAsync(client, "Freelas", "Receita");

        var criada = await CriarOkAsync(client, Corpo(categoriaId: freelas.Id));

        Assert.Equal(freelas.Id, criada.CategoriaId);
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
        Assert.Equal("Informe a descrição da receita.", await DetalheAsync(response));
    }

    [Fact]
    public async Task Descricao_longa_demais_e_recusada()
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, Corpo(descricao: new string('a', 201)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Descricao_com_200_caracteres_e_aceita()
    {
        var client = await NovoUsuarioAsync();

        await CriarOkAsync(client, Corpo(descricao: new string('a', 200)));
    }

    [Fact]
    public async Task Categoria_ausente_e_recusada()
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client,
            new { descricao = "Salário", categoriaId = (Guid?)null, valor = 10m, data = "2026-12-05" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Informe a categoria da receita.", await DetalheAsync(response));
    }

    [Fact]
    public async Task Valor_ausente_e_recusado()
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, Corpo(valor: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Informe o valor da receita.", await DetalheAsync(response));
    }

    [Fact]
    public async Task Data_ausente_e_recusada()
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, Corpo(data: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Informe a data da receita.", await DetalheAsync(response));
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

        var response = await CriarAsync(client, Corpo(valor: decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture)));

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

        var response = await CriarAsync(client, Corpo(valor: decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture)));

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
    public async Task Valor_maximo_e_aceito_e_acima_dele_e_recusado()
    {
        var client = await NovoUsuarioAsync();

        var maximo = await CriarOkAsync(client, Corpo(valor: 999_999_999_999.99m));
        var acima = await CriarAsync(client, Corpo(valor: 1_000_000_000_000m));

        Assert.Equal(999_999_999_999.99m, maximo.Valor);
        Assert.Equal(HttpStatusCode.BadRequest, acima.StatusCode);
    }

    // ---- Categoria ----

    [Fact]
    public async Task Categoria_de_despesa_e_recusada()
    {
        var client = await NovoUsuarioAsync();
        var propriaDeDespesa = await CriarCategoriaAsync(client, "Pets", "Despesa");

        var padrao = await CriarAsync(client, Corpo(categoriaId: Moradia));
        var propria = await CriarAsync(client, Corpo(categoriaId: propriaDeDespesa.Id));

        Assert.Equal(HttpStatusCode.BadRequest, padrao.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, propria.StatusCode);
        Assert.Equal("Categoria inválida: escolha uma categoria de receita.", await DetalheAsync(padrao));
        Assert.Empty(await ListarAsync(client));
    }

    [Fact]
    public async Task Categoria_de_receita_de_outro_usuario_e_recusada()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        var daAna = await CriarCategoriaAsync(ana, "Freelas", "Receita");

        var response = await CriarAsync(bruno, Corpo(categoriaId: daAna.Id));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Categoria inválida: escolha uma categoria de receita.", await DetalheAsync(response));
        Assert.Empty(await ListarAsync(bruno));
    }

    [Fact]
    public async Task Categoria_inexistente_e_recusada()
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, Corpo(categoriaId: Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Editar ----

    [Fact]
    public async Task Edita_todos_os_campos_da_receita()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client);

        var response = await client.PutAsJsonAsync($"/receitas/{criada.Id}",
            Corpo(" Bônus ", OutrasReceitas, 1234.56m, "2026-11-30", "Recebida"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var editada = await client.GetFromJsonAsync<ReceitaJson>($"/receitas/{criada.Id}");
        Assert.Equal(new ReceitaJson(criada.Id, "Bônus", OutrasReceitas, 1234.56m, new DateOnly(2026, 11, 30), "Recebida"),
            editada);
    }

    [Fact]
    public async Task Editar_sem_status_mantem_o_status_atual()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client, Corpo(status: "Recebida"));

        var response = await client.PutAsJsonAsync($"/receitas/{criada.Id}", Corpo(descricao: "Outra", status: null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Recebida", (await response.Content.ReadFromJsonAsync<ReceitaJson>())!.Status);
    }

    [Fact]
    public async Task Editar_com_valor_invalido_ou_categoria_de_despesa_nao_altera_a_receita()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client);

        var valorInvalido = await client.PutAsJsonAsync($"/receitas/{criada.Id}", Corpo(valor: -1m));
        var categoriaDespesa = await client.PutAsJsonAsync($"/receitas/{criada.Id}", Corpo(categoriaId: Moradia));

        Assert.Equal(HttpStatusCode.BadRequest, valorInvalido.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, categoriaDespesa.StatusCode);
        Assert.Equal(criada, await client.GetFromJsonAsync<ReceitaJson>($"/receitas/{criada.Id}"));
    }

    // ---- Excluir ----

    [Fact]
    public async Task Exclui_receita()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client);

        var response = await client.DeleteAsync($"/receitas/{criada.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/receitas/{criada.Id}")).StatusCode);
        Assert.Empty(await ListarAsync(client));
    }

    [Fact]
    public async Task Receita_inexistente_retorna_404()
    {
        var client = await NovoUsuarioAsync();
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/receitas/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/receitas/{id}", Corpo())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/receitas/{id}")).StatusCode);
    }

    // ---- Listar e filtrar por mês ----

    [Fact]
    public async Task Lista_vazia_para_usuario_sem_receitas()
    {
        var client = await NovoUsuarioAsync();

        Assert.Empty(await ListarAsync(client));
    }

    [Fact]
    public async Task Filtro_por_mes_traz_so_as_receitas_do_mes_incluindo_primeiro_e_ultimo_dia()
    {
        var client = await NovoUsuarioAsync();
        var ultimoDeNovembro = await CriarOkAsync(client, Corpo("Nov", data: "2026-11-30"));
        var primeiroDeDezembro = await CriarOkAsync(client, Corpo("Dez 1", data: "2026-12-01"));
        var ultimoDeDezembro = await CriarOkAsync(client, Corpo("Dez 31", data: "2026-12-31"));
        var janeiro = await CriarOkAsync(client, Corpo("Jan", data: "2027-01-01"));

        var dezembro = await ListarAsync(client, "2026-12");
        var todas = await ListarAsync(client);

        Assert.Equal([primeiroDeDezembro.Id, ultimoDeDezembro.Id], dezembro.Select(r => r.Id));
        Assert.Equal([ultimoDeNovembro.Id, primeiroDeDezembro.Id, ultimoDeDezembro.Id, janeiro.Id],
            todas.Select(r => r.Id));
    }

    [Fact]
    public async Task Filtro_de_janeiro_traz_so_a_receita_de_primeiro_de_janeiro()
    {
        var client = await NovoUsuarioAsync();
        await CriarOkAsync(client, Corpo("Dez 31", data: "2026-12-31"));
        var primeiroDeJaneiro = await CriarOkAsync(client, Corpo("Jan 1", data: "2027-01-01"));
        await CriarOkAsync(client, Corpo("Fev 1", data: "2027-02-01"));

        var janeiro = await ListarAsync(client, "2027-01");

        Assert.Equal([primeiroDeJaneiro.Id], janeiro.Select(r => r.Id));
    }

    [Fact]
    public async Task Mes_sem_receitas_retorna_lista_vazia()
    {
        var client = await NovoUsuarioAsync();
        await CriarOkAsync(client, Corpo(data: "2026-12-05"));

        Assert.Empty(await ListarAsync(client, "2026-10"));
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("dezembro")]
    [InlineData("2026-12-01")]
    public async Task Mes_em_formato_invalido_e_recusado(string mes)
    {
        var client = await NovoUsuarioAsync();

        var response = await client.GetAsync($"/receitas?mes={mes}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Mês inválido. Use o formato AAAA-MM.", await DetalheAsync(response));
    }

    // ---- Isolamento entre usuários ----

    [Fact]
    public async Task Usuario_nao_ve_receitas_de_outro_usuario()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        await CriarOkAsync(ana);
        var doBruno = await CriarOkAsync(bruno, Corpo("Do Bruno"));

        Assert.Equal([doBruno.Id], (await ListarAsync(bruno)).Select(r => r.Id));
        Assert.Equal([doBruno.Id], (await ListarAsync(bruno, "2026-12")).Select(r => r.Id));
    }

    [Fact]
    public async Task Acessar_receita_de_outro_usuario_pelo_id_retorna_404()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        var daAna = await CriarOkAsync(ana);

        var obter = await bruno.GetAsync($"/receitas/{daAna.Id}");
        var editar = await bruno.PutAsJsonAsync($"/receitas/{daAna.Id}", Corpo("Do Bruno"));
        var excluir = await bruno.DeleteAsync($"/receitas/{daAna.Id}");

        Assert.Equal(HttpStatusCode.NotFound, obter.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, editar.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, excluir.StatusCode);
        Assert.Equal(daAna, await ana.GetFromJsonAsync<ReceitaJson>($"/receitas/{daAna.Id}"));
    }

    // ---- Categoria em uso ----

    [Fact]
    public async Task Categoria_com_receitas_vinculadas_nao_pode_ser_excluida()
    {
        var client = await NovoUsuarioAsync();
        var freelas = await CriarCategoriaAsync(client, "Freelas", "Receita");
        await CriarOkAsync(client, Corpo(categoriaId: freelas.Id));

        var response = await client.DeleteAsync($"/categorias/{freelas.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Esta categoria está em uso e não pode ser excluída.", await DetalheAsync(response));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/categorias/{freelas.Id}")).StatusCode);
    }

    [Fact]
    public async Task Categoria_volta_a_poder_ser_excluida_quando_suas_receitas_sao_removidas()
    {
        var client = await NovoUsuarioAsync();
        var freelas = await CriarCategoriaAsync(client, "Freelas", "Receita");
        var receita = await CriarOkAsync(client, Corpo(categoriaId: freelas.Id));
        await client.DeleteAsync($"/receitas/{receita.Id}");

        var response = await client.DeleteAsync($"/categorias/{freelas.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Categoria_sem_receitas_continua_podendo_ser_excluida()
    {
        var client = await NovoUsuarioAsync();
        var freelas = await CriarCategoriaAsync(client, "Freelas", "Receita");
        await CriarOkAsync(client, Corpo(categoriaId: Salario));

        var response = await client.DeleteAsync($"/categorias/{freelas.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // ---- Login obrigatório ----

    [Fact]
    public async Task Endpoints_de_receita_exigem_login()
    {
        var anonimo = factory.CreateClient();
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync("/receitas")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync($"/receitas/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CriarAsync(anonimo, Corpo())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.PutAsJsonAsync($"/receitas/{id}", Corpo())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.DeleteAsync($"/receitas/{id}")).StatusCode);
    }
}
