using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace FinancialControl.Tests;

public class CartoesTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record CartaoJson(Guid Id, string Nome, int DiaFechamento, int DiaVencimento, bool Ativo);

    private Task<HttpClient> NovoUsuarioAsync() => factory.NovoClienteAsync();

    private static async Task<List<CartaoJson>> ListarAsync(HttpClient client, bool somenteAtivos = false) =>
        (await client.GetFromJsonAsync<List<CartaoJson>>(somenteAtivos ? "/cartoes?somenteAtivos=true" : "/cartoes"))!;

    private static Task<HttpResponseMessage> CriarAsync(HttpClient client, object corpo) =>
        client.PostAsJsonAsync("/cartoes", corpo);

    private static Task<HttpResponseMessage> CriarAsync(HttpClient client, string? nome, int? fechamento, int? vencimento) =>
        CriarAsync(client, new { nome, diaFechamento = fechamento, diaVencimento = vencimento });

    private static async Task<CartaoJson> CriarOkAsync(HttpClient client, string nome, int fechamento = 5, int vencimento = 15)
    {
        var response = await CriarAsync(client, nome, fechamento, vencimento);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CartaoJson>())!;
    }

    private static Task<HttpResponseMessage> EditarAsync(HttpClient client, Guid id, string? nome, int? fechamento, int? vencimento) =>
        client.PutAsJsonAsync($"/cartoes/{id}", new { nome, diaFechamento = fechamento, diaVencimento = vencimento });

    private static Task<HttpResponseMessage> InativarAsync(HttpClient client, Guid id) =>
        client.PostAsync($"/cartoes/{id}/inativar", null);

    private static Task<HttpResponseMessage> ReativarAsync(HttpClient client, Guid id) =>
        client.PostAsync($"/cartoes/{id}/reativar", null);

    private static async Task<string?> DetalheAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    // ---- Acesso ----

    [Fact]
    public async Task Sem_login_os_endpoints_de_cartao_retornam_401()
    {
        var client = factory.CreateClient();
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/cartoes")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"/cartoes/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CriarAsync(client, "Nubank", 5, 15)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await EditarAsync(client, id, "Nubank", 5, 15)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await InativarAsync(client, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ReativarAsync(client, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.DeleteAsync($"/cartoes/{id}")).StatusCode);
    }

    // ---- Listar e criar ----

    [Fact]
    public async Task Usuario_novo_nao_tem_cartoes()
    {
        var client = await NovoUsuarioAsync();

        Assert.Empty(await ListarAsync(client));
    }

    [Fact]
    public async Task Cria_cartao_ativo_com_nome_aparado()
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, "  Nubank  ", 3, 10);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var criado = (await response.Content.ReadFromJsonAsync<CartaoJson>())!;
        Assert.Equal($"/cartoes/{criado.Id}", response.Headers.Location?.ToString());
        Assert.Equal(new CartaoJson(criado.Id, "Nubank", 3, 10, true), criado);
        Assert.Equal(criado, await client.GetFromJsonAsync<CartaoJson>($"/cartoes/{criado.Id}"));
        Assert.Equal([criado], await ListarAsync(client));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(31, 31)]
    [InlineData(31, 1)]
    [InlineData(1, 31)]
    public async Task Dias_nos_limites_de_1_e_31_sao_aceitos(int fechamento, int vencimento)
    {
        var client = await NovoUsuarioAsync();

        var criado = await CriarOkAsync(client, "Limite", fechamento, vencimento);

        Assert.Equal(fechamento, criado.DiaFechamento);
        Assert.Equal(vencimento, criado.DiaVencimento);
    }

    [Fact]
    public async Task Lista_traz_ativos_primeiro_em_ordem_alfabetica_e_depois_os_inativos()
    {
        var client = await NovoUsuarioAsync();
        var inter = await CriarOkAsync(client, "Inter");
        await CriarOkAsync(client, "Nubank");
        await CriarOkAsync(client, "C6");
        await InativarAsync(client, inter.Id);

        var nomes = (await ListarAsync(client)).Select(c => (c.Nome, c.Ativo));

        Assert.Equal([("C6", true), ("Nubank", true), ("Inter", false)], nomes);
    }

    // ---- Campos obrigatórios e limites ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Nome_vazio_e_recusado(string? nome)
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, nome, 5, 15);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Informe o nome do cartão.", await DetalheAsync(response));
        Assert.Empty(await ListarAsync(client));
    }

    [Fact]
    public async Task Nome_com_100_caracteres_e_aceito_e_com_101_e_recusado()
    {
        var client = await NovoUsuarioAsync();

        var cem = await CriarAsync(client, new string('a', 100), 5, 15);
        var centoEUm = await CriarAsync(client, new string('b', 101), 5, 15);

        Assert.Equal(HttpStatusCode.Created, cem.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, centoEUm.StatusCode);
        Assert.Equal("O nome do cartão tem no máximo 100 caracteres.", await DetalheAsync(centoEUm));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(32)]
    [InlineData(-1)]
    public async Task Dia_de_fechamento_ausente_ou_fora_de_1_a_31_e_recusado(int? dia)
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, "Nubank", dia, 15);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Informe o dia de fechamento, de 1 a 31.", await DetalheAsync(response));
        Assert.Empty(await ListarAsync(client));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(32)]
    [InlineData(-1)]
    public async Task Dia_de_vencimento_ausente_ou_fora_de_1_a_31_e_recusado(int? dia)
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, "Nubank", 5, dia);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Informe o dia de vencimento, de 1 a 31.", await DetalheAsync(response));
        Assert.Empty(await ListarAsync(client));
    }

    [Fact]
    public async Task Corpo_sem_nenhum_campo_e_recusado()
    {
        var client = await NovoUsuarioAsync();

        var response = await CriarAsync(client, new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await ListarAsync(client));
    }

    // ---- Nome repetido ----

    [Theory]
    [InlineData("Nubank", "Nubank")]
    [InlineData("Nubank", "nubank")]
    [InlineData("Nubank", "  NUBANK  ")]
    public async Task Nome_repetido_entre_cartoes_do_usuario_e_recusado(string original, string repetido)
    {
        var client = await NovoUsuarioAsync();
        await CriarOkAsync(client, original);

        var response = await CriarAsync(client, repetido, 1, 10);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Já existe um cartão com esse nome.", await DetalheAsync(response));
        Assert.Single(await ListarAsync(client));
    }

    [Fact]
    public async Task Nome_de_cartao_inativo_tambem_conta_como_repetido()
    {
        var client = await NovoUsuarioAsync();
        var nubank = await CriarOkAsync(client, "Nubank");
        await InativarAsync(client, nubank.Id);

        var response = await CriarAsync(client, "nubank", 1, 10);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Usuarios_diferentes_podem_ter_cartoes_com_o_mesmo_nome()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        await CriarOkAsync(ana, "Nubank");

        var response = await CriarAsync(bruno, "Nubank", 5, 15);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    // ---- Editar ----

    [Fact]
    public async Task Edita_nome_e_dias_do_cartao()
    {
        var client = await NovoUsuarioAsync();
        var criado = await CriarOkAsync(client, "Nubank", 5, 15);

        var response = await EditarAsync(client, criado.Id, " Nubank Ultravioleta ", 31, 8);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var esperado = new CartaoJson(criado.Id, "Nubank Ultravioleta", 31, 8, true);
        Assert.Equal(esperado, await response.Content.ReadFromJsonAsync<CartaoJson>());
        Assert.Equal(esperado, await client.GetFromJsonAsync<CartaoJson>($"/cartoes/{criado.Id}"));
    }

    [Fact]
    public async Task Editar_mantendo_o_proprio_nome_ou_mudando_so_maiusculas_e_permitido()
    {
        var client = await NovoUsuarioAsync();
        var criado = await CriarOkAsync(client, "nubank");

        var mesmoNome = await EditarAsync(client, criado.Id, "nubank", 6, 16);
        var maiusculas = await EditarAsync(client, criado.Id, "Nubank", 6, 16);

        Assert.Equal(HttpStatusCode.OK, mesmoNome.StatusCode);
        Assert.Equal(HttpStatusCode.OK, maiusculas.StatusCode);
        Assert.Equal("Nubank", (await client.GetFromJsonAsync<CartaoJson>($"/cartoes/{criado.Id}"))!.Nome);
    }

    [Fact]
    public async Task Editar_para_nome_de_outro_cartao_e_recusado()
    {
        var client = await NovoUsuarioAsync();
        await CriarOkAsync(client, "Nubank");
        var inter = await CriarOkAsync(client, "Inter");

        var response = await EditarAsync(client, inter.Id, " NUBANK ", 5, 15);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Já existe um cartão com esse nome.", await DetalheAsync(response));
        Assert.Equal("Inter", (await client.GetFromJsonAsync<CartaoJson>($"/cartoes/{inter.Id}"))!.Nome);
    }

    [Theory]
    [InlineData("", 5, 15, "Informe o nome do cartão.")]
    [InlineData("Nubank", 0, 15, "Informe o dia de fechamento, de 1 a 31.")]
    [InlineData("Nubank", 32, 15, "Informe o dia de fechamento, de 1 a 31.")]
    [InlineData("Nubank", 5, 0, "Informe o dia de vencimento, de 1 a 31.")]
    [InlineData("Nubank", 5, 32, "Informe o dia de vencimento, de 1 a 31.")]
    public async Task Editar_com_campo_invalido_e_recusado_e_nao_altera_nada(string nome, int fechamento, int vencimento,
        string mensagem)
    {
        var client = await NovoUsuarioAsync();
        var criado = await CriarOkAsync(client, "Inter", 5, 15);

        var response = await EditarAsync(client, criado.Id, nome, fechamento, vencimento);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(mensagem, await DetalheAsync(response));
        Assert.Equal(criado, await client.GetFromJsonAsync<CartaoJson>($"/cartoes/{criado.Id}"));
    }

    [Fact]
    public async Task Editar_cartao_inativo_mantem_ele_inativo()
    {
        var client = await NovoUsuarioAsync();
        var criado = await CriarOkAsync(client, "Inter");
        await InativarAsync(client, criado.Id);

        var response = await EditarAsync(client, criado.Id, "Inter Black", 10, 20);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new CartaoJson(criado.Id, "Inter Black", 10, 20, false),
            await client.GetFromJsonAsync<CartaoJson>($"/cartoes/{criado.Id}"));
    }

    // ---- Inativar e reativar ----

    [Fact]
    public async Task Cartao_inativo_continua_na_lista_marcado_como_inativo()
    {
        var client = await NovoUsuarioAsync();
        var criado = await CriarOkAsync(client, "Nubank");

        var response = await InativarAsync(client, criado.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await response.Content.ReadFromJsonAsync<CartaoJson>())!.Ativo);
        Assert.Equal([criado with { Ativo = false }], await ListarAsync(client));
    }

    [Fact]
    public async Task Cartao_inativo_nao_aparece_na_lista_para_novas_compras()
    {
        var client = await NovoUsuarioAsync();
        var nubank = await CriarOkAsync(client, "Nubank");
        var inter = await CriarOkAsync(client, "Inter");

        await InativarAsync(client, nubank.Id);

        Assert.Equal([inter], await ListarAsync(client, somenteAtivos: true));
    }

    [Fact]
    public async Task Cartao_reativado_volta_para_novas_compras()
    {
        var client = await NovoUsuarioAsync();
        var criado = await CriarOkAsync(client, "Nubank");
        await InativarAsync(client, criado.Id);

        var response = await ReativarAsync(client, criado.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([criado], await ListarAsync(client, somenteAtivos: true));
    }

    [Fact]
    public async Task Inativar_duas_vezes_ou_reativar_cartao_ativo_nao_muda_nada()
    {
        var client = await NovoUsuarioAsync();
        var criado = await CriarOkAsync(client, "Nubank");

        var reativarAtivo = await ReativarAsync(client, criado.Id);
        await InativarAsync(client, criado.Id);
        var inativarDeNovo = await InativarAsync(client, criado.Id);

        Assert.Equal(HttpStatusCode.OK, reativarAtivo.StatusCode);
        Assert.Equal(HttpStatusCode.OK, inativarDeNovo.StatusCode);
        Assert.Equal([criado with { Ativo = false }], await ListarAsync(client));
    }

    // ---- Excluir ----

    [Fact]
    public async Task Exclui_cartao_sem_compras()
    {
        var client = await NovoUsuarioAsync();
        var criado = await CriarOkAsync(client, "Nubank");

        var response = await client.DeleteAsync($"/cartoes/{criado.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/cartoes/{criado.Id}")).StatusCode);
        Assert.Empty(await ListarAsync(client));
    }

    [Fact]
    public async Task Nome_de_cartao_excluido_pode_ser_usado_de_novo()
    {
        var client = await NovoUsuarioAsync();
        var criado = await CriarOkAsync(client, "Nubank");
        await client.DeleteAsync($"/cartoes/{criado.Id}");

        var response = await CriarAsync(client, "Nubank", 5, 15);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Cartao_inexistente_retorna_404_em_todas_as_operacoes()
    {
        var client = await NovoUsuarioAsync();
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/cartoes/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await EditarAsync(client, id, "Nubank", 5, 15)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await InativarAsync(client, id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ReativarAsync(client, id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/cartoes/{id}")).StatusCode);
    }

    // ---- Isolamento entre usuários ----

    [Fact]
    public async Task Usuario_nao_ve_cartoes_de_outro_usuario()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        var cartaoDaAna = await CriarOkAsync(ana, "Nubank");
        var cartaoDoBruno = await CriarOkAsync(bruno, "Inter");

        Assert.Equal([cartaoDaAna], await ListarAsync(ana));
        Assert.Equal([cartaoDoBruno], await ListarAsync(bruno));
        Assert.Equal([cartaoDoBruno], await ListarAsync(bruno, somenteAtivos: true));
    }

    [Fact]
    public async Task Acessar_cartao_de_outro_usuario_pelo_id_retorna_404_e_nao_altera_nada()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        var cartaoDaAna = await CriarOkAsync(ana, "Nubank", 5, 15);

        var obter = await bruno.GetAsync($"/cartoes/{cartaoDaAna.Id}");
        var editar = await EditarAsync(bruno, cartaoDaAna.Id, "Roubado", 1, 1);
        var inativar = await InativarAsync(bruno, cartaoDaAna.Id);
        var excluir = await bruno.DeleteAsync($"/cartoes/{cartaoDaAna.Id}");

        Assert.Equal(HttpStatusCode.NotFound, obter.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, editar.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, inativar.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, excluir.StatusCode);
        Assert.Equal("Cartão não encontrado.", await DetalheAsync(obter));
        Assert.Equal(cartaoDaAna, await ana.GetFromJsonAsync<CartaoJson>($"/cartoes/{cartaoDaAna.Id}"));
    }

    [Fact]
    public async Task Reativar_cartao_de_outro_usuario_retorna_404_e_ele_continua_inativo()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        var cartaoDaAna = await CriarOkAsync(ana, "Nubank");
        await InativarAsync(ana, cartaoDaAna.Id);

        var response = await ReativarAsync(bruno, cartaoDaAna.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False((await ana.GetFromJsonAsync<CartaoJson>($"/cartoes/{cartaoDaAna.Id}"))!.Ativo);
    }

    [Fact]
    public async Task Nome_de_cartao_de_outro_usuario_nao_bloqueia_a_edicao()
    {
        var ana = await NovoUsuarioAsync();
        var bruno = await NovoUsuarioAsync();
        await CriarOkAsync(ana, "Nubank");
        var cartaoDoBruno = await CriarOkAsync(bruno, "Inter");

        var response = await EditarAsync(bruno, cartaoDoBruno.Id, "Nubank", 5, 15);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
