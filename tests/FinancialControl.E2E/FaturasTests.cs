using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

/// <summary>
/// Tela "Faturas" (US09). Cartão e compra são criados pela API de apoio, na sessão do navegador.
/// </summary>
/// <remarks>
/// Os E2E não controlam o relógio da API (ela usa a hora real do servidor; só o fuso do navegador é fixado).
/// Por isso as datas são escolhidas relativas a hoje, para a fatura ficar Fechada em qualquer dia do ano:
/// o cartão fecha no dia de hoje e vence no dia 1, e a compra é de ontem. Assim a fatura do mês que vem fecha
/// hoje (Fechada) e a do mês seguinte ainda está Aberta. Risco: se o teste cruzar a meia-noite, "hoje" muda
/// no meio dele.
/// </remarks>
public class FaturasTests : PageTest
{
    private const string Url = ContasDeTeste.Url;
    private const string Senha = "Senha@123";
    private const string Fuso = "America/Sao_Paulo";
    private const string NomeDoCartao = "Cartão Faturas";

    private static readonly string[] NomesDosMeses = ["janeiro", "fevereiro", "março", "abril", "maio", "junho",
        "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"];

    /// <summary>Hoje no fuso do navegador (fixado em São Paulo), o mesmo que a API usa.</summary>
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(Fuso)));

    private static readonly DateOnly MesQueVem = new DateOnly(Hoje.Year, Hoje.Month, 1).AddMonths(1);

    private ILocator Alerta => Page.GetByRole(AriaRole.Alert);
    private ILocator Botao(string nome) => Page.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });
    private ILocator Fatura => Page.GetByRole(AriaRole.Article, new() { Name = $"Fatura {NomeDoCartao}", Exact = true });
    private ILocator BotaoNaFatura(string nome) =>
        Fatura.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });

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

    private static string NomeDoMes(DateOnly d) => $"{NomesDosMeses[d.Month - 1]} de {d.Year}";

    private static string Data(DateOnly d) => d.ToString("dd/MM/yyyy");

    /// <summary>
    /// Cartão que fecha hoje e vence no dia 1, com uma compra de 250,00 em 3x feita ontem: as parcelas
    /// (83,34 / 83,33 / 83,33) vencem no dia 1 dos três meses seguintes. A fatura do mês que vem fecha hoje.
    /// </summary>
    private async Task CartaoECompraAsync()
    {
        var cartao = await Page.APIRequest.PostAsync($"{Url}/cartoes",
            new() { DataObject = new { nome = NomeDoCartao, diaFechamento = Hoje.Day, diaVencimento = 1 } });
        Assert.True(cartao.Ok, await cartao.TextAsync());
        var cartaoId = (await cartao.JsonAsync())!.Value.GetProperty("id").GetString();

        var compra = await Page.APIRequest.PostAsync($"{Url}/compras", new()
        {
            DataObject = new
            {
                descricao = "Geladeira",
                categoriaId = "0b6f4b3e-0001-4c3a-9a10-000000000004", // Alimentação (categoria padrão)
                valor = 250.00m,
                dataCompra = Hoje.AddDays(-1).ToString("yyyy-MM-dd"),
                cartaoId,
                quantidadeParcelas = 3,
            },
        });
        Assert.True(compra.Ok, await compra.TextAsync());
    }

    private async Task AbrirFaturasNoMesAsync(DateOnly mes)
    {
        await Botao("Faturas").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Faturas", Exact = true })).ToBeVisibleAsync();
        var diferenca = (mes.Year * 12 + mes.Month) - (Hoje.Year * 12 + Hoje.Month);
        for (var i = 0; i < diferenca; i++) await Botao("Próximo mês").ClickAsync();
        await Expect(Page.GetByTestId("mes-das-faturas")).ToHaveTextAsync(NomeDoMes(mes));
    }

    private async Task<ILocator> RealizadoNoInicioAsync(DateOnly mes)
    {
        await Botao("Início").ClickAsync();
        var diferenca = (mes.Year * 12 + mes.Month) - (Hoje.Year * 12 + Hoje.Month);
        for (var i = 0; i < diferenca; i++) await Botao("Próximo mês").ClickAsync();
        await Expect(Page.GetByTestId("mes-do-saldo")).ToHaveTextAsync(NomeDoMes(mes));
        return Page.GetByTestId("saldo-realizado");
    }

    [Fact]
    public async Task Mes_sem_compras_mostra_que_nao_ha_faturas()
    {
        await AbrirFaturasNoMesAsync(Hoje);

        await Expect(Page.GetByText("Nenhuma fatura de cartão neste mês.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Paga_a_fatura_fechada_ve_o_realizado_diminuir_e_desfaz()
    {
        await CartaoECompraAsync();

        // Antes de pagar, o realizado do mês da fatura é zero (não há receitas nem despesas).
        await Expect(await RealizadoNoInicioAsync(MesQueVem)).ToHaveTextAsync("R$ 0,00");

        await AbrirFaturasNoMesAsync(MesQueVem);
        await Expect(Fatura.GetByTestId("situacao-fatura")).ToHaveTextAsync("Fechada");
        await Expect(Fatura.GetByTestId("valor-fatura")).ToHaveTextAsync("R$ 83,34");
        await Expect(Fatura.GetByTestId("fechamento-fatura")).ToHaveTextAsync(Data(Hoje));
        await Expect(Fatura.GetByTestId("vencimento-fatura")).ToHaveTextAsync(Data(MesQueVem));

        await BotaoNaFatura("Ver parcelas").ClickAsync();
        var parcelas = Page.GetByRole(AriaRole.List, new() { Name = $"Parcelas da fatura {NomeDoCartao}" });
        await Expect(parcelas.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        await Expect(parcelas.GetByRole(AriaRole.Listitem)).ToHaveTextAsync(
            $"Geladeira · parcela 1/3 · comprada em {Data(Hoje.AddDays(-1))} · R$ 83,34");

        // Pagar: a data vem preenchida com hoje.
        await BotaoNaFatura("Pagar fatura").ClickAsync();
        await Expect(Fatura.GetByLabel("Data do pagamento")).ToHaveValueAsync(Hoje.ToString("yyyy-MM-dd"));
        await BotaoNaFatura("Confirmar pagamento de R$ 83,34").ClickAsync();

        await Expect(Fatura.GetByTestId("situacao-fatura")).ToHaveTextAsync("Paga");
        await Expect(Fatura.GetByTestId("pagamento-fatura")).ToHaveTextAsync(Data(Hoje));
        await Expect(BotaoNaFatura("Pagar fatura")).ToBeDisabledAsync();
        await Expect(Fatura).ToContainTextAsync($"Fatura paga em {Data(Hoje)}.");
        await Expect(Alerta).ToHaveCountAsync(0);

        // No Início, o realizado do mês da fatura diminui o valor pago; o projetado não muda.
        var realizado = await RealizadoNoInicioAsync(MesQueVem);
        await Expect(realizado).ToHaveTextAsync("-R$ 83,34 (negativo)");
        await Expect(Page.GetByTestId("faturas-pagas")).ToHaveTextAsync("R$ 83,34");
        await Expect(Page.GetByTestId("saldo-projetado")).ToHaveTextAsync("-R$ 83,34 (negativo)");

        // Desfazer: a fatura volta a Fechada e o realizado volta a zero.
        await AbrirFaturasNoMesAsync(MesQueVem);
        await BotaoNaFatura("Desfazer pagamento").ClickAsync();
        await Expect(Fatura.GetByTestId("situacao-fatura")).ToHaveTextAsync("Fechada");
        await Expect(BotaoNaFatura("Pagar fatura")).ToBeEnabledAsync();
        await Expect(BotaoNaFatura("Desfazer pagamento")).ToHaveCountAsync(0);

        await Expect(await RealizadoNoInicioAsync(MesQueVem)).ToHaveTextAsync("R$ 0,00");
        await Expect(Page.GetByTestId("faturas-pagas")).ToHaveTextAsync("R$ 0,00");
    }

    [Fact]
    public async Task Fatura_aberta_tem_o_botao_pagar_desabilitado_com_explicacao()
    {
        await CartaoECompraAsync();
        var daquiADoisMeses = MesQueVem.AddMonths(1);

        await AbrirFaturasNoMesAsync(daquiADoisMeses);

        await Expect(Fatura.GetByTestId("situacao-fatura")).ToHaveTextAsync("Aberta");
        await Expect(Fatura.GetByTestId("valor-fatura")).ToHaveTextAsync("R$ 83,33");
        await Expect(BotaoNaFatura("Pagar fatura")).ToBeDisabledAsync();
        await Expect(Fatura).ToContainTextAsync("Fatura aberta: ainda recebe compras.");
        await Expect(BotaoNaFatura("Desfazer pagamento")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Compra_com_ajuste_manual_para_fatura_paga_mostra_a_mensagem_da_regra()
    {
        await CartaoECompraAsync();
        await AbrirFaturasNoMesAsync(MesQueVem);
        await BotaoNaFatura("Pagar fatura").ClickAsync();
        await BotaoNaFatura("Confirmar pagamento de R$ 83,34").ClickAsync();
        await Expect(Fatura.GetByTestId("situacao-fatura")).ToHaveTextAsync("Paga");

        await Botao("Compras no cartão").ClickAsync();
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Alimentação" })).ToHaveCountAsync(1);
        await Page.GetByLabel("Descrição").FillAsync("Livro");
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Alimentação" });
        await Page.GetByLabel("Valor (R$)").FillAsync("40,00");
        await Page.GetByLabel(new System.Text.RegularExpressions.Regex("^Cartão")).SelectOptionAsync(new SelectOptionValue { Label = NomeDoCartao });
        await Page.GetByLabel("Mês da fatura (opcional)").FillAsync(MesQueVem.ToString("yyyy-MM"));
        await Botao("Adicionar compra").ClickAsync();

        await Expect(Alerta).ToHaveTextAsync(
            "Uma parcela desta compra cairia numa fatura já paga deste cartão. Escolha outro mês da fatura " +
            "ou desfaça o pagamento dessa fatura antes. " +
            $"A próxima fatura em aberto vence em {Data(MesQueVem.AddMonths(1))}.");
    }
}
