using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FinancialControl.Web;

namespace FinancialControl.Tests;

/// <summary>
/// /compras. Relógio fixo: hoje é 17/12/2026 em São Paulo (18/12/2026 01:30 UTC).
/// Os vencimentos esperados foram calculados à mão e ficam escritos nos testes.
/// </summary>
public class ComprasTests : IClassFixture<ApiComRelogioFixo>
{
    private const string SaoPaulo = "America/Sao_Paulo";

    // IDs fixos das categorias padrão (CategoriasPadrao.cs).
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");
    private static readonly Guid Alimentacao = new("0b6f4b3e-0001-4c3a-9a10-000000000004");

    private readonly ApiComRelogioFixo _factory;

    public ComprasTests(ApiComRelogioFixo factory)
    {
        _factory = factory;
        _factory.Relogio.Agora = ApiComRelogioFixo.Inicio;
    }

    private record CompraJson(Guid Id, string Descricao, Guid CategoriaId, decimal Valor, DateOnly DataCompra,
        Guid CartaoId, DateOnly VencimentoFatura, string MesFatura, string? MesFaturaAjustado);

    private record IdJson(Guid Id);

    private async Task<HttpClient> NovoUsuarioAsync(string? fuso = SaoPaulo)
    {
        var client = await _factory.NovoClienteAsync();
        if (fuso is not null) client.DefaultRequestHeaders.Add(RelogioDoUsuario.Cabecalho, fuso);
        return client;
    }

    private static async Task<Guid> CartaoAsync(HttpClient client, int fechamento = 10, int vencimento = 17,
        string? nome = null)
    {
        var r = await client.PostAsJsonAsync("/cartoes",
            new { nome = nome ?? $"Cartão {Guid.NewGuid():N}"[..20], diaFechamento = fechamento, diaVencimento = vencimento });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<IdJson>())!.Id;
    }

    private static object Corpo(Guid cartaoId, string dataCompra = "2026-12-09", decimal? valor = 250.00m,
        string? descricao = "Mercado", Guid? categoriaId = null, string? mesFatura = null) =>
        new { descricao, categoriaId = categoriaId ?? Alimentacao, valor, dataCompra, cartaoId, mesFatura };

    private static Task<HttpResponseMessage> CriarAsync(HttpClient client, object corpo) =>
        client.PostAsJsonAsync("/compras", corpo);

    private static async Task<CompraJson> CriarOkAsync(HttpClient client, object corpo)
    {
        var r = await CriarAsync(client, corpo);
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<CompraJson>())!;
    }

    private static Task<HttpResponseMessage> EditarAsync(HttpClient client, Guid id, object corpo) =>
        client.PutAsJsonAsync($"/compras/{id}", corpo);

    private static async Task<CompraJson> EditarOkAsync(HttpClient client, Guid id, object corpo)
    {
        var r = await EditarAsync(client, id, corpo);
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<CompraJson>())!;
    }

    private static async Task<List<CompraJson>> ListarAsync(HttpClient client, string consulta = "") =>
        (await client.GetFromJsonAsync<List<CompraJson>>($"/compras{consulta}"))!;

    private static async Task<string?> DetalheAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    private static async Task AssertErroAsync(HttpResponseMessage response, HttpStatusCode status, string detalhe)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(detalhe, await DetalheAsync(response));
    }

    // ---- Acesso ----

    [Fact]
    public async Task Sem_login_os_endpoints_de_compra_retornam_401()
    {
        var client = _factory.CreateClient();
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/compras")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"/compras/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CriarAsync(client, Corpo(id))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await EditarAsync(client, id, Corpo(id))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.DeleteAsync($"/compras/{id}")).StatusCode);
    }

    // ---- Criar e vencimento calculado ----

    [Fact]
    public async Task Cria_compra_com_vencimento_da_fatura_calculado()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17);

        var r = await CriarAsync(client, Corpo(cartao, "2026-12-09", descricao: "  Mercado  "));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var criada = (await r.Content.ReadFromJsonAsync<CompraJson>())!;
        Assert.Equal($"/compras/{criada.Id}", r.Headers.Location?.ToString());
        Assert.Equal(new CompraJson(criada.Id, "Mercado", Alimentacao, 250.00m, new DateOnly(2026, 12, 9), cartao,
            new DateOnly(2026, 12, 17), "2026-12", null), criada);
        Assert.Equal(criada, await client.GetFromJsonAsync<CompraJson>($"/compras/{criada.Id}"));
        Assert.Equal([criada], await ListarAsync(client));
    }

    [Theory]
    [InlineData(10, 17, "2026-12-09", "2026-12-17")]
    [InlineData(10, 17, "2026-12-10", "2027-01-17")]
    [InlineData(10, 17, "2026-12-11", "2027-01-17")]
    [InlineData(25, 5, "2026-11-24", "2026-12-05")]
    [InlineData(25, 5, "2026-11-25", "2027-01-05")]
    [InlineData(15, 15, "2026-12-14", "2027-01-15")]
    [InlineData(31, 10, "2026-11-29", "2026-12-10")] // fechamento 31 vira 30/11: compra antes dele
    [InlineData(31, 10, "2026-11-30", "2027-01-10")] // no fechamento ajustado
    public async Task Vencimento_devolvido_pela_api_segue_o_fechamento_do_cartao(int fechamento, int vencimento,
        string dataCompra, string esperado)
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, fechamento, vencimento);

        var criada = await CriarOkAsync(client, Corpo(cartao, dataCompra));

        Assert.Equal(DateOnly.Parse(esperado), criada.VencimentoFatura);
        Assert.Equal(esperado[..7], criada.MesFatura);
    }

    [Fact]
    public async Task Ajuste_manual_do_mes_da_fatura_usa_o_dia_de_vencimento_do_cartao()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17);

        var criada = await CriarOkAsync(client, Corpo(cartao, "2026-12-09", mesFatura: "2027-02"));

        Assert.Equal(new DateOnly(2027, 2, 17), criada.VencimentoFatura);
        Assert.Equal("2027-02", criada.MesFatura);
        Assert.Equal("2027-02", criada.MesFaturaAjustado);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Mes_da_fatura_vazio_deixa_o_calculo_automatico(string mesFatura)
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17);

        var criada = await CriarOkAsync(client, Corpo(cartao, "2026-12-09", mesFatura: mesFatura));

        Assert.Equal(new DateOnly(2026, 12, 17), criada.VencimentoFatura);
        Assert.Null(criada.MesFaturaAjustado);
    }

    [Theory]
    [InlineData("2027-13")]
    [InlineData("2027-00")]
    [InlineData("2027-2")]
    [InlineData("27-02")]
    [InlineData("02-2027")]
    [InlineData("2027/02")]
    [InlineData("2027-02-17")]
    [InlineData("fevereiro")]
    public async Task Mes_da_fatura_em_formato_invalido_retorna_400(string mesFatura)
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var r = await CriarAsync(client, Corpo(cartao, mesFatura: mesFatura));

        await AssertErroAsync(r, HttpStatusCode.BadRequest, "Mês da fatura inválido. Use o formato AAAA-MM.");
        Assert.Empty(await ListarAsync(client));
    }

    // ---- Campos obrigatórios e limites ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Descricao_vazia_e_recusada(string? descricao)
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var r = await CriarAsync(client, Corpo(cartao, descricao: descricao));

        await AssertErroAsync(r, HttpStatusCode.BadRequest, "Informe a descrição da compra.");
    }

    [Fact]
    public async Task Descricao_com_200_caracteres_e_aceita_e_com_201_e_recusada()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var duzentos = await CriarAsync(client, Corpo(cartao, descricao: new string('a', 200)));
        var duzentosEUm = await CriarAsync(client, Corpo(cartao, descricao: new string('b', 201)));

        Assert.Equal(HttpStatusCode.Created, duzentos.StatusCode);
        await AssertErroAsync(duzentosEUm, HttpStatusCode.BadRequest, "A descrição deve ter no máximo 200 caracteres.");
    }

    [Fact]
    public async Task Sem_categoria_e_recusada()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var r = await CriarAsync(client, new { descricao = "Mercado", valor = 10.00m, dataCompra = "2026-12-09", cartaoId = cartao });

        await AssertErroAsync(r, HttpStatusCode.BadRequest, "Informe a categoria da compra.");
    }

    [Fact]
    public async Task Sem_valor_e_recusada()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var r = await CriarAsync(client, Corpo(cartao, valor: null));

        await AssertErroAsync(r, HttpStatusCode.BadRequest, "Informe o valor da compra.");
    }

    [Fact]
    public async Task Sem_data_e_recusada()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var r = await CriarAsync(client, new { descricao = "Mercado", categoriaId = Alimentacao, valor = 10.00m, cartaoId = cartao });

        await AssertErroAsync(r, HttpStatusCode.BadRequest, "Informe a data da compra.");
    }

    [Fact]
    public async Task Sem_cartao_e_recusada()
    {
        var client = await NovoUsuarioAsync();

        var r = await CriarAsync(client, new { descricao = "Mercado", categoriaId = Alimentacao, valor = 10.00m, dataCompra = "2026-12-09" });

        await AssertErroAsync(r, HttpStatusCode.BadRequest, "Informe o cartão da compra.");
    }

    [Theory]
    [InlineData("0", "O valor deve ser maior que zero.")]
    [InlineData("-10.00", "O valor deve ser maior que zero.")]
    [InlineData("10.001", "O valor deve ter no máximo 2 casas decimais.")]
    [InlineData("1000000000000.00", "O valor está acima do máximo permitido (R$ 999.999.999.999,99).")]
    public async Task Valor_invalido_e_recusado(string valor, string mensagem)
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var r = await CriarAsync(client, Corpo(cartao,
            valor: decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture)));

        await AssertErroAsync(r, HttpStatusCode.BadRequest, mensagem);
        Assert.Empty(await ListarAsync(client));
    }

    [Theory]
    [InlineData("0.01")]
    [InlineData("999999999999.99")]
    public async Task Valores_nos_limites_sao_aceitos(string valor)
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var esperado = decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture);

        var criada = await CriarOkAsync(client, Corpo(cartao, valor: esperado));

        Assert.Equal(esperado, criada.Valor);
    }

    // ---- Categoria ----

    [Fact]
    public async Task Categoria_de_receita_e_recusada()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var r = await CriarAsync(client, Corpo(cartao, categoriaId: Salario));

        await AssertErroAsync(r, HttpStatusCode.BadRequest, "Categoria inválida: escolha uma categoria de despesa.");
    }

    [Fact]
    public async Task Categoria_de_despesa_do_proprio_usuario_e_aceita_e_a_de_outro_e_recusada()
    {
        var eu = await NovoUsuarioAsync();
        var outro = await NovoUsuarioAsync();
        var minha = await CriarCategoriaAsync(eu, "Pets");
        var dele = await CriarCategoriaAsync(outro, "Hobbies");
        var cartao = await CartaoAsync(eu);

        var comMinha = await CriarAsync(eu, Corpo(cartao, categoriaId: minha));
        var comDele = await CriarAsync(eu, Corpo(cartao, categoriaId: dele));
        var inexistente = await CriarAsync(eu, Corpo(cartao, categoriaId: Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Created, comMinha.StatusCode);
        await AssertErroAsync(comDele, HttpStatusCode.BadRequest, "Categoria inválida: escolha uma categoria de despesa.");
        await AssertErroAsync(inexistente, HttpStatusCode.BadRequest, "Categoria inválida: escolha uma categoria de despesa.");
    }

    private static async Task<Guid> CriarCategoriaAsync(HttpClient client, string nome)
    {
        var r = await client.PostAsJsonAsync("/categorias", new { nome, tipo = "Despesa" });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<IdJson>())!.Id;
    }

    // ---- Cartão ----

    [Fact]
    public async Task Cartao_de_outro_usuario_ou_inexistente_e_recusado()
    {
        var eu = await NovoUsuarioAsync();
        var outro = await NovoUsuarioAsync();
        var dele = await CartaoAsync(outro);

        var comDele = await CriarAsync(eu, Corpo(dele));
        var inexistente = await CriarAsync(eu, Corpo(Guid.NewGuid()));

        await AssertErroAsync(comDele, HttpStatusCode.BadRequest, "Cartão inválido: escolha um dos seus cartões.");
        await AssertErroAsync(inexistente, HttpStatusCode.BadRequest, "Cartão inválido: escolha um dos seus cartões.");
        Assert.Empty(await ListarAsync(outro));
    }

    [Fact]
    public async Task Cartao_inativo_nao_aceita_nova_compra()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        await client.PostAsync($"/cartoes/{cartao}/inativar", null);

        var r = await CriarAsync(client, Corpo(cartao));

        await AssertErroAsync(r, HttpStatusCode.BadRequest, "Este cartão está inativo e não aceita novas compras.");
        Assert.Empty(await ListarAsync(client));
    }

    [Fact]
    public async Task Compra_de_cartao_que_ficou_inativo_pode_ser_editada_mas_nao_ir_para_outro_inativo()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17);
        var outro = await CartaoAsync(client, 25, 5);
        var compra = await CriarOkAsync(client, Corpo(cartao));
        await client.PostAsync($"/cartoes/{cartao}/inativar", null);
        await client.PostAsync($"/cartoes/{outro}/inativar", null);

        var mesmoCartao = await EditarOkAsync(client, compra.Id, Corpo(cartao, valor: 99.90m));
        var paraOutro = await EditarAsync(client, compra.Id, Corpo(outro));

        Assert.Equal(99.90m, mesmoCartao.Valor);
        await AssertErroAsync(paraOutro, HttpStatusCode.BadRequest, "Este cartão está inativo e não aceita novas compras.");
    }

    // ---- Data da compra ----

    [Fact]
    public async Task Compra_de_hoje_e_aceita_e_de_amanha_e_recusada()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);

        var hoje = await CriarAsync(client, Corpo(cartao, "2026-12-17"));
        var amanha = await CriarAsync(client, Corpo(cartao, "2026-12-18"));

        Assert.Equal(HttpStatusCode.Created, hoje.StatusCode);
        await AssertErroAsync(amanha, HttpStatusCode.BadRequest, "A data da compra não pode ser futura.");
    }

    [Fact]
    public async Task Data_futura_usa_o_fuso_do_usuario()
    {
        // 18/12/2026 01:30 UTC: em Tóquio já é 18/12; em São Paulo ainda é 17/12.
        var toquio = await NovoUsuarioAsync("Asia/Tokyo");
        var saoPaulo = await NovoUsuarioAsync(SaoPaulo);
        var cartaoToquio = await CartaoAsync(toquio);
        var cartaoSaoPaulo = await CartaoAsync(saoPaulo);

        var emToquio = await CriarAsync(toquio, Corpo(cartaoToquio, "2026-12-18"));
        var emSaoPaulo = await CriarAsync(saoPaulo, Corpo(cartaoSaoPaulo, "2026-12-18"));

        Assert.Equal(HttpStatusCode.Created, emToquio.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, emSaoPaulo.StatusCode);
    }

    [Fact]
    public async Task Editar_para_data_futura_e_recusado()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var compra = await CriarOkAsync(client, Corpo(cartao));

        var r = await EditarAsync(client, compra.Id, Corpo(cartao, "2026-12-18"));

        await AssertErroAsync(r, HttpStatusCode.BadRequest, "A data da compra não pode ser futura.");
        Assert.Equal(compra, await client.GetFromJsonAsync<CompraJson>($"/compras/{compra.Id}"));
    }

    [Fact]
    public async Task Fuso_invalido_retorna_400()
    {
        var client = await NovoUsuarioAsync("Fuso/Inexistente");
        var cartao = await CartaoAsync(client);

        var r = await CriarAsync(client, Corpo(cartao));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    // ---- Editar ----

    [Fact]
    public async Task Editar_a_data_recalcula_a_fatura()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17);
        var compra = await CriarOkAsync(client, Corpo(cartao, "2026-12-09"));

        var editada = await EditarOkAsync(client, compra.Id, Corpo(cartao, "2026-12-10", valor: 300.00m, descricao: "Farmácia",
            categoriaId: Moradia));

        Assert.Equal(new CompraJson(compra.Id, "Farmácia", Moradia, 300.00m, new DateOnly(2026, 12, 10), cartao,
            new DateOnly(2027, 1, 17), "2027-01", null), editada);
    }

    [Fact]
    public async Task Editar_o_cartao_recalcula_a_fatura()
    {
        var client = await NovoUsuarioAsync();
        var cartao10e17 = await CartaoAsync(client, 10, 17);
        var cartao25e5 = await CartaoAsync(client, 25, 5);
        var compra = await CriarOkAsync(client, Corpo(cartao10e17, "2026-12-09"));

        var editada = await EditarOkAsync(client, compra.Id, Corpo(cartao25e5, "2026-12-09"));

        Assert.Equal(cartao25e5, editada.CartaoId);
        Assert.Equal(new DateOnly(2027, 1, 5), editada.VencimentoFatura); // fecha 25/12, vence 05/01
    }

    [Fact]
    public async Task Com_ajuste_manual_editar_a_data_ou_o_cartao_mantem_o_mes_da_fatura()
    {
        var client = await NovoUsuarioAsync();
        var cartao10e17 = await CartaoAsync(client, 10, 17);
        var cartao25e5 = await CartaoAsync(client, 25, 5);
        var compra = await CriarOkAsync(client, Corpo(cartao10e17, "2026-12-09", mesFatura: "2027-03"));

        var outraData = await EditarOkAsync(client, compra.Id, Corpo(cartao10e17, "2026-12-15", mesFatura: "2027-03"));
        var outroCartao = await EditarOkAsync(client, compra.Id, Corpo(cartao25e5, "2026-12-15", mesFatura: "2027-03"));

        Assert.Equal(new DateOnly(2027, 3, 17), outraData.VencimentoFatura);
        Assert.Equal(new DateOnly(2027, 3, 5), outroCartao.VencimentoFatura); // mesmo mês, dia do novo cartão
        Assert.Equal("2027-03", outroCartao.MesFaturaAjustado);
    }

    [Fact]
    public async Task Editar_sem_o_ajuste_manual_volta_ao_calculo_automatico()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17);
        var compra = await CriarOkAsync(client, Corpo(cartao, "2026-12-09", mesFatura: "2027-03"));

        var editada = await EditarOkAsync(client, compra.Id, Corpo(cartao, "2026-12-09"));

        Assert.Equal(new DateOnly(2026, 12, 17), editada.VencimentoFatura);
        Assert.Null(editada.MesFaturaAjustado);
    }

    [Fact]
    public async Task Mudar_o_fechamento_do_cartao_nao_move_compra_ja_lancada()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17, nome: "Nubank");
        var compra = await CriarOkAsync(client, Corpo(cartao, "2026-12-09"));
        var mudou = await client.PutAsJsonAsync($"/cartoes/{cartao}", new { nome = "Nubank", diaFechamento = 5, diaVencimento = 17 });
        Assert.Equal(HttpStatusCode.OK, mudou.StatusCode);

        var editada = await EditarOkAsync(client, compra.Id, Corpo(cartao, "2026-12-09", descricao: "Mercado do mês"));

        Assert.Equal(new DateOnly(2026, 12, 17), editada.VencimentoFatura);
        Assert.Equal(new DateOnly(2026, 12, 17),
            (await client.GetFromJsonAsync<CompraJson>($"/compras/{compra.Id}"))!.VencimentoFatura);
    }

    [Fact]
    public async Task Editar_com_dados_invalidos_nao_altera_a_compra()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var compra = await CriarOkAsync(client, Corpo(cartao));

        var r = await EditarAsync(client, compra.Id, Corpo(cartao, valor: 0m));

        await AssertErroAsync(r, HttpStatusCode.BadRequest, "O valor deve ser maior que zero.");
        Assert.Equal(compra, await client.GetFromJsonAsync<CompraJson>($"/compras/{compra.Id}"));
    }

    // ---- Excluir ----

    [Fact]
    public async Task Exclui_compra()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var compra = await CriarOkAsync(client, Corpo(cartao));

        var r = await client.DeleteAsync($"/compras/{compra.Id}");

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Empty(await ListarAsync(client));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/compras/{compra.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/compras/{compra.Id}")).StatusCode);
    }

    // ---- Listar e filtros ----

    [Fact]
    public async Task Lista_filtra_pelo_mes_do_vencimento_da_fatura_e_nao_pelo_mes_da_compra()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17);
        var dezembro = await CriarOkAsync(client, Corpo(cartao, "2026-12-09", descricao: "Antes do fechamento"));
        var janeiro = await CriarOkAsync(client, Corpo(cartao, "2026-12-10", descricao: "No fechamento"));

        Assert.Equal([dezembro], await ListarAsync(client, "?mes=2026-12"));
        Assert.Equal([janeiro], await ListarAsync(client, "?mes=2027-01"));
        Assert.Empty(await ListarAsync(client, "?mes=2026-11"));
        Assert.Equal([dezembro, janeiro], await ListarAsync(client));
    }

    [Fact]
    public async Task Lista_filtra_por_cartao_e_combina_com_o_mes()
    {
        var client = await NovoUsuarioAsync();
        var a = await CartaoAsync(client, 10, 17);
        var b = await CartaoAsync(client, 25, 5);
        var deA = await CriarOkAsync(client, Corpo(a, "2026-12-09", descricao: "A"));          // vence 17/12/2026
        var deB = await CriarOkAsync(client, Corpo(b, "2026-12-09", descricao: "B"));          // vence 05/01/2027
        var deAJaneiro = await CriarOkAsync(client, Corpo(a, "2026-12-11", descricao: "A2")); // vence 17/01/2027

        Assert.Equal([deA, deAJaneiro], await ListarAsync(client, $"?cartaoId={a}"));
        Assert.Equal([deB], await ListarAsync(client, $"?cartaoId={b}"));
        Assert.Equal([deB, deAJaneiro], await ListarAsync(client, "?mes=2027-01"));
        Assert.Equal([deAJaneiro], await ListarAsync(client, $"?mes=2027-01&cartaoId={a}"));
        Assert.Empty(await ListarAsync(client, $"?cartaoId={Guid.NewGuid()}"));
    }

    [Theory]
    [InlineData("?mes=2026-13", "Mês inválido. Use o formato AAAA-MM.")]
    [InlineData("?mes=dezembro", "Mês inválido. Use o formato AAAA-MM.")]
    [InlineData("?cartaoId=nao-e-guid", "Cartão inválido.")]
    public async Task Filtro_invalido_retorna_400(string consulta, string mensagem)
    {
        var client = await NovoUsuarioAsync();

        await AssertErroAsync(await client.GetAsync($"/compras{consulta}"), HttpStatusCode.BadRequest, mensagem);
    }

    // ---- Isolamento entre usuários ----

    [Fact]
    public async Task Compra_de_outro_usuario_retorna_404_e_nao_aparece_na_lista()
    {
        var dono = await NovoUsuarioAsync();
        var outro = await NovoUsuarioAsync();
        var cartaoDoDono = await CartaoAsync(dono);
        var cartaoDoOutro = await CartaoAsync(outro);
        var compra = await CriarOkAsync(dono, Corpo(cartaoDoDono));

        Assert.Empty(await ListarAsync(outro));
        Assert.Empty(await ListarAsync(outro, $"?cartaoId={cartaoDoDono}"));
        Assert.Equal(HttpStatusCode.NotFound, (await outro.GetAsync($"/compras/{compra.Id}")).StatusCode);
        await AssertErroAsync(await EditarAsync(outro, compra.Id, Corpo(cartaoDoOutro)), HttpStatusCode.NotFound,
            "Compra não encontrada.");
        Assert.Equal(HttpStatusCode.NotFound, (await outro.DeleteAsync($"/compras/{compra.Id}")).StatusCode);

        Assert.Equal([compra], await ListarAsync(dono));
    }

    // ---- Exclusões bloqueadas ----

    [Fact]
    public async Task Cartao_com_compras_nao_pode_ser_excluido_e_sem_compras_pode()
    {
        var client = await NovoUsuarioAsync();
        var comCompra = await CartaoAsync(client);
        var semCompra = await CartaoAsync(client);
        await CriarOkAsync(client, Corpo(comCompra));

        var bloqueado = await client.DeleteAsync($"/cartoes/{comCompra}");
        var liberado = await client.DeleteAsync($"/cartoes/{semCompra}");

        await AssertErroAsync(bloqueado, HttpStatusCode.Conflict,
            "Este cartão tem compras e não pode ser excluído. Você pode inativá-lo.");
        Assert.Equal(HttpStatusCode.NoContent, liberado.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/cartoes/{comCompra}")).StatusCode);
    }

    [Fact]
    public async Task Cartao_volta_a_poder_ser_excluido_depois_de_excluir_suas_compras()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client);
        var compra = await CriarOkAsync(client, Corpo(cartao));
        await client.DeleteAsync($"/compras/{compra.Id}");

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/cartoes/{cartao}")).StatusCode);
    }

    [Fact]
    public async Task Categoria_com_compras_nao_pode_ser_excluida()
    {
        var client = await NovoUsuarioAsync();
        var categoria = await CriarCategoriaAsync(client, "Eletrônicos");
        var cartao = await CartaoAsync(client);
        var compra = await CriarOkAsync(client, Corpo(cartao, categoriaId: categoria));

        var bloqueada = await client.DeleteAsync($"/categorias/{categoria}");
        await client.DeleteAsync($"/compras/{compra.Id}");
        var liberada = await client.DeleteAsync($"/categorias/{categoria}");

        await AssertErroAsync(bloqueada, HttpStatusCode.Conflict, "Esta categoria está em uso e não pode ser excluída.");
        Assert.Equal(HttpStatusCode.NoContent, liberada.StatusCode);
    }

    // ---- Saldo ----

    [Fact]
    public async Task Compra_nao_entra_como_despesa_avulsa_e_sim_como_fatura_no_mes_do_vencimento()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17);
        await CriarOkAsync(client, Corpo(cartao, "2026-12-10", valor: 120.00m)); // vence 17/01/2027

        var dezembro = await client.GetFromJsonAsync<JsonElement>("/saldo?mes=2026-12");
        var janeiro = await client.GetFromJsonAsync<JsonElement>("/saldo?mes=2027-01");

        Assert.Equal(0m, dezembro.GetProperty("faturasCartao").GetDecimal());
        Assert.Equal(0m, janeiro.GetProperty("totalDespesas").GetDecimal());
        Assert.Equal(120.00m, janeiro.GetProperty("faturasCartao").GetDecimal());
        Assert.Equal(-120.00m, janeiro.GetProperty("saldoProjetado").GetDecimal());
        Assert.Equal(0m, janeiro.GetProperty("saldoRealizado").GetDecimal());
    }

    [Fact]
    public async Task Editar_e_excluir_compra_atualiza_a_fatura_no_saldo()
    {
        var client = await NovoUsuarioAsync();
        var cartao = await CartaoAsync(client, 10, 17);
        var compra = await CriarOkAsync(client, Corpo(cartao, "2026-12-09", valor: 100.00m));

        async Task<(decimal Dez, decimal Jan)> FaturasAsync() => (
            (await client.GetFromJsonAsync<JsonElement>("/saldo?mes=2026-12")).GetProperty("faturasCartao").GetDecimal(),
            (await client.GetFromJsonAsync<JsonElement>("/saldo?mes=2027-01")).GetProperty("faturasCartao").GetDecimal());

        Assert.Equal((100.00m, 0m), await FaturasAsync());
        await EditarOkAsync(client, compra.Id, Corpo(cartao, "2026-12-11", valor: 100.00m)); // vai para 17/01/2027
        Assert.Equal((0m, 100.00m), await FaturasAsync());
        await client.DeleteAsync($"/compras/{compra.Id}");
        Assert.Equal((0m, 0m), await FaturasAsync());
    }

    [Fact]
    public async Task Faturas_de_outro_usuario_nao_entram_no_saldo()
    {
        var eu = await NovoUsuarioAsync();
        var outro = await NovoUsuarioAsync();
        await CriarOkAsync(outro, Corpo(await CartaoAsync(outro), valor: 500.00m));

        var meu = await eu.GetFromJsonAsync<JsonElement>("/saldo?mes=2026-12");
        var dele = await outro.GetFromJsonAsync<JsonElement>("/saldo?mes=2026-12");

        Assert.Equal(0m, meu.GetProperty("faturasCartao").GetDecimal());
        Assert.Equal(500.00m, dele.GetProperty("faturasCartao").GetDecimal());
    }
}
