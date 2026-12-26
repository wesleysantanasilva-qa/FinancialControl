using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

/// <summary>
/// Tela "Compras no cartão". Os cartões são criados pela API na sessão do navegador; as compras, pela tela.
/// As datas das compras são fixas e já passadas, com o vencimento esperado escrito à mão.
/// </summary>
public class ComprasTests : PageTest
{
    private const string Url = ContasDeTeste.Url;
    private const string Senha = "Senha@123";
    private const string Fuso = "America/Sao_Paulo";

    /// <summary>Hoje no fuso do navegador (fixado em São Paulo), o mesmo que a tela envia para a API.</summary>
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(Fuso)));

    private ILocator Lista => Page.GetByRole(AriaRole.List, new() { Name = "Lista de compras" });
    private ILocator Alerta => Page.GetByRole(AriaRole.Alert);
    // Âncora no início: o nome do rótulo inclui o texto das opções, e "Filtrar por cartão" também tem "cartão".
    private ILocator SeletorDeCartao => Page.GetByLabel(new Regex("^Cartão"));
    private ILocator Botao(string nome) => Page.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });

    private ILocator Item(string descricao) =>
        Lista.GetByRole(AriaRole.Listitem).Filter(new() { Has = Page.GetByText(descricao, new() { Exact = true }) });

    private static string Iso(DateOnly data) => data.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public override BrowserNewContextOptions ContextOptions() => new() { TimezoneId = Fuso, Locale = "pt-BR" };

    /// <summary>Cria um usuário novo pelo admin e entra.</summary>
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
    }

    private async Task<string> CartaoAsync(string nome, int fechamento, int vencimento)
    {
        var r = await Page.APIRequest.PostAsync($"{Url}/cartoes",
            new() { DataObject = new { nome, diaFechamento = fechamento, diaVencimento = vencimento } });
        Assert.True(r.Ok, await r.TextAsync());
        return (await r.JsonAsync())!.Value.GetProperty("id").GetString()!;
    }

    private async Task AbrirComprasAsync()
    {
        await Botao("Compras no cartão").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Compras no cartão" })).ToBeVisibleAsync();
        // Espera categorias e cartões carregarem antes de preencher.
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Alimentação" })).ToHaveCountAsync(1);
    }

    private async Task RecarregarAsync()
    {
        await Page.ReloadAsync();
        await AbrirComprasAsync();
    }

    private async Task PreencherAsync(string descricao, string valor, string dataCompra, string cartao)
    {
        await Page.GetByLabel("Descrição").FillAsync(descricao);
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Alimentação" });
        await Page.GetByLabel("Valor (R$)").FillAsync(valor);
        await Page.GetByLabel("Data da compra").FillAsync(dataCompra);
        await SeletorDeCartao.SelectOptionAsync(new SelectOptionValue { Label = cartao });
    }

    private async Task AdicionarAsync(string descricao, string valor, string dataCompra, string cartao)
    {
        await PreencherAsync(descricao, valor, dataCompra, cartao);
        await Botao("Adicionar compra").ClickAsync();
        await Expect(Item(descricao)).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Lanca_compra_e_ve_o_vencimento_da_fatura_calculado()
    {
        await CartaoAsync("Nubank", 10, 17);
        await AbrirComprasAsync();

        // Cartão (10, 17), compra em 09/12/2026: antes do fechamento, vence em 17/12/2026.
        await AdicionarAsync("Supermercado", "250,00", "2026-12-09", "Nubank");

        await Expect(Item("Supermercado")).ToContainTextAsync("R$ 250,00");
        await Expect(Item("Supermercado")).ToContainTextAsync("Nubank");
        await Expect(Item("Supermercado")).ToContainTextAsync("comprada em 09/12/2026");
        await Expect(Item("Supermercado")).ToContainTextAsync("fatura vence 17/12/2026");
        await Expect(Item("Supermercado")).Not.ToContainTextAsync("ajuste manual");
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");
        await Expect(Alerta).ToHaveCountAsync(0);

        await RecarregarAsync();
        await Expect(Item("Supermercado")).ToContainTextAsync("fatura vence 17/12/2026");
    }

    [Fact]
    public async Task Compra_no_dia_do_fechamento_vai_para_a_fatura_seguinte()
    {
        await CartaoAsync("Inter", 25, 5);
        await AbrirComprasAsync();

        // Cartão (25, 5), compra em 25/12/2026: fecha em janeiro, vence em 05/02/2027.
        await AdicionarAsync("Presente", "80,00", "2026-12-25", "Inter");

        await Expect(Item("Presente")).ToContainTextAsync("fatura vence 05/02/2027");
    }

    [Fact]
    public async Task Ajuste_manual_do_mes_da_fatura()
    {
        await CartaoAsync("Nubank", 10, 17);
        await AbrirComprasAsync();

        await PreencherAsync("Viagem", "1200,00", "2026-12-09", "Nubank");
        await Page.GetByLabel("Mês da fatura (opcional)").FillAsync("2027-03");
        await Botao("Adicionar compra").ClickAsync();

        await Expect(Item("Viagem")).ToContainTextAsync("fatura vence 17/03/2027 (ajuste manual)");
    }

    [Fact]
    public async Task Edita_compra_e_a_fatura_e_recalculada()
    {
        await CartaoAsync("Nubank", 10, 17);
        await AbrirComprasAsync();
        await AdicionarAsync("Farmácia", "45,90", "2026-12-09", "Nubank");

        await Botao("Editar Farmácia").ClickAsync();
        await Expect(Page.GetByLabel("Valor (R$)")).ToHaveValueAsync("45,9");
        await Page.GetByLabel("Descrição").FillAsync("Farmácia do mês");
        await Page.GetByLabel("Valor (R$)").FillAsync("60,00");
        // 10/12/2026 é o dia do fechamento: vai para a fatura de 17/01/2027.
        await Page.GetByLabel("Data da compra").FillAsync("2026-12-10");
        await Botao("Salvar alterações").ClickAsync();

        await Expect(Item("Farmácia do mês")).ToContainTextAsync("R$ 60,00");
        await Expect(Item("Farmácia do mês")).ToContainTextAsync("fatura vence 17/01/2027");
        await Expect(Item("Farmácia")).ToHaveCountAsync(0);
        await Expect(Botao("Adicionar compra")).ToBeVisibleAsync();

        await RecarregarAsync();
        await Expect(Item("Farmácia do mês")).ToContainTextAsync("fatura vence 17/01/2027");
    }

    [Fact]
    public async Task Exclui_compra()
    {
        await CartaoAsync("Nubank", 10, 17);
        await AbrirComprasAsync();
        await AdicionarAsync("Cinema", "35,00", "2026-12-09", "Nubank");
        await AdicionarAsync("Livraria", "70,00", "2026-12-09", "Nubank");

        await Botao("Excluir Cinema").ClickAsync();

        await Expect(Item("Cinema")).ToHaveCountAsync(0);
        await Expect(Item("Livraria")).ToBeVisibleAsync();
        await RecarregarAsync();
        await Expect(Item("Cinema")).ToHaveCountAsync(0);
        await Expect(Lista.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Cartao_inativo_nao_aparece_no_seletor()
    {
        await CartaoAsync("Ativo", 10, 17);
        var inativo = await CartaoAsync("Antigo", 5, 15);
        var r = await Page.APIRequest.PostAsync($"{Url}/cartoes/{inativo}/inativar");
        Assert.True(r.Ok, await r.TextAsync());

        await AbrirComprasAsync();

        await Expect(SeletorDeCartao.Locator("option", new() { HasText = "Ativo" })).ToHaveCountAsync(1);
        await Expect(SeletorDeCartao.Locator("option", new() { HasText = "Antigo" })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Data_futura_e_recusada()
    {
        await CartaoAsync("Nubank", 10, 17);
        await AbrirComprasAsync();

        await PreencherAsync("Compra adiantada", "10,00", Iso(Hoje.AddDays(1)), "Nubank");
        await Botao("Adicionar compra").ClickAsync();

        await Expect(Alerta).ToHaveTextAsync("A data da compra não pode ser futura.");
        await Expect(Page.GetByText("Nenhuma compra cadastrada.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Compra_aparece_como_fatura_de_cartao_no_saldo_do_mes_do_vencimento()
    {
        await CartaoAsync("Nubank", 10, 17);
        await AbrirComprasAsync();
        await AdicionarAsync("Supermercado", "250,00", "2026-12-09", "Nubank"); // vence 17/12/2026

        await Botao("Início").ClickAsync();
        // Volta da tela inicial (mês atual) até dezembro de 2026.
        var meses = (Hoje.Year * 12 + Hoje.Month) - (2026 * 12 + 12);
        for (var i = 0; i < meses; i++) await Botao("Mês anterior").ClickAsync();

        await Expect(Page.GetByTestId("mes-do-saldo")).ToHaveTextAsync("dezembro de 2026");
        await Expect(Page.GetByTestId("faturas-cartao")).ToHaveTextAsync("R$ 250,00");
        await Expect(Page.GetByTestId("total-despesas")).ToHaveTextAsync("R$ 0,00");
        await Expect(Page.GetByTestId("saldo-projetado")).ToHaveTextAsync("-R$ 250,00 (negativo)");
        await Expect(Page.GetByTestId("saldo-realizado")).ToHaveTextAsync("R$ 0,00");
    }

    /// <summary>A lista sem filtro (/compras sem parâmetros), a da carga inicial da tela.</summary>
    private static bool ListaSemFiltro(string url)
    {
        var uri = new Uri(url);
        return uri.AbsolutePath == "/compras" && uri.Query == "";
    }

    [Fact]
    public async Task Resposta_atrasada_da_lista_sem_filtro_nao_sobrescreve_a_lista_filtrada()
    {
        // Cartão (10, 17): a compra de 05/11/2026 vence 17/11/2026 e a de 05/12/2026 vence 17/12/2026.
        var cartaoId = await CartaoAsync("Nubank", 10, 17);
        foreach (var (descricao, data) in new[] { ("Café", "2026-11-05"), ("Pão", "2026-12-05") })
        {
            var compra = await Page.APIRequest.PostAsync($"{Url}/compras", new()
            {
                DataObject = new
                {
                    descricao, categoriaId = "0b6f4b3e-0001-4c3a-9a10-000000000004", valor = 10.00m,
                    dataCompra = data, cartaoId,
                },
            });
            Assert.True(compra.Ok, await compra.TextAsync());
        }
        // A carga inicial (sem filtro) só responde 1,5 s depois: chega depois da busca filtrada pelo mês.
        await Page.RouteAsync(ListaSemFiltro, async rota =>
        {
            await Task.Delay(1500);
            await rota.ContinueAsync();
        });
        var cargaInicial = Page.WaitForResponseAsync(r => ListaSemFiltro(r.Url));

        await AbrirComprasAsync();
        await Page.GetByLabel("Mês da fatura", new() { Exact = true }).FillAsync("2026-11");
        await Expect(Item("Café")).ToHaveCountAsync(1);
        await cargaInicial;
        await Page.WaitForTimeoutAsync(500); // tempo para a resposta atrasada ser (ou não) aplicada na tela

        await Expect(Item("Café")).ToHaveCountAsync(1);
        await Expect(Item("Pão")).ToHaveCountAsync(0);
        await Expect(Lista.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
    }
}
