using System.Globalization;
using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

/// <summary>
/// Tela "Recorrências" (US11 parte 1): despesa fixa e compra recorrente no cartão criadas pela tela, com as
/// ocorrências nas listas (selo "Recorrente"), na fatura, na edição e na exclusão.
/// </summary>
/// <remarks>
/// Os E2E não controlam o relógio da API (ela usa a hora real; só o fuso do navegador é fixado). Por isso as
/// recorrências começam hoje, no dia de hoje: a ocorrência deste mês é a de hoje (não muda ao editar e fica ao
/// excluir) e a do mês que vem é futura. O cartão fecha no dia 1 e vence no dia 10: qualquer compra entra na
/// fatura do mês seguinte, que vence no dia 10, seja qual for o dia de hoje. Risco: se o teste cruzar a
/// meia-noite, "hoje" muda no meio dele (a ocorrência de hoje passaria a ser do passado, o que não muda o esperado).
/// </remarks>
public class RecorrenciasTests : PageTest
{
    private const string Url = ContasDeTeste.Url;
    private const string Senha = "Senha@123";
    private const string Fuso = "America/Sao_Paulo";
    private const string NomeDoCartao = "Cartão Assinaturas";

    private static readonly string[] NomesDosMeses = ["janeiro", "fevereiro", "março", "abril", "maio", "junho",
        "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"];

    /// <summary>Hoje no fuso do navegador (fixado em São Paulo), o mesmo que a tela envia para a API.</summary>
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(Fuso)));

    private static readonly DateOnly MesQueVem = new DateOnly(Hoje.Year, Hoje.Month, 1).AddMonths(1);

    private ILocator Alerta => Page.GetByRole(AriaRole.Alert);
    private ILocator Botao(string nome) => Page.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });
    private ILocator ListaDeRecorrencias => Page.GetByRole(AriaRole.List, new() { Name = "Lista de recorrências" });

    private ILocator ItemNa(string lista, string descricao) =>
        Page.GetByRole(AriaRole.List, new() { Name = lista }).GetByRole(AriaRole.Listitem)
            .Filter(new() { Has = Page.GetByText(descricao, new() { Exact = true }) });

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Mes(DateOnly d) => d.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    private static string Br(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    private static string NomeDoMes(DateOnly d) => $"{NomesDosMeses[d.Month - 1]} de {d.Year}";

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

    private async Task CriarCartaoAsync()
    {
        var cartao = await Page.APIRequest.PostAsync($"{Url}/cartoes",
            new() { DataObject = new { nome = NomeDoCartao, diaFechamento = 1, diaVencimento = 10 } });
        Assert.True(cartao.Ok, await cartao.TextAsync());
    }

    private async Task AbrirRecorrenciasAsync()
    {
        await Botao("Recorrências").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Recorrências", Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Moradia" })).ToHaveCountAsync(1);
    }

    /// <summary>Preenche e envia o formulário de nova recorrência, começando hoje, no dia de hoje.</summary>
    private async Task CriarRecorrenciaAsync(string tipo, string descricao, string categoria, string valor)
    {
        await AbrirRecorrenciasAsync();
        await Page.GetByLabel("Tipo").SelectOptionAsync(new SelectOptionValue { Label = tipo });
        await Page.GetByLabel("Descrição").FillAsync(descricao);
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = categoria });
        await Page.GetByLabel("Valor (R$)").FillAsync(valor);
        await Page.GetByLabel("Dia do mês").FillAsync(Hoje.Day.ToString(CultureInfo.InvariantCulture));
        if (tipo == "Compra no cartão")
        {
            var cartao = Page.GetByLabel(new System.Text.RegularExpressions.Regex("^Cartão"));
            await Expect(cartao.Locator("option", new() { HasText = NomeDoCartao })).ToHaveCountAsync(1);
            await cartao.SelectOptionAsync(new SelectOptionValue { Label = NomeDoCartao });
        }
        await Expect(Page.GetByLabel("Início")).ToHaveValueAsync(Iso(Hoje));
        await Botao("Adicionar recorrência").ClickAsync();

        await Expect(Alerta).ToHaveCountAsync(0);
        await Expect(ItemNa("Lista de recorrências", descricao)).ToHaveCountAsync(1);
    }

    private async Task AbrirDespesasNoMesAsync(DateOnly mes)
    {
        await Botao("Despesas").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Despesas", Exact = true })).ToBeVisibleAsync();
        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync(Mes(mes));
    }

    [Fact]
    public async Task Cria_despesa_fixa_e_compra_recorrente_e_ve_as_ocorrencias_com_selo_e_na_fatura()
    {
        await CriarCartaoAsync();

        await CriarRecorrenciaAsync("Despesa", "Internet", "Moradia", "100,00");
        await CriarRecorrenciaAsync("Compra no cartão", "Streaming", "Lazer", "39,90");

        var internet = ItemNa("Lista de recorrências", "Internet");
        await Expect(internet.GetByTestId("tipo-recorrencia")).ToHaveTextAsync("Despesa");
        await Expect(internet).ToContainTextAsync("R$ 100,00");
        await Expect(internet).ToContainTextAsync($"dia {Hoje.Day}");
        await Expect(internet.GetByTestId("proxima-ocorrencia")).ToHaveTextAsync(Br(Hoje));
        await Expect(internet).ToContainTextAsync("sem fim");
        var streaming = ItemNa("Lista de recorrências", "Streaming");
        await Expect(streaming.GetByTestId("tipo-recorrencia")).ToHaveTextAsync("Compra no cartão");
        await Expect(streaming).ToContainTextAsync(NomeDoCartao);
        await Expect(streaming).ToContainTextAsync("R$ 39,90");

        // Despesas do mês: a ocorrência de hoje, pendente, com o selo.
        await AbrirDespesasNoMesAsync(Hoje);
        var despesa = ItemNa("Lista de despesas", "Internet");
        await Expect(despesa).ToHaveCountAsync(1);
        await Expect(despesa.GetByTestId("selo-recorrente")).ToHaveTextAsync("Recorrente");
        await Expect(despesa).ToContainTextAsync($"vence {Br(Hoje)}");
        await Expect(despesa).ToContainTextAsync("Pendente");

        // Compras: a ocorrência de hoje entra na fatura do mês que vem (vence dia 10).
        await Botao("Compras no cartão").ClickAsync();
        await Page.GetByLabel("Mês da fatura", new() { Exact = true }).FillAsync(Mes(MesQueVem));
        var compra = ItemNa("Lista de compras", "Streaming");
        await Expect(compra).ToHaveCountAsync(1);
        await Expect(compra.GetByTestId("selo-recorrente")).ToHaveTextAsync("Recorrente");
        await Expect(compra).ToContainTextAsync($"comprada em {Br(Hoje)}");
        await Expect(compra).ToContainTextAsync($"fatura vence {Br(MesQueVem.AddDays(9))}");

        // Fatura do mês que vem inclui o valor.
        await Botao("Faturas").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Faturas", Exact = true })).ToBeVisibleAsync();
        await Botao("Próximo mês").ClickAsync();
        await Expect(Page.GetByTestId("mes-das-faturas")).ToHaveTextAsync(NomeDoMes(MesQueVem));
        var fatura = Page.GetByRole(AriaRole.Article, new() { Name = $"Fatura {NomeDoCartao}", Exact = true });
        await Expect(fatura.GetByTestId("valor-fatura")).ToHaveTextAsync("R$ 39,90");
    }

    [Fact]
    public async Task Editar_o_valor_da_recorrencia_muda_so_as_ocorrencias_futuras()
    {
        await CriarRecorrenciaAsync("Despesa", "Internet", "Moradia", "100,00");

        await ItemNa("Lista de recorrências", "Internet").GetByRole(AriaRole.Button, new() { Name = "Editar Internet" }).ClickAsync();
        await Expect(Page.GetByText("As alterações valem só para as ocorrências futuras.", new() { Exact = false })).ToBeVisibleAsync();
        await Expect(Page.GetByLabel("Tipo")).ToBeDisabledAsync();
        await Expect(Page.GetByLabel("Início")).ToBeDisabledAsync();
        await Page.GetByLabel("Valor (R$)").FillAsync("120,00");
        await Botao("Salvar alterações").ClickAsync();
        await Expect(Alerta).ToHaveCountAsync(0);
        await Expect(ItemNa("Lista de recorrências", "Internet")).ToContainTextAsync("R$ 120,00");

        // A de hoje não muda; a do mês que vem (futura) passa a 120,00.
        await AbrirDespesasNoMesAsync(Hoje);
        await Expect(ItemNa("Lista de despesas", "Internet")).ToContainTextAsync("R$ 100,00");
        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync(Mes(MesQueVem));
        var futura = ItemNa("Lista de despesas", "Internet");
        await Expect(futura).ToContainTextAsync("R$ 120,00");
        await Expect(futura.GetByTestId("selo-recorrente")).ToHaveTextAsync("Recorrente");
    }

    [Fact]
    public async Task Excluir_a_recorrencia_pede_confirmacao_e_mantem_o_historico()
    {
        await CriarCartaoAsync();
        await CriarRecorrenciaAsync("Despesa", "Internet", "Moradia", "100,00");
        await CriarRecorrenciaAsync("Compra no cartão", "Streaming", "Lazer", "39,90");

        // O DELETE responde 1 s depois, para a confirmação da segunda ser aberta antes de a primeira terminar.
        await Page.RouteAsync("**/recorrencias/*", async rota =>
        {
            if (rota.Request.Method == "DELETE") await Task.Delay(1000);
            await rota.ContinueAsync();
        });
        await ItemNa("Lista de recorrências", "Internet").GetByRole(AriaRole.Button, new() { Name = "Excluir Internet" }).ClickAsync();
        var confirmacao = Page.GetByRole(AriaRole.Group, new() { Name = "Exclusão de Internet" });
        await Expect(confirmacao).ToContainTextAsync(
            "As ocorrências de hoje e do passado ficam no histórico como lançamentos normais; as futuras são removidas.");
        await confirmacao.GetByRole(AriaRole.Button, new() { Name = "Confirmar exclusão" }).ClickAsync();
        // Abre a confirmação da segunda logo em seguida, sem esperar a primeira exclusão terminar: a resposta da
        // primeira não pode fechar a confirmação da segunda.
        await ItemNa("Lista de recorrências", "Streaming").GetByRole(AriaRole.Button, new() { Name = "Excluir Streaming" }).ClickAsync();
        await Expect(ItemNa("Lista de recorrências", "Internet")).ToHaveCountAsync(0); // a primeira terminou
        await Page.GetByRole(AriaRole.Group, new() { Name = "Exclusão de Streaming" })
            .GetByRole(AriaRole.Button, new() { Name = "Confirmar exclusão" }).ClickAsync();
        await Expect(Page.GetByText("Nenhuma recorrência cadastrada.")).ToBeVisibleAsync();

        // A despesa de hoje fica, sem o selo; a do mês que vem some.
        await AbrirDespesasNoMesAsync(Hoje);
        var despesa = ItemNa("Lista de despesas", "Internet");
        await Expect(despesa).ToContainTextAsync("R$ 100,00");
        await Expect(despesa.GetByTestId("selo-recorrente")).ToHaveCountAsync(0);
        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync(Mes(MesQueVem));
        await Expect(Page.GetByText("Nenhuma despesa neste mês.")).ToBeVisibleAsync();

        // A compra de hoje fica na fatura do mês que vem; a de daqui a um mês (fatura seguinte) some.
        await Botao("Compras no cartão").ClickAsync();
        await Page.GetByLabel("Mês da fatura", new() { Exact = true }).FillAsync(Mes(MesQueVem));
        var compra = ItemNa("Lista de compras", "Streaming");
        await Expect(compra).ToContainTextAsync($"comprada em {Br(Hoje)}");
        await Expect(compra.GetByTestId("selo-recorrente")).ToHaveCountAsync(0);
        await Page.GetByLabel("Mês da fatura", new() { Exact = true }).FillAsync(Mes(MesQueVem.AddMonths(1)));
        await Expect(Page.GetByText("Nenhuma compra com estes filtros.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Excluir_uma_ocorrencia_sozinha_mostra_a_mensagem_da_regra()
    {
        await CriarRecorrenciaAsync("Despesa", "Internet", "Moradia", "100,00");

        await AbrirDespesasNoMesAsync(Hoje);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Excluir Internet" }).ClickAsync();

        await Expect(Alerta).ToHaveTextAsync("Exclua ou edite a recorrência.");
        await Expect(ItemNa("Lista de despesas", "Internet")).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Dados_invalidos_mostram_a_mensagem_da_api()
    {
        await AbrirRecorrenciasAsync();
        await Page.GetByLabel("Descrição").FillAsync("Internet");
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Moradia" });
        await Page.GetByLabel("Valor (R$)").FillAsync("100,00");
        await Page.GetByLabel("Dia do mês").FillAsync("32");
        await Botao("Adicionar recorrência").ClickAsync();

        await Expect(Alerta).ToHaveTextAsync("O dia do mês vai de 1 a 31.");
        await Expect(Page.GetByText("Nenhuma recorrência cadastrada.")).ToBeVisibleAsync();
    }
}
