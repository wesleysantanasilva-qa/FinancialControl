using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

/// <summary>
/// Carregamento por filtro: só a resposta da busca MAIS RECENTE atualiza a lista, e a recarga depois de salvar usa
/// o filtro escolhido no momento da carga. As respostas antigas são atrasadas de propósito com
/// <see cref="RotaSegurada"/> (sem esperas fixas). Os meses são fixos, em 2031 (longe do mês atual, para a troca de
/// filtro sempre disparar uma busca), e os itens de cada mês são escritos à mão.
/// </summary>
public class RespostasAntigasTests : PageTest
{
    private const string Url = ContasDeTeste.Url;
    private const string Senha = "Senha@123";
    private const string Fuso = "America/Sao_Paulo";

    private const string Moradia = "0b6f4b3e-0001-4c3a-9a10-000000000003";
    private const string Alimentacao = "0b6f4b3e-0001-4c3a-9a10-000000000004";
    private const string Salario = "0b6f4b3e-0001-4c3a-9a10-000000000001";

    private readonly List<string> _errosNoConsole = [];

    public override BrowserNewContextOptions ContextOptions() => new() { TimezoneId = Fuso, Locale = "pt-BR" };

    /// <summary>
    /// Cria um usuário novo pelo admin, entra e só então passa a registrar os erros do console (antes de entrar,
    /// o GET /me responde 401 de propósito e o navegador registra isso no console).
    /// </summary>
    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        var email = ContasDeTeste.NovoEmail();
        await ContasDeTeste.CriarAsync(Playwright, email, Senha);
        await Page.GotoAsync(Url);
        await Page.GetByLabel("E-mail").FillAsync(email);
        await Page.GetByLabel("Senha", new() { Exact = true }).FillAsync(Senha);
        await Botao("Entrar").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Saldo do mês" })).ToBeVisibleAsync();

        Page.Console += (_, m) => { if (m.Type == "error") _errosNoConsole.Add($"{m.Text} ({m.Location})"); };
        Page.PageError += (_, e) => _errosNoConsole.Add(e);
    }

    private ILocator Botao(string nome) => Page.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });
    private ILocator Alerta => Page.GetByRole(AriaRole.Alert);
    private ILocator CardDaLista => Page.Locator(".card-lista");

    private ILocator Lista(string nome) => Page.GetByRole(AriaRole.List, new() { Name = nome });

    private ILocator Item(string lista, string descricao) =>
        Lista(lista).GetByRole(AriaRole.Listitem).Filter(new() { Has = Page.GetByText(descricao, new() { Exact = true }) });

    /// <summary>Lista por (caminho, mês): casa "/despesas?mes=2031-03" e também "/compras?mes=2031-03&amp;...".</summary>
    private static Regex ListaDoMes(string caminho, string mes) => new($@"/{caminho}\?(.*&)?mes={mes}(&|$)");

    private static Regex Envio(string caminho) => new($@"/{caminho}$");

    /// <summary>Troca o filtro de mês e espera a carga desse mês terminar (resposta recebida e tela fora do carregando).</summary>
    private async Task FiltrarEEsperarAsync(ILocator filtro, string caminho, string mes)
    {
        await Page.RunAndWaitForResponseAsync(() => filtro.FillAsync(mes), r =>
            r.Request.Method == "GET" && ListaDoMes(caminho, mes).IsMatch(r.Url));
        await Expect(CardDaLista).ToHaveAttributeAsync("aria-busy", "false");
    }

    private async Task CriarAsync(string caminho, object corpo)
    {
        var r = await Page.APIRequest.PostAsync($"{Url}/{caminho}", new() { DataObject = corpo });
        Assert.True(r.Ok, await r.TextAsync());
    }

    /// <summary>Requisições canceladas não podem gerar erro no console nem erro não tratado na página.</summary>
    private void SemErrosNoConsole() => Assert.True(_errosNoConsole.Count == 0, string.Join(" | ", _errosNoConsole));

    // ---------------- Despesas ----------------

    private const string ListaDeDespesas = "Lista de despesas";
    private ILocator FiltroDeDespesas => Page.GetByLabel("Mês", new() { Exact = true });

    private async Task AbrirDespesasAsync()
    {
        await Botao("Despesas").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Despesas", Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Moradia" })).ToHaveCountAsync(1);
        await Expect(CardDaLista).ToHaveAttributeAsync("aria-busy", "false");
    }

    private async Task PreencherDespesaAsync(string descricao, string valor, string vencimento)
    {
        await Page.GetByLabel("Descrição").FillAsync(descricao);
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Moradia" });
        await Page.GetByLabel("Valor (R$)").FillAsync(valor);
        await Page.GetByLabel("Vencimento").FillAsync(vencimento);
    }

    [Fact]
    public async Task Despesas_recarga_atrasada_depois_de_salvar_nao_sobrescreve_o_mes_escolhido_depois()
    {
        await CriarAsync("despesas", new { descricao = "Aluguel de abril", categoriaId = Moradia, valor = 1500.00m, vencimento = "2031-04-05" });
        await AbrirDespesasAsync();
        await FiltrarEEsperarAsync(FiltroDeDespesas, "despesas", "2031-03");

        // A recarga de março (depois de salvar) fica segurada até o fim do teste.
        var recargaDeMarco = await RotaSegurada.SegurarAsync(Page, ListaDoMes("despesas", "2031-03"));
        await PreencherDespesaAsync("Luz de março", "10,00", "2031-03-10");
        await Botao("Adicionar despesa").ClickAsync();
        await recargaDeMarco.Chegou;
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");

        // Antes de a recarga responder, troca para abril.
        await FiltroDeDespesas.FillAsync("2031-04");
        await Expect(Item(ListaDeDespesas, "Aluguel de abril")).ToContainTextAsync("R$ 1.500,00");

        await recargaDeMarco.LiberarAsync();
        await Expect(Item(ListaDeDespesas, "Aluguel de abril")).ToBeVisibleAsync();
        await Expect(Item(ListaDeDespesas, "Luz de março")).ToHaveCountAsync(0);
        await Expect(Lista(ListaDeDespesas).GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        await Expect(Alerta).ToHaveCountAsync(0);

        // A despesa foi salva: está em março.
        await FiltroDeDespesas.FillAsync("2031-03");
        await Expect(Item(ListaDeDespesas, "Luz de março")).ToContainTextAsync("R$ 10,00");
        await Expect(Lista(ListaDeDespesas).GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        SemErrosNoConsole();
    }

    [Fact]
    public async Task Despesas_filtro_trocado_enquanto_salva_faz_a_recarga_usar_o_mes_atual_do_filtro()
    {
        await CriarAsync("despesas", new { descricao = "Aluguel de abril", categoriaId = Moradia, valor = 1500.00m, vencimento = "2031-04-05" });
        await AbrirDespesasAsync();
        await FiltrarEEsperarAsync(FiltroDeDespesas, "despesas", "2031-03");

        // O envio da despesa fica segurado; enquanto isso o filtro vai para abril.
        var envio = await RotaSegurada.SegurarAsync(Page, Envio("despesas"), "POST");
        await PreencherDespesaAsync("Luz de março", "10,00", "2031-03-10");
        await Botao("Adicionar despesa").ClickAsync();
        await envio.Chegou;
        await FiltrarEEsperarAsync(FiltroDeDespesas, "despesas", "2031-04");
        await Expect(Item(ListaDeDespesas, "Aluguel de abril")).ToBeVisibleAsync();

        // Ao terminar de salvar, a recarga pede abril (o filtro de agora), não março (o do clique).
        var recarga = Page.WaitForRequestAsync(r => r.Method == "GET" && new Regex(@"/despesas(\?|$)").IsMatch(r.Url));
        await envio.LiberarAsync();
        Assert.Matches(ListaDoMes("despesas", "2031-04"), (await recarga).Url);
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");
        await Expect(CardDaLista).ToHaveAttributeAsync("aria-busy", "false");
        await Expect(Item(ListaDeDespesas, "Aluguel de abril")).ToBeVisibleAsync();
        await Expect(Item(ListaDeDespesas, "Luz de março")).ToHaveCountAsync(0);

        await FiltroDeDespesas.FillAsync("2031-03");
        await Expect(Item(ListaDeDespesas, "Luz de março")).ToContainTextAsync("R$ 10,00");
        SemErrosNoConsole();
    }

    [Fact]
    public async Task Despesas_trocar_o_mes_duas_vezes_rapido_mostra_a_ultima_escolha()
    {
        await CriarAsync("despesas", new { descricao = "Água de março", categoriaId = Moradia, valor = 80.00m, vencimento = "2031-03-10" });
        await CriarAsync("despesas", new { descricao = "Aluguel de abril", categoriaId = Moradia, valor = 1500.00m, vencimento = "2031-04-05" });
        await CriarAsync("despesas", new { descricao = "Condomínio de maio", categoriaId = Moradia, valor = 600.00m, vencimento = "2031-05-08" });
        await AbrirDespesasAsync();

        // Março e abril ficam segurados; maio responde na hora.
        var marco = await RotaSegurada.SegurarAsync(Page, ListaDoMes("despesas", "2031-03"));
        var abril = await RotaSegurada.SegurarAsync(Page, ListaDoMes("despesas", "2031-04"));
        await FiltroDeDespesas.FillAsync("2031-03");
        await FiltroDeDespesas.FillAsync("2031-04");
        await FiltroDeDespesas.FillAsync("2031-05");
        await Expect(Item(ListaDeDespesas, "Condomínio de maio")).ToBeVisibleAsync();

        await abril.LiberarAsync();
        await marco.LiberarAsync();
        await Expect(FiltroDeDespesas).ToHaveValueAsync("2031-05");
        await Expect(Item(ListaDeDespesas, "Condomínio de maio")).ToContainTextAsync("R$ 600,00");
        await Expect(Lista(ListaDeDespesas).GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        await Expect(CardDaLista).ToHaveAttributeAsync("aria-busy", "false");
        await Expect(Alerta).ToHaveCountAsync(0);
        SemErrosNoConsole();
    }

    /// <summary>
    /// Faz a listagem falhar: "500" responde erro do servidor; "rede" aborta a requisição (falha de rede).
    /// O console não é conferido aqui: o próprio navegador registra a resposta 500 ou a falha de rede.
    /// </summary>
    private Task FalharListagemAsync(Regex rota, string falha) => Page.RouteAsync(rota, r => falha == "500"
        ? r.FulfillAsync(new() { Status = 500, ContentType = "application/problem+json", Body = """{"status":500}""" })
        : r.AbortAsync("failed"));

    [Theory]
    [InlineData("500")]
    [InlineData("rede")]
    public async Task Despesas_falha_ao_listar_mostra_aviso_limpa_a_lista_e_recarga_bem_sucedida_o_remove(string falha)
    {
        await CriarAsync("despesas", new { descricao = "Aluguel de abril", categoriaId = Moradia, valor = 1500.00m, vencimento = "2031-04-05" });
        await AbrirDespesasAsync();
        await FiltrarEEsperarAsync(FiltroDeDespesas, "despesas", "2031-04");
        await Expect(Item(ListaDeDespesas, "Aluguel de abril")).ToContainTextAsync("R$ 1.500,00");
        var marco = ListaDoMes("despesas", "2031-03");
        await FalharListagemAsync(marco, falha);

        // Março falha: aparece o aviso e a lista de abril some (nem lista, nem "nenhuma despesa").
        await FiltroDeDespesas.FillAsync("2031-03");
        await Expect(Alerta).ToHaveTextAsync("Não foi possível carregar as despesas");
        await Expect(CardDaLista).ToHaveAttributeAsync("aria-busy", "false");
        await Expect(Lista(ListaDeDespesas)).ToHaveCountAsync(0);
        await Expect(Page.GetByText("Aluguel de abril")).ToHaveCountAsync(0);
        await Expect(Page.GetByText("Nenhuma despesa neste mês.")).ToHaveCountAsync(0);

        // A API volta: salvar recarrega a lista com sucesso e o aviso some.
        await Page.UnrouteAsync(marco);
        await PreencherDespesaAsync("Luz de março", "10,00", "2031-03-10");
        await Botao("Adicionar despesa").ClickAsync();
        await Expect(Item(ListaDeDespesas, "Luz de março")).ToContainTextAsync("R$ 10,00");
        await Expect(Lista(ListaDeDespesas).GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        await Expect(Alerta).ToHaveCountAsync(0);
    }

    // ---------------- Compras no cartão ----------------

    private const string ListaDeCompras = "Lista de compras";
    private ILocator FiltroDeCompras => Page.GetByLabel("Mês da fatura", new() { Exact = true });

    private async Task<string> CartaoAsync()
    {
        var r = await Page.APIRequest.PostAsync($"{Url}/cartoes",
            new() { DataObject = new { nome = "Nubank", diaFechamento = 10, diaVencimento = 17 } });
        Assert.True(r.Ok, await r.TextAsync());
        return (await r.JsonAsync())!.Value.GetProperty("id").GetString()!;
    }

    /// <summary>Compra à vista de 05/12/2026 com o mês da fatura ajustado à mão (vence dia 17 desse mês).</summary>
    private Task CriarCompraAsync(string cartaoId, string descricao, decimal valor, string mesFatura) =>
        CriarAsync("compras", new { descricao, categoriaId = Alimentacao, valor, dataCompra = "2026-12-05", cartaoId, mesFatura });

    private async Task AbrirComprasAsync()
    {
        await Botao("Compras no cartão").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Compras no cartão" })).ToBeVisibleAsync();
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Alimentação" })).ToHaveCountAsync(1);
        await Expect(Page.GetByLabel(new Regex("^Cartão")).Locator("option", new() { HasText = "Nubank" })).ToHaveCountAsync(1);
        await Expect(CardDaLista).ToHaveAttributeAsync("aria-busy", "false");
    }

    private async Task PreencherCompraAsync(string descricao, string valor, string mesFatura)
    {
        await Page.GetByLabel("Descrição").FillAsync(descricao);
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Alimentação" });
        await Page.GetByLabel("Valor (R$)").FillAsync(valor);
        await Page.GetByLabel("Data da compra").FillAsync("2026-12-05");
        await Page.GetByLabel(new Regex("^Cartão")).SelectOptionAsync(new SelectOptionValue { Label = "Nubank" });
        await Page.GetByLabel("Mês da fatura (opcional)").FillAsync(mesFatura);
    }

    [Fact]
    public async Task Compras_recarga_atrasada_depois_de_salvar_nao_sobrescreve_o_mes_escolhido_depois()
    {
        var cartaoId = await CartaoAsync();
        await CriarCompraAsync(cartaoId, "Mercado de abril", 300.00m, "2031-04");
        await AbrirComprasAsync();
        await FiltrarEEsperarAsync(FiltroDeCompras, "compras", "2031-03");

        var recargaDeMarco = await RotaSegurada.SegurarAsync(Page, ListaDoMes("compras", "2031-03"));
        await PreencherCompraAsync("Padaria de março", "10,00", "2031-03");
        await Botao("Adicionar compra").ClickAsync();
        await recargaDeMarco.Chegou;
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");

        await FiltroDeCompras.FillAsync("2031-04");
        await Expect(Item(ListaDeCompras, "Mercado de abril")).ToContainTextAsync("R$ 300,00");

        await recargaDeMarco.LiberarAsync();
        await Expect(Item(ListaDeCompras, "Mercado de abril")).ToContainTextAsync("fatura vence 17/04/2031");
        await Expect(Item(ListaDeCompras, "Padaria de março")).ToHaveCountAsync(0);
        await Expect(Lista(ListaDeCompras).GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        await Expect(Alerta).ToHaveCountAsync(0);

        await FiltroDeCompras.FillAsync("2031-03");
        await Expect(Item(ListaDeCompras, "Padaria de março")).ToContainTextAsync("fatura vence 17/03/2031");
        await Expect(Item(ListaDeCompras, "Padaria de março")).ToContainTextAsync("R$ 10,00");
        SemErrosNoConsole();
    }

    [Fact]
    public async Task Compras_filtro_trocado_enquanto_salva_faz_a_recarga_usar_o_mes_atual_do_filtro()
    {
        var cartaoId = await CartaoAsync();
        await CriarCompraAsync(cartaoId, "Mercado de abril", 300.00m, "2031-04");
        await AbrirComprasAsync();
        await FiltrarEEsperarAsync(FiltroDeCompras, "compras", "2031-03");

        var envio = await RotaSegurada.SegurarAsync(Page, Envio("compras"), "POST");
        await PreencherCompraAsync("Padaria de março", "10,00", "2031-03");
        await Botao("Adicionar compra").ClickAsync();
        await envio.Chegou;
        await FiltrarEEsperarAsync(FiltroDeCompras, "compras", "2031-04");
        await Expect(Item(ListaDeCompras, "Mercado de abril")).ToBeVisibleAsync();

        var recarga = Page.WaitForRequestAsync(r => r.Method == "GET" && new Regex(@"/compras(\?|$)").IsMatch(r.Url));
        await envio.LiberarAsync();
        Assert.Matches(ListaDoMes("compras", "2031-04"), (await recarga).Url);
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");
        await Expect(CardDaLista).ToHaveAttributeAsync("aria-busy", "false");
        await Expect(Item(ListaDeCompras, "Mercado de abril")).ToBeVisibleAsync();
        await Expect(Item(ListaDeCompras, "Padaria de março")).ToHaveCountAsync(0);

        await FiltroDeCompras.FillAsync("2031-03");
        await Expect(Item(ListaDeCompras, "Padaria de março")).ToContainTextAsync("R$ 10,00");
        SemErrosNoConsole();
    }

    [Fact]
    public async Task Compras_trocar_o_mes_duas_vezes_rapido_mostra_a_ultima_escolha()
    {
        var cartaoId = await CartaoAsync();
        await CriarCompraAsync(cartaoId, "Feira de março", 50.00m, "2031-03");
        await CriarCompraAsync(cartaoId, "Mercado de abril", 300.00m, "2031-04");
        await CriarCompraAsync(cartaoId, "Açougue de maio", 120.00m, "2031-05");
        await AbrirComprasAsync();

        var marco = await RotaSegurada.SegurarAsync(Page, ListaDoMes("compras", "2031-03"));
        var abril = await RotaSegurada.SegurarAsync(Page, ListaDoMes("compras", "2031-04"));
        await FiltroDeCompras.FillAsync("2031-03");
        await FiltroDeCompras.FillAsync("2031-04");
        await FiltroDeCompras.FillAsync("2031-05");
        await Expect(Item(ListaDeCompras, "Açougue de maio")).ToBeVisibleAsync();

        await abril.LiberarAsync();
        await marco.LiberarAsync();
        await Expect(FiltroDeCompras).ToHaveValueAsync("2031-05");
        await Expect(Item(ListaDeCompras, "Açougue de maio")).ToContainTextAsync("R$ 120,00");
        await Expect(Lista(ListaDeCompras).GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        await Expect(CardDaLista).ToHaveAttributeAsync("aria-busy", "false");
        await Expect(Alerta).ToHaveCountAsync(0);
        SemErrosNoConsole();
    }

    [Theory]
    [InlineData("500")]
    [InlineData("rede")]
    public async Task Compras_falha_ao_listar_mostra_aviso_limpa_a_lista_e_recarga_bem_sucedida_o_remove(string falha)
    {
        var cartaoId = await CartaoAsync();
        await CriarCompraAsync(cartaoId, "Mercado de abril", 300.00m, "2031-04");
        await AbrirComprasAsync();
        await FiltrarEEsperarAsync(FiltroDeCompras, "compras", "2031-04");
        await Expect(Item(ListaDeCompras, "Mercado de abril")).ToContainTextAsync("R$ 300,00");
        var marco = ListaDoMes("compras", "2031-03");
        await FalharListagemAsync(marco, falha);

        // Março falha: aparece o aviso e a lista de abril some (nem lista, nem "nenhuma compra").
        await FiltroDeCompras.FillAsync("2031-03");
        await Expect(Alerta).ToHaveTextAsync("Não foi possível carregar as compras");
        await Expect(CardDaLista).ToHaveAttributeAsync("aria-busy", "false");
        await Expect(Lista(ListaDeCompras)).ToHaveCountAsync(0);
        await Expect(Page.GetByText("Mercado de abril")).ToHaveCountAsync(0);
        await Expect(Page.GetByText("Nenhuma compra com estes filtros.")).ToHaveCountAsync(0);

        // A API volta: salvar recarrega a lista com sucesso e o aviso some.
        await Page.UnrouteAsync(marco);
        await PreencherCompraAsync("Padaria de março", "10,00", "2031-03");
        await Botao("Adicionar compra").ClickAsync();
        await Expect(Item(ListaDeCompras, "Padaria de março")).ToContainTextAsync("R$ 10,00");
        await Expect(Item(ListaDeCompras, "Padaria de março")).ToContainTextAsync("fatura vence 17/03/2031");
        await Expect(Lista(ListaDeCompras).GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        await Expect(Alerta).ToHaveCountAsync(0);
    }

    // ---------------- Receitas (já descartava respostas antigas; passou a usar o mesmo hook) ----------------

    private const string ListaDeReceitas = "Lista de receitas";
    private ILocator FiltroDeReceitas => Page.GetByLabel("Mês", new() { Exact = true });

    private async Task AbrirReceitasAsync()
    {
        await Botao("Receitas").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Receitas", Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Salário" })).ToHaveCountAsync(1);
        await Expect(CardDaLista).ToHaveAttributeAsync("aria-busy", "false");
    }

    [Fact]
    public async Task Receitas_recarga_atrasada_depois_de_salvar_nao_sobrescreve_o_mes_escolhido_depois()
    {
        await CriarAsync("receitas", new { descricao = "Salário de abril", categoriaId = Salario, valor = 5000.00m, data = "2031-04-05" });
        await AbrirReceitasAsync();
        await FiltrarEEsperarAsync(FiltroDeReceitas, "receitas", "2031-03");

        var recargaDeMarco = await RotaSegurada.SegurarAsync(Page, ListaDoMes("receitas", "2031-03"));
        await Page.GetByLabel("Descrição").FillAsync("Freela de março");
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Salário" });
        await Page.GetByLabel("Valor (R$)").FillAsync("10,00");
        await Page.GetByLabel("Data", new() { Exact = true }).FillAsync("2031-03-10");
        await Botao("Adicionar receita").ClickAsync();
        await recargaDeMarco.Chegou;
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");

        await FiltroDeReceitas.FillAsync("2031-04");
        await Expect(Item(ListaDeReceitas, "Salário de abril")).ToContainTextAsync("R$ 5.000,00");

        await recargaDeMarco.LiberarAsync();
        await Expect(Item(ListaDeReceitas, "Salário de abril")).ToBeVisibleAsync();
        await Expect(Item(ListaDeReceitas, "Freela de março")).ToHaveCountAsync(0);
        await Expect(Lista(ListaDeReceitas).GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        await Expect(Alerta).ToHaveCountAsync(0);

        await FiltroDeReceitas.FillAsync("2031-03");
        await Expect(Item(ListaDeReceitas, "Freela de março")).ToContainTextAsync("R$ 10,00");
        SemErrosNoConsole();
    }

    [Fact]
    public async Task Receitas_trocar_o_mes_duas_vezes_rapido_mostra_a_ultima_escolha()
    {
        await CriarAsync("receitas", new { descricao = "Bônus de março", categoriaId = Salario, valor = 700.00m, data = "2031-03-10" });
        await CriarAsync("receitas", new { descricao = "Salário de abril", categoriaId = Salario, valor = 5000.00m, data = "2031-04-05" });
        await CriarAsync("receitas", new { descricao = "Salário de maio", categoriaId = Salario, valor = 5100.00m, data = "2031-05-05" });
        await AbrirReceitasAsync();

        var marco = await RotaSegurada.SegurarAsync(Page, ListaDoMes("receitas", "2031-03"));
        var abril = await RotaSegurada.SegurarAsync(Page, ListaDoMes("receitas", "2031-04"));
        await FiltroDeReceitas.FillAsync("2031-03");
        await FiltroDeReceitas.FillAsync("2031-04");
        await FiltroDeReceitas.FillAsync("2031-05");
        await Expect(Item(ListaDeReceitas, "Salário de maio")).ToBeVisibleAsync();

        await abril.LiberarAsync();
        await marco.LiberarAsync();
        await Expect(FiltroDeReceitas).ToHaveValueAsync("2031-05");
        await Expect(Item(ListaDeReceitas, "Salário de maio")).ToContainTextAsync("R$ 5.100,00");
        await Expect(Lista(ListaDeReceitas).GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        await Expect(CardDaLista).ToHaveAttributeAsync("aria-busy", "false");
        await Expect(Alerta).ToHaveCountAsync(0);
        SemErrosNoConsole();
    }
}
