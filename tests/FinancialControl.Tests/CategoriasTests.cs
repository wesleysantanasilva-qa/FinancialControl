using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace FinancialControl.Tests;

public class CategoriasTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Senha = "Senha@123";

    private static readonly string[] Receitas = ["Salário", "Outras receitas"];
    private static readonly string[] Despesas = ["Moradia", "Alimentação", "Transporte", "Saúde", "Lazer", "Educação"];

    private record CategoriaJson(Guid Id, string Nome, string Tipo, bool Padrao);

    /// <summary>Cria um usuário novo e devolve um cliente autenticado como ele.</summary>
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

    private static async Task<List<CategoriaJson>> ListarAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<CategoriaJson>>("/categorias"))!;

    private static Task<HttpResponseMessage> CriarAsync(HttpClient client, string? nome, string tipo) =>
        client.PostAsJsonAsync("/categorias", new { nome, tipo });

    private static async Task<CategoriaJson> CriarOkAsync(HttpClient client, string nome, string tipo = "Despesa")
    {
        var response = await CriarAsync(client, nome, tipo);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CategoriaJson>())!;
    }

    private static Task<HttpResponseMessage> RenomearAsync(HttpClient client, Guid id, string? nome) =>
        client.PutAsJsonAsync($"/categorias/{id}", new { nome });

    private static async Task<string?> DetalheAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    // ---- Categorias padrão ----

    [Fact]
    public async Task Usuario_novo_ve_as_categorias_padrao()
    {
        var client = await NovoUsuarioAsync();

        var categorias = await ListarAsync(client);

        Assert.All(categorias, c => Assert.True(c.Padrao));
        Assert.Equal(Receitas.Order(), categorias.Where(c => c.Tipo == "Receita").Select(c => c.Nome).Order());
        Assert.Equal(Despesas.Order(), categorias.Where(c => c.Tipo == "Despesa").Select(c => c.Nome).Order());
    }

    [Fact]
    public async Task Categoria_padrao_nao_pode_ser_renomeada_nem_excluida()
    {
        var client = await NovoUsuarioAsync();
        var lazer = (await ListarAsync(client)).Single(c => c.Nome == "Lazer");

        var renomear = await RenomearAsync(client, lazer.Id, "Diversão");
        var excluir = await client.DeleteAsync($"/categorias/{lazer.Id}");

        Assert.Equal(HttpStatusCode.Forbidden, renomear.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, excluir.StatusCode);
        Assert.Contains((await ListarAsync(client)), c => c.Id == lazer.Id && c.Nome == "Lazer");
    }

    // ---- Criar, renomear e excluir ----

    [Fact]
    public async Task Cria_categoria_propria()
    {
        var client = await NovoUsuarioAsync();

        var criada = await CriarOkAsync(client, "  Pets  ");

        Assert.Equal("Pets", criada.Nome);
        Assert.Equal("Despesa", criada.Tipo);
        Assert.False(criada.Padrao);
        Assert.Contains(await ListarAsync(client), c => c.Id == criada.Id);
        Assert.Equal(criada, await client.GetFromJsonAsync<CategoriaJson>($"/categorias/{criada.Id}"));
    }

    [Fact]
    public async Task Renomeia_categoria_propria()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client, "Freelas", "Receita");

        var response = await RenomearAsync(client, criada.Id, " Freelances ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(await ListarAsync(client), c => c.Id == criada.Id && c.Nome == "Freelances");
    }

    [Fact]
    public async Task Renomear_mudando_so_maiusculas_da_propria_categoria_e_permitido()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client, "pets");

        var response = await RenomearAsync(client, criada.Id, "Pets");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Exclui_categoria_propria()
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client, "Pets");

        var response = await client.DeleteAsync($"/categorias/{criada.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/categorias/{criada.Id}")).StatusCode);
        Assert.DoesNotContain(await ListarAsync(client), c => c.Id == criada.Id);
    }

    // ---- Nome repetido ----

    [Theory]
    [InlineData("Pets", "pets")]
    [InlineData("Pets", "  PETS  ")]
    [InlineData("Pets", "Pets")]
    public async Task Nome_repetido_no_mesmo_tipo_e_recusado(string original, string repetido)
    {
        var client = await NovoUsuarioAsync();
        await CriarOkAsync(client, original);

        var response = await CriarAsync(client, repetido, "Despesa");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Já existe uma categoria de despesa com esse nome.", await DetalheAsync(response));
        Assert.Single(await ListarAsync(client), c => c.Nome.Equals("pets", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(" alimentação ", "Despesa")]
    [InlineData("SALÁRIO", "Receita")]
    public async Task Nome_igual_ao_de_uma_categoria_padrao_do_mesmo_tipo_e_recusado(string nome, string tipo)
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, nome, tipo);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Mesmo_nome_em_tipo_diferente_e_permitido()
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, "Alimentação", "Receita");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Renomear_para_nome_repetido_no_mesmo_tipo_e_recusado()
    {
        var client = await NovoUsuarioAsync();
        await CriarOkAsync(client, "Pets");
        var outra = await CriarOkAsync(client, "Academia");

        var repetidaPropria = await RenomearAsync(client, outra.Id, " pets ");
        var repetidaPadrao = await RenomearAsync(client, outra.Id, "LAZER");

        Assert.Equal(HttpStatusCode.Conflict, repetidaPropria.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, repetidaPadrao.StatusCode);
        Assert.Equal("Já existe uma categoria de despesa com esse nome.", await DetalheAsync(repetidaPadrao));
        Assert.Contains(await ListarAsync(client), c => c.Id == outra.Id && c.Nome == "Academia");
    }

    // ---- Nome vazio ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task Nome_vazio_e_recusado_ao_criar(string? nome)
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, nome, "Despesa");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Informe o nome da categoria.", await DetalheAsync(response));
        Assert.All(await ListarAsync(client), c => Assert.True(c.Padrao));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Nome_vazio_e_recusado_ao_renomear(string nome)
    {
        var client = await NovoUsuarioAsync();
        var criada = await CriarOkAsync(client, "Pets");

        var response = await RenomearAsync(client, criada.Id, nome);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(await ListarAsync(client), c => c.Id == criada.Id && c.Nome == "Pets");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Investimento")]
    public async Task Tipo_ausente_ou_invalido_e_recusado(string? tipo)
    {
        var client = await NovoUsuarioAsync();

        var response = await client.PostAsJsonAsync("/categorias", new { nome = "Pets", tipo });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Isolamento entre usuários ----

    [Fact]
    public async Task Usuario_nao_ve_categorias_de_outro_usuario()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        var daAna = await CriarOkAsync(ana, "Pets");

        var doBruno = await ListarAsync(bruno);

        Assert.DoesNotContain(doBruno, c => c.Id == daAna.Id);
        Assert.All(doBruno, c => Assert.True(c.Padrao));
    }

    [Fact]
    public async Task Acessar_categoria_de_outro_usuario_pelo_id_retorna_404()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        var daAna = await CriarOkAsync(ana, "Pets");

        var obter = await bruno.GetAsync($"/categorias/{daAna.Id}");
        var renomear = await RenomearAsync(bruno, daAna.Id, "Do Bruno");
        var excluir = await bruno.DeleteAsync($"/categorias/{daAna.Id}");

        Assert.Equal(HttpStatusCode.NotFound, obter.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, renomear.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, excluir.StatusCode);
        Assert.Contains(await ListarAsync(ana), c => c.Id == daAna.Id && c.Nome == "Pets");
    }

    [Fact]
    public async Task Usuarios_diferentes_podem_ter_categorias_com_o_mesmo_nome()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        await CriarOkAsync(ana, "Pets");

        var response = await CriarAsync(bruno, "Pets", "Despesa");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Categoria_inexistente_retorna_404()
    {
        var client = await NovoUsuarioAsync();

        var response = await client.GetAsync($"/categorias/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- Login obrigatório ----

    [Fact]
    public async Task Endpoints_de_categoria_exigem_login()
    {
        var anonimo = factory.CreateClient();
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync("/categorias")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync($"/categorias/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CriarAsync(anonimo, "Pets", "Despesa")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RenomearAsync(anonimo, id, "X")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.DeleteAsync($"/categorias/{id}")).StatusCode);
    }
}
