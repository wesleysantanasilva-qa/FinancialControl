using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

/// <summary>Menu retrátil na tela estreita (celular, 390x844). Acima de 900px o menu é lateral e sempre visível.</summary>
public class MenuCelularTests : PageTest
{
    private const string Url = ContasDeTeste.Url;
    private const string Senha = "Senha@123";

    public override BrowserNewContextOptions ContextOptions() =>
        new() { ViewportSize = new() { Width = 390, Height = 844 } };

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        var email = ContasDeTeste.NovoEmail();
        await ContasDeTeste.CriarAsync(Playwright, email, Senha);
        await Page.GotoAsync(Url);
        await Page.GetByLabel("E-mail").FillAsync(email);
        await Page.GetByLabel("Senha", new() { Exact = true }).FillAsync(Senha);
        await Botao("Entrar").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync($"Olá, {email}");
    }

    private ILocator Botao(string nome) => Page.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });

    /// <summary>
    /// O botão da barra do topo, qualquer que seja o nome do momento (Abrir/Fechar menu).
    /// Pelo aria-controls, e não pelo papel, para achar o botão também na tela larga, onde a barra fica escondida.
    /// </summary>
    private ILocator BotaoDoMenu => Page.Locator("button[aria-controls=menu-painel]");

    private async Task<ILocator> PainelAsync()
    {
        var id = await BotaoDoMenu.GetAttributeAsync("aria-controls");
        Assert.False(string.IsNullOrEmpty(id), "O botão do menu precisa de aria-controls.");
        return Page.Locator($"[id='{id}']");
    }

    /// <summary>Item do menu, mesmo quando escondido (para conferir que está escondido).</summary>
    private async Task<ILocator> ItemAsync(string nome) =>
        (await PainelAsync()).GetByRole(AriaRole.Button, new() { Name = nome, Exact = true, IncludeHidden = true });

    private async Task AbrirMenuAsync()
    {
        await Botao("Abrir menu").ClickAsync();
        await Expect(BotaoDoMenu).ToHaveAttributeAsync("aria-expanded", "true");
    }

    private Task<bool> FocoNoPainelAsync() =>
        Page.EvaluateAsync<bool>("() => document.activeElement?.closest('#' + CSS.escape(document.querySelector('button[aria-controls=menu-painel]').getAttribute('aria-controls'))) != null");

    private Task<bool> FocoNoBotaoDoMenuAsync() =>
        Page.EvaluateAsync<bool>("() => document.activeElement === document.querySelector('button[aria-controls=menu-painel]')");

    [Fact]
    public async Task Menu_comeca_fechado_com_itens_invisiveis_e_fora_do_tab()
    {
        await Expect(Botao("Abrir menu")).ToBeVisibleAsync();
        await Expect(BotaoDoMenu).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(await ItemAsync("Despesas")).ToBeHiddenAsync();
        await Expect(await ItemAsync("Início")).ToBeHiddenAsync();
        await Expect(Botao("Sair")).ToHaveCountAsync(0);

        for (var i = 0; i < 15; i++)
        {
            await Page.Keyboard.PressAsync("Tab");
            Assert.False(await FocoNoPainelAsync(), $"O Tab {i + 1} levou o foco para dentro do menu fechado.");
        }
    }

    [Fact]
    public async Task Abrir_menu_mostra_os_itens_e_poe_o_foco_no_primeiro()
    {
        await AbrirMenuAsync();

        await Expect(BotaoDoMenu).ToHaveAccessibleNameAsync("Fechar menu");
        await Expect(Botao("Abrir menu")).ToHaveCountAsync(0);
        await Expect(await ItemAsync("Início")).ToBeFocusedAsync();
        await Expect(await ItemAsync("Início")).ToHaveAttributeAsync("aria-pressed", "true");
        foreach (var nome in new[] { "Categorias", "Receitas", "Despesas", "Cartões", "Compras no cartão", "Faturas", "Recorrências", "Sair", "Alternar tema" })
            await Expect(await ItemAsync(nome)).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Navigation, new() { Name = "Seções" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Escolher_Despesas_navega_e_fecha_o_menu()
    {
        await AbrirMenuAsync();

        await (await ItemAsync("Despesas")).ClickAsync();

        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Despesas", Exact = true })).ToBeVisibleAsync();
        await Expect(BotaoDoMenu).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(BotaoDoMenu).ToHaveAccessibleNameAsync("Abrir menu");
        await Expect(await ItemAsync("Despesas")).ToBeHiddenAsync();

        // Ao reabrir, o item da página atual continua destacado.
        await AbrirMenuAsync();
        await Expect(await ItemAsync("Despesas")).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(await ItemAsync("Início")).ToHaveAttributeAsync("aria-pressed", "false");
    }

    [Fact]
    public async Task Esc_fecha_o_menu_e_devolve_o_foco_ao_botao()
    {
        await AbrirMenuAsync();

        await Page.Keyboard.PressAsync("Escape");

        await Expect(BotaoDoMenu).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(Botao("Abrir menu")).ToBeFocusedAsync();
        await Expect(await ItemAsync("Início")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task Botao_Fechar_menu_fecha_e_mantem_o_foco_no_botao()
    {
        await AbrirMenuAsync();

        await Botao("Fechar menu").ClickAsync();

        await Expect(BotaoDoMenu).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(Botao("Abrir menu")).ToBeFocusedAsync();
    }

    [Fact]
    public async Task Tocar_no_fundo_escurecido_fecha_o_menu()
    {
        await AbrirMenuAsync();

        // O painel ocupa a esquerda; o fundo escurecido aparece na faixa da direita.
        await Page.Mouse.ClickAsync(370, 600);

        await Expect(BotaoDoMenu).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(await ItemAsync("Início")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task Com_o_menu_aberto_o_Tab_nao_sai_do_menu()
    {
        await AbrirMenuAsync();

        for (var i = 0; i < 20; i++)
        {
            await Page.Keyboard.PressAsync("Tab");
            Assert.True(await FocoNoPainelAsync() || await FocoNoBotaoDoMenuAsync(), $"O Tab {i + 1} levou o foco para fora do menu.");
        }
        for (var i = 0; i < 20; i++)
        {
            await Page.Keyboard.PressAsync("Shift+Tab");
            Assert.True(await FocoNoPainelAsync() || await FocoNoBotaoDoMenuAsync(), $"O Shift+Tab {i + 1} levou o foco para fora do menu.");
        }
    }

    [Fact]
    public async Task Com_o_menu_aberto_a_pagina_de_tras_nao_rola()
    {
        await AbrirMenuAsync();
        Assert.Equal("hidden", await Page.EvaluateAsync<string>("() => document.body.style.overflow"));

        await Page.Keyboard.PressAsync("Escape");
        await Expect(BotaoDoMenu).ToHaveAttributeAsync("aria-expanded", "false");
        Assert.Equal("", await Page.EvaluateAsync<string>("() => document.body.style.overflow"));
    }

    [Fact]
    public async Task Voltar_para_a_tela_larga_fecha_o_menu()
    {
        await AbrirMenuAsync();

        await Page.SetViewportSizeAsync(1280, 800);
        await Expect(BotaoDoMenu).ToBeHiddenAsync();
        await Expect(await ItemAsync("Despesas")).ToBeVisibleAsync();

        await Page.SetViewportSizeAsync(390, 844);
        await Expect(BotaoDoMenu).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(await ItemAsync("Despesas")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task Na_tela_larga_os_itens_o_tema_e_o_Sair_aparecem_sem_abrir_nada()
    {
        await Page.SetViewportSizeAsync(1280, 800);

        await Expect(BotaoDoMenu).ToBeHiddenAsync();
        foreach (var nome in new[] { "Início", "Despesas", "Recorrências", "Alternar tema", "Sair" })
            await Expect(Botao(nome)).ToBeVisibleAsync();
        await Botao("Despesas").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Despesas", Exact = true })).ToBeVisibleAsync();
        await Expect(Botao("Despesas")).ToBeVisibleAsync();
    }
}
