using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

/// <summary>
/// Compra parcelada pela tela "Compras no cartão" (US08). O cartão é criado pela API na sessão do navegador;
/// a compra e o ajuste, pela tela. Valores e vencimentos esperados escritos à mão.
/// </summary>
public class ComprasParceladasTests : PageTest
{
    private const string Url = ContasDeTeste.Url;
    private const string Senha = "Senha@123";
    private const string Fuso = "America/Sao_Paulo";

    /// <summary>Hoje no fuso do navegador (fixado em São Paulo), para navegar até o mês certo no saldo.</summary>
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(Fuso)));

    private ILocator Lista => Page.GetByRole(AriaRole.List, new() { Name = "Lista de compras" });
    private ILocator Alerta => Page.GetByRole(AriaRole.Alert);
    private ILocator SeletorDeCartao => Page.GetByLabel(new Regex("^Cartão"));
    private ILocator Botao(string nome) => Page.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });

    private ILocator Item(string descricao) =>
        Lista.Locator("> li").Filter(new() { Has = Page.GetByText(descricao, new() { Exact = true }) });

    private ILocator Parcelas(string descricao) =>
        Page.GetByRole(AriaRole.List, new() { Name = $"Parcelas de {descricao}", Exact = true });

    private ILocator Parcela(string descricao, int numero) =>
        Parcelas(descricao).GetByRole(AriaRole.Listitem).Nth(numero - 1);

    public override BrowserNewContextOptions ContextOptions() => new() { TimezoneId = Fuso, Locale = "pt-BR" };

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

    private async Task CartaoAsync(string nome, int fechamento, int vencimento)
    {
        var r = await Page.APIRequest.PostAsync($"{Url}/cartoes",
            new() { DataObject = new { nome, diaFechamento = fechamento, diaVencimento = vencimento } });
        Assert.True(r.Ok, await r.TextAsync());
    }

    private async Task AbrirComprasAsync()
    {
        await Botao("Compras no cartão").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Compras no cartão" })).ToBeVisibleAsync();
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Alimentação" })).ToHaveCountAsync(1);
    }

    private async Task PreencherAsync(string descricao, string valor, string dataCompra, string cartao, string parcelas)
    {
        await Page.GetByLabel("Descrição").FillAsync(descricao);
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Alimentação" });
        await Page.GetByLabel("Valor (R$)").FillAsync(valor);
        await Page.GetByLabel("Parcelas", new() { Exact = true }).FillAsync(parcelas);
        await Page.GetByLabel("Data da compra").FillAsync(dataCompra);
        await SeletorDeCartao.SelectOptionAsync(new SelectOptionValue { Label = cartao });
    }

    private async Task IrParaOMesDoSaldoAsync(int ano, int mes, string nome)
    {
        await Botao("Início").ClickAsync();
        var diferenca = (ano * 12 + mes) - (Hoje.Year * 12 + Hoje.Month);
        for (var i = 0; i < Math.Abs(diferenca); i++)
            await Botao(diferenca > 0 ? "Próximo mês" : "Mês anterior").ClickAsync();
        await Expect(Page.GetByTestId("mes-do-saldo")).ToHaveTextAsync(nome);
    }

    [Fact]
    public async Task Campo_parcelas_comeca_com_1()
    {
        await AbrirComprasAsync();

        await Expect(Page.GetByLabel("Parcelas", new() { Exact = true })).ToHaveValueAsync("1");
    }

    [Fact]
    public async Task Cria_compra_parcelada_ajusta_uma_parcela_e_ve_a_fatura_no_saldo_do_mes_seguinte()
    {
        await CartaoAsync("Nubank", 10, 17);
        await AbrirComprasAsync();

        // R$ 250,00 em 3x no cartão (10, 17), compra em 09/12/2026: 83,34 / 83,33 / 83,33,
        // vencendo em 17/12/2026, 17/01/2027 e 17/02/2027.
        await PreencherAsync("Geladeira", "250,00", "2026-12-09", "Nubank", "3");
        await Botao("Adicionar compra").ClickAsync();

        await Expect(Item("Geladeira")).ToContainTextAsync("R$ 250,00");
        await Expect(Item("Geladeira").GetByTestId("quantidade-parcelas")).ToHaveTextAsync("3x");
        await Expect(Item("Geladeira").GetByTestId("valor-parcela-principal")).ToHaveTextAsync("R$ 83,34");
        await Expect(Item("Geladeira")).ToContainTextAsync("fatura vence 17/12/2026");
        await Expect(Alerta).ToHaveCountAsync(0);
        await Expect(Page.GetByLabel("Parcelas", new() { Exact = true })).ToHaveValueAsync("1");

        await Botao("Ver parcelas de Geladeira").ClickAsync();
        await Expect(Parcelas("Geladeira").GetByRole(AriaRole.Listitem)).ToHaveCountAsync(3);
        await Expect(Parcela("Geladeira", 1)).ToContainTextAsync("Parcela 1/3 · vence 17/12/2026 · R$ 83,34");
        await Expect(Parcela("Geladeira", 2)).ToContainTextAsync("Parcela 2/3 · vence 17/01/2027 · R$ 83,33");
        await Expect(Parcela("Geladeira", 3)).ToContainTextAsync("Parcela 3/3 · vence 17/02/2027 · R$ 83,33");

        // Ajusta a 1ª para 100,00: a diferença sai das seguintes, 75,00 cada (100 + 75 + 75 = 250).
        await Botao("Ajustar valor da parcela 1 de Geladeira").ClickAsync();
        await Page.GetByLabel("Novo valor da parcela 1 (R$)").FillAsync("100,00");
        await Botao("Confirmar ajuste").ClickAsync();

        await Expect(Parcela("Geladeira", 1)).ToContainTextAsync("R$ 100,00");
        await Expect(Parcela("Geladeira", 2)).ToContainTextAsync("R$ 75,00");
        await Expect(Parcela("Geladeira", 3)).ToContainTextAsync("R$ 75,00");
        await Expect(Item("Geladeira").GetByTestId("valor-parcela-principal")).ToHaveTextAsync("R$ 100,00");
        await Expect(Item("Geladeira")).ToContainTextAsync("R$ 250,00"); // a soma continua igual ao total
        await Expect(Alerta).ToHaveCountAsync(0);

        // Janeiro de 2027 recebe só a 2ª parcela, já ajustada.
        await IrParaOMesDoSaldoAsync(2027, 1, "janeiro de 2027");
        await Expect(Page.GetByTestId("faturas-cartao")).ToHaveTextAsync("R$ 75,00");
        await Expect(Page.GetByTestId("saldo-projetado")).ToHaveTextAsync("-R$ 75,00 (negativo)");
    }

    [Fact]
    public async Task Ultima_parcela_tem_o_botao_ajustar_valor_desabilitado()
    {
        await CartaoAsync("Nubank", 10, 17);
        await AbrirComprasAsync();
        await PreencherAsync("Sofá", "250,00", "2026-12-09", "Nubank", "3");
        await Botao("Adicionar compra").ClickAsync();
        await Botao("Ver parcelas de Sofá").ClickAsync();

        await Expect(Botao("Ajustar valor da parcela 1 de Sofá")).ToBeEnabledAsync();
        await Expect(Botao("Ajustar valor da parcela 2 de Sofá")).ToBeEnabledAsync();
        await Expect(Botao("Ajustar valor da parcela 3 de Sofá")).ToBeDisabledAsync();
        await Expect(Parcela("Sofá", 3)).ToContainTextAsync("Esta parcela recebe a diferença dos ajustes das anteriores.");
        await Expect(Parcela("Sofá", 1)).Not.ToContainTextAsync("recebe a diferença");
    }

    [Fact]
    public async Task Ajuste_que_deixaria_a_seguinte_negativa_mostra_a_mensagem_da_regra()
    {
        await CartaoAsync("Nubank", 10, 17);
        await AbrirComprasAsync();
        await PreencherAsync("Mesa", "250,00", "2026-12-09", "Nubank", "3");
        await Botao("Adicionar compra").ClickAsync();
        await Botao("Ver parcelas de Mesa").ClickAsync();

        await Botao("Ajustar valor da parcela 2 de Mesa").ClickAsync();
        await Page.GetByLabel("Novo valor da parcela 2 (R$)").FillAsync("250,00");
        await Botao("Confirmar ajuste").ClickAsync();

        await Expect(Alerta).ToHaveTextAsync("Com esse valor, alguma das parcelas seguintes ficaria abaixo de R$ 0,01.");
        await Expect(Parcela("Mesa", 2)).ToContainTextAsync("R$ 83,33");
        await Expect(Parcela("Mesa", 3)).ToContainTextAsync("R$ 83,33");
    }

    [Fact]
    public async Task Valor_que_nao_cabe_nas_parcelas_mostra_a_mensagem_da_regra()
    {
        await CartaoAsync("Nubank", 10, 17);
        await AbrirComprasAsync();

        await PreencherAsync("Bala", "0,05", "2026-12-09", "Nubank", "6");
        await Botao("Adicionar compra").ClickAsync();

        await Expect(Alerta).ToHaveTextAsync(
            "O valor não dá para dividir nesse número de parcelas: cada parcela precisa ser de pelo menos R$ 0,01.");
        await Expect(Page.GetByText("Nenhuma compra cadastrada.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Numero_de_parcelas_acima_de_48_mostra_a_mensagem_da_regra()
    {
        await CartaoAsync("Nubank", 10, 17);
        await AbrirComprasAsync();

        await PreencherAsync("Carro", "50000,00", "2026-12-09", "Nubank", "49");
        await Botao("Adicionar compra").ClickAsync();

        await Expect(Alerta).ToHaveTextAsync("O número de parcelas vai de 1 a 48.");
    }

    [Fact]
    public async Task Editar_o_numero_de_parcelas_mostra_as_novas_parcelas()
    {
        await CartaoAsync("Nubank", 10, 17);
        await AbrirComprasAsync();
        await PreencherAsync("Notebook", "300,00", "2026-12-09", "Nubank", "3");
        await Botao("Adicionar compra").ClickAsync();
        await Expect(Item("Notebook").GetByTestId("quantidade-parcelas")).ToHaveTextAsync("3x");

        await Botao("Editar Notebook").ClickAsync();
        await Expect(Page.GetByLabel("Parcelas", new() { Exact = true })).ToHaveValueAsync("3");
        await Page.GetByLabel("Parcelas", new() { Exact = true }).FillAsync("2");
        await Botao("Salvar alterações").ClickAsync();

        await Expect(Item("Notebook").GetByTestId("quantidade-parcelas")).ToHaveTextAsync("2x");
        await Expect(Item("Notebook").GetByTestId("valor-parcela-principal")).ToHaveTextAsync("R$ 150,00");
        await Botao("Ver parcelas de Notebook").ClickAsync();
        await Expect(Parcelas("Notebook").GetByRole(AriaRole.Listitem)).ToHaveCountAsync(2);
        await Expect(Parcela("Notebook", 2)).ToContainTextAsync("Parcela 2/2 · vence 17/01/2027 · R$ 150,00");
    }

    [Fact]
    public async Task Compra_a_vista_nao_mostra_parcelas()
    {
        await CartaoAsync("Nubank", 10, 17);
        await AbrirComprasAsync();
        await PreencherAsync("Pão", "12,00", "2026-12-09", "Nubank", "1");
        await Botao("Adicionar compra").ClickAsync();

        await Expect(Item("Pão")).ToContainTextAsync("R$ 12,00");
        await Expect(Item("Pão").GetByTestId("quantidade-parcelas")).ToHaveCountAsync(0);
        await Expect(Botao("Ver parcelas de Pão")).ToHaveCountAsync(0);
        // Sem lista de parcelas, a compra à vista não tem como ser ajustada pela tela.
        await Expect(Item("Pão").GetByRole(AriaRole.Button, new() { Name = "Ajustar valor", Exact = false })).ToHaveCountAsync(0);
    }
}
