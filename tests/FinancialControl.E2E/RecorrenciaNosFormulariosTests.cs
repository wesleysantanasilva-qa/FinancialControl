using System.Globalization;
using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

/// <summary>
/// "Repetir todo mês" nos formulários de Receitas, Despesas e Compras no cartão: o item aparece com o selo
/// "Recorrente", a recorrência aparece na tela de Recorrências (com o cartão e a próxima fatura, na compra) e
/// "Gerenciar recorrência" leva até ela.
/// </summary>
/// <remarks>
/// Os E2E não controlam o relógio da API, então receita e despesa usam o dia 5 ou 10 do mês que vem (sempre futuro)
/// e a compra usa hoje (a compra repetida precisa ser do mês atual). O cartão fecha no dia 1 e vence no dia 10:
/// qualquer compra do mês vai para a fatura que vence no dia 10 do mês que vem, e a ocorrência do mês que vem para a
/// do mês seguinte. "Último dia útil" com data errada usa um mês fixo e distante: 31/08/2030 é sábado, e o último dia
/// útil de agosto de 2030 é sexta, 30/08/2030 (válido enquanto agosto de 2030 for futuro).
/// </remarks>
public class RecorrenciaNosFormulariosTests : PageTest
{
    private const string Url = ContasDeTeste.Url;
    private const string Senha = "Senha@123";
    private const string Fuso = "America/Sao_Paulo";
    private const string NomeDoCartao = "Cartão Recorrente";

    private const string MensagemUltimoDiaUtil =
        "Com \"Último dia útil\", a data deve ser o último dia útil do mês (30/08/2030).";

    private static readonly string[] NomesDosMeses = ["janeiro", "fevereiro", "março", "abril", "maio", "junho",
        "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"];

    /// <summary>Hoje no fuso do navegador (fixado em São Paulo), o mesmo que a tela envia para a API.</summary>
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(Fuso)));

    private static readonly DateOnly MesQueVem = new DateOnly(Hoje.Year, Hoje.Month, 1).AddMonths(1);
    private static readonly DateOnly MesSeguinte = MesQueVem.AddMonths(1);

    private ILocator Alerta => Page.GetByRole(AriaRole.Alert);
    private ILocator Botao(string nome) => Page.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });
    private ILocator Caixa => Page.GetByRole(AriaRole.Checkbox, new() { Name = "Repetir todo mês" });

    private ILocator ItemNa(string lista, string descricao) =>
        Page.GetByRole(AriaRole.List, new() { Name = lista }).GetByRole(AriaRole.Listitem)
            .Filter(new() { Has = Page.GetByText(descricao, new() { Exact = true }) });

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Mes(DateOnly d) => d.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    private static string Br(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    private static string NomeDoMes(DateOnly d) => $"{NomesDosMeses[d.Month - 1]} de {d.Year}";
    private static DateOnly Dia(DateOnly mes, int dia) => new(mes.Year, mes.Month, dia);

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

    private async Task AbrirAsync(string menu, string titulo, string categoria)
    {
        await Botao(menu).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = titulo, Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = categoria })).ToHaveCountAsync(1);
    }

    /// <summary>Gerenciar recorrência: abre Recorrências com o item destacado e focado.</summary>
    private async Task<ILocator> GerenciarAsync(ILocator item, string descricao)
    {
        await item.GetByRole(AriaRole.Button, new() { Name = $"Gerenciar recorrência de {descricao}", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Recorrências", Exact = true })).ToBeVisibleAsync();
        var recorrencia = ItemNa("Lista de recorrências", descricao);
        await Expect(recorrencia).ToHaveCountAsync(1);
        await Expect(recorrencia).ToHaveAttributeAsync("aria-current", "true");
        await Expect(recorrencia).ToBeFocusedAsync();
        return recorrencia;
    }

    // ---- Despesa ----

    [Fact]
    public async Task Despesa_com_repetir_todo_mes_aparece_com_selo_e_na_tela_de_recorrencias()
    {
        var vencimento = Dia(MesQueVem, 10);
        await AbrirAsync("Despesas", "Despesas", "Moradia");
        await Page.GetByLabel("Descrição").FillAsync("Internet fixa");
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Moradia" });
        await Page.GetByLabel("Valor (R$)").FillAsync("120,00");
        await Page.GetByLabel("Vencimento").FillAsync(Iso(vencimento));
        await Expect(Page.GetByLabel("Quando cai")).ToHaveCountAsync(0);
        await Caixa.CheckAsync();
        await Expect(Page.GetByLabel("Quando cai")).ToHaveValueAsync("DiaFixo");
        await Expect(Page.GetByLabel("Repetir até")).ToHaveValueAsync("");
        await Botao("Adicionar despesa").ClickAsync();

        await Expect(Alerta).ToHaveCountAsync(0);
        // O formulário volta ao normal, com a caixa desmarcada.
        await Expect(Caixa).Not.ToBeCheckedAsync();
        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync(Mes(MesQueVem));
        var item = ItemNa("Lista de despesas", "Internet fixa");
        await Expect(item).ToHaveCountAsync(1);
        await Expect(item.GetByTestId("selo-recorrente")).ToHaveTextAsync("Recorrente");
        await Expect(item).ToContainTextAsync($"R$ 120,00 · vence {Br(vencimento)}");
        // A ocorrência seguinte já existe no mês seguinte.
        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync(Mes(MesSeguinte));
        await Expect(item).ToContainTextAsync($"vence {Br(Dia(MesSeguinte, 10))}");

        var recorrencia = await GerenciarAsync(item, "Internet fixa");
        await Expect(recorrencia.GetByTestId("tipo-recorrencia")).ToHaveTextAsync("Despesa");
        await Expect(recorrencia.GetByTestId("regra-do-dia")).ToHaveTextAsync("dia 10");
        await Expect(recorrencia.GetByTestId("proxima-ocorrencia")).ToHaveTextAsync(Br(vencimento));
        await Expect(recorrencia).ToContainTextAsync("R$ 120,00");
    }

    [Fact]
    public async Task Despesa_no_ultimo_dia_util_com_data_errada_mostra_a_data_correta_no_campo()
    {
        await AbrirAsync("Despesas", "Despesas", "Moradia");
        await Page.GetByLabel("Descrição").FillAsync("Condomínio");
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Moradia" });
        await Page.GetByLabel("Valor (R$)").FillAsync("800,00");
        await Page.GetByLabel("Vencimento").FillAsync("2030-08-31");
        await Caixa.CheckAsync();
        await Page.GetByLabel("Quando cai").SelectOptionAsync(new SelectOptionValue { Label = "Último dia útil" });
        // A dica já mostra o último dia útil do mês da data.
        await Expect(Page.GetByLabel("Quando cai")).ToHaveAccessibleDescriptionAsync(
            "A data precisa ser o último dia útil do mês, sem sábado nem domingo (feriados não são considerados): 30/08/2030.");
        await Botao("Adicionar despesa").ClickAsync();

        await Expect(Page.GetByLabel("Vencimento")).ToHaveAccessibleDescriptionAsync(MensagemUltimoDiaUtil);
        await Expect(Page.GetByLabel("Vencimento")).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(Alerta).ToHaveTextAsync(MensagemUltimoDiaUtil);
        // Nada foi gravado.
        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync("2030-08");
        await Expect(Page.GetByText("Nenhuma despesa neste mês.")).ToBeVisibleAsync();

        // Com a data certa, a despesa é criada.
        await Page.GetByLabel("Vencimento").FillAsync("2030-08-30");
        await Botao("Adicionar despesa").ClickAsync();
        await Expect(Alerta).ToHaveCountAsync(0);
        await Expect(ItemNa("Lista de despesas", "Condomínio").GetByTestId("selo-recorrente")).ToHaveTextAsync("Recorrente");
    }

    // ---- Receita ----

    [Fact]
    public async Task Receita_com_repetir_todo_mes_aparece_com_selo_e_na_tela_de_recorrencias()
    {
        var data = Dia(MesQueVem, 5);
        await AbrirAsync("Receitas", "Receitas", "Salário");
        await Page.GetByLabel("Descrição").FillAsync("Salário do mês");
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Salário" });
        await Page.GetByLabel("Valor (R$)").FillAsync("3000,00");
        await Page.GetByLabel("Data", new() { Exact = true }).FillAsync(Iso(data));
        await Caixa.CheckAsync();
        await Page.GetByLabel("Repetir até").FillAsync(Iso(Dia(MesSeguinte, 5)));
        await Botao("Adicionar receita").ClickAsync();

        await Expect(Alerta).ToHaveCountAsync(0);
        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync(Mes(MesQueVem));
        var item = ItemNa("Lista de receitas", "Salário do mês");
        await Expect(item).ToHaveCountAsync(1);
        await Expect(item.GetByTestId("selo-recorrente")).ToHaveTextAsync("Recorrente");
        await Expect(item).ToContainTextAsync($"R$ 3.000,00 · {Br(data)}");
        // Repetir até o dia 5 do mês seguinte: há a do mês seguinte e nenhuma depois.
        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync(Mes(MesSeguinte));
        await Expect(item).ToContainTextAsync(Br(Dia(MesSeguinte, 5)));
        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync(Mes(MesSeguinte.AddMonths(1)));
        await Expect(item).ToHaveCountAsync(0);

        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync(Mes(MesQueVem));
        var recorrencia = await GerenciarAsync(item, "Salário do mês");
        await Expect(recorrencia.GetByTestId("tipo-recorrencia")).ToHaveTextAsync("Receita");
        await Expect(recorrencia.GetByTestId("regra-do-dia")).ToHaveTextAsync("dia 5");
        await Expect(recorrencia.GetByTestId("mes-de-referencia")).ToHaveTextAsync("referência: mesmo mês");
        await Expect(recorrencia).ToContainTextAsync($"termina em {Br(Dia(MesSeguinte, 5))}");
    }

    [Fact]
    public async Task Receita_no_ultimo_dia_util_com_data_errada_mostra_a_data_correta_no_campo()
    {
        await AbrirAsync("Receitas", "Receitas", "Salário");
        await Page.GetByLabel("Descrição").FillAsync("Salário");
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Salário" });
        await Page.GetByLabel("Valor (R$)").FillAsync("3000,00");
        await Page.GetByLabel("Data", new() { Exact = true }).FillAsync("2030-08-31");
        await Caixa.CheckAsync();
        await Page.GetByLabel("Quando cai").SelectOptionAsync(new SelectOptionValue { Label = "Último dia útil" });
        await Botao("Adicionar receita").ClickAsync();

        await Expect(Page.GetByLabel("Data", new() { Exact = true })).ToHaveAccessibleDescriptionAsync(MensagemUltimoDiaUtil);
        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync("2030-08");
        await Expect(Page.GetByText("Nenhuma receita neste mês.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Receita_com_mes_de_referencia_fora_da_regra_mostra_o_erro_no_campo()
    {
        await AbrirAsync("Receitas", "Receitas", "Salário");
        await Page.GetByLabel("Descrição").FillAsync("Bônus");
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Salário" });
        await Page.GetByLabel("Valor (R$)").FillAsync("500,00");
        await Page.GetByLabel("Data", new() { Exact = true }).FillAsync("2030-08-30");
        await Page.GetByLabel("Mês de referência").FillAsync("2030-10");
        await Caixa.CheckAsync();
        await Botao("Adicionar receita").ClickAsync();

        await Expect(Page.GetByLabel("Mês de referência")).ToHaveAccessibleDescriptionAsync(
            "Para repetir todo mês, o mês de referência deve ser o mesmo mês ou o mês seguinte da data.");
    }

    // ---- Compra no cartão ----

    private async Task CartaoAsync()
    {
        var cartao = await Page.APIRequest.PostAsync($"{Url}/cartoes",
            new() { DataObject = new { nome = NomeDoCartao, diaFechamento = 1, diaVencimento = 10 } });
        Assert.True(cartao.Ok, await cartao.TextAsync());
    }

    private async Task AbrirFaturasNoMesAsync(DateOnly mes)
    {
        await Botao("Faturas").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Faturas", Exact = true })).ToBeVisibleAsync();
        // A tela mantém o mês já escolhido ao voltar pelo menu: avança a partir do mês mostrado.
        var mostrado = Page.GetByTestId("mes-das-faturas");
        for (var i = 0; i < 30 && await mostrado.TextContentAsync() != NomeDoMes(mes); i++)
        {
            var antes = await mostrado.TextContentAsync();
            await Botao("Próximo mês").ClickAsync();
            await Expect(mostrado).Not.ToHaveTextAsync(antes!);
        }
        await Expect(mostrado).ToHaveTextAsync(NomeDoMes(mes));
    }

    /// <summary>A compra (ou a ocorrência) aparece no detalhe da fatura do mês, com o selo "Recorrente".</summary>
    private async Task AssertNaFaturaAsync(DateOnly mes)
    {
        await AbrirFaturasNoMesAsync(mes);
        var fatura = Page.GetByRole(AriaRole.Article, new() { Name = $"Fatura {NomeDoCartao}", Exact = true });
        await Expect(fatura.GetByTestId("valor-fatura")).ToHaveTextAsync("R$ 39,90");
        await Expect(fatura.GetByTestId("vencimento-fatura")).ToHaveTextAsync(Br(Dia(mes, 10)));
        await fatura.GetByRole(AriaRole.Button, new() { Name = "Ver parcelas", Exact = true }).ClickAsync();
        var parcela = Page.GetByRole(AriaRole.List, new() { Name = $"Parcelas da fatura {NomeDoCartao}" })
            .GetByRole(AriaRole.Listitem);
        await Expect(parcela).ToHaveCountAsync(1);
        await Expect(parcela).ToContainTextAsync("Streaming fixo");
        await Expect(parcela.GetByTestId("selo-recorrente")).ToHaveTextAsync("Recorrente");
    }

    [Fact]
    public async Task Compra_com_repetir_todo_mes_entra_na_fatura_do_mes_certo_e_a_seguinte_na_do_mes_seguinte()
    {
        await CartaoAsync();
        await AbrirAsync("Compras no cartão", "Compras no cartão", "Lazer");
        // O filtro vem antes de salvar: a lista recarregada depois do POST usa o mês escolhido na hora do clique.
        await Page.GetByLabel("Mês da fatura", new() { Exact = true }).FillAsync(Mes(MesQueVem));
        await Page.GetByLabel("Descrição").FillAsync("Streaming fixo");
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Lazer" });
        await Page.GetByLabel("Valor (R$)").FillAsync("39,90");
        await Page.GetByLabel(new System.Text.RegularExpressions.Regex("^Cartão")).SelectOptionAsync(new SelectOptionValue { Label = NomeDoCartao });
        await Expect(Page.GetByLabel("Data da compra")).ToHaveValueAsync(Iso(Hoje));
        await Caixa.CheckAsync();
        // Compra só repete no dia fixo e à vista: sem "Quando cai" e com as parcelas travadas em 1.
        await Expect(Page.GetByLabel("Quando cai")).ToHaveCountAsync(0);
        await Expect(Page.GetByLabel("Parcelas")).ToBeDisabledAsync();
        await Expect(Page.GetByLabel("Parcelas")).ToHaveValueAsync("1");
        await Botao("Adicionar compra").ClickAsync();

        await Expect(Alerta).ToHaveCountAsync(0);
        await Expect(Caixa).Not.ToBeCheckedAsync();
        var item = ItemNa("Lista de compras", "Streaming fixo");
        await Expect(item).ToHaveCountAsync(1);
        await Expect(item.GetByTestId("selo-recorrente")).ToHaveTextAsync("Recorrente");
        await Expect(item).ToContainTextAsync($"comprada em {Br(Hoje)} · fatura vence {Br(Dia(MesQueVem, 10))}");

        var recorrencia = await GerenciarAsync(item, "Streaming fixo");
        await Expect(recorrencia.GetByTestId("tipo-recorrencia")).ToHaveTextAsync("Compra no cartão");
        await Expect(recorrencia.GetByTestId("cartao-recorrencia")).ToHaveTextAsync(NomeDoCartao);
        // A próxima ocorrência gravada é a de hoje, na fatura que vence no dia 10 do mês que vem.
        await Expect(recorrencia.GetByTestId("proxima-fatura")).ToHaveTextAsync(
            $"próxima fatura vence em {Br(Dia(MesQueVem, 10))}");

        await AssertNaFaturaAsync(MesQueVem);
        await AssertNaFaturaAsync(MesSeguinte);
    }

    [Fact]
    public async Task Compra_parcelada_desabilita_a_caixa_com_a_dica()
    {
        await CartaoAsync();
        await AbrirAsync("Compras no cartão", "Compras no cartão", "Lazer");
        await Expect(Caixa).ToBeEnabledAsync();

        await Page.GetByLabel("Parcelas").FillAsync("3");

        await Expect(Caixa).ToBeDisabledAsync();
        await Expect(Caixa).ToHaveAccessibleDescriptionAsync("Não disponível em compra parcelada");
        await Page.GetByLabel("Parcelas").FillAsync("1");
        await Expect(Caixa).ToBeEnabledAsync();
    }

    [Fact]
    public async Task Na_edicao_nao_aparece_a_caixa_de_repetir()
    {
        await AbrirAsync("Despesas", "Despesas", "Moradia");
        await Page.GetByLabel("Descrição").FillAsync("Luz");
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Moradia" });
        await Page.GetByLabel("Valor (R$)").FillAsync("90,00");
        await Botao("Adicionar despesa").ClickAsync();
        await Expect(Alerta).ToHaveCountAsync(0);

        await ItemNa("Lista de despesas", "Luz").GetByRole(AriaRole.Button, new() { Name = "Editar Luz", Exact = true }).ClickAsync();

        await Expect(Botao("Salvar alterações")).ToBeVisibleAsync();
        await Expect(Caixa).ToHaveCountAsync(0);
        // Despesa avulsa não tem "Gerenciar recorrência".
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Gerenciar recorrência de Luz" })).ToHaveCountAsync(0);
    }
}
