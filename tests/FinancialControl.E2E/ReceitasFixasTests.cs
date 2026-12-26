using System.Globalization;
using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

/// <summary>
/// Receita fixa (US11 parte 2) pela tela "Recorrências": "Último dia útil" com mês de referência "Mês seguinte".
/// A ocorrência aparece em Receitas com o selo "Recorrente", recebê-la muda o saldo do mês de referência no Início,
/// editar a recorrência muda só as futuras e excluir mantém o histórico.
/// </summary>
/// <remarks>
/// Os E2E não controlam o relógio da API (só o fuso do navegador é fixado em São Paulo), então as datas são
/// relativas a hoje. A recorrência começa hoje; o teste usa só as ocorrências do mês que vem (A) e do outro (B),
/// que são sempre futuras: o último dia útil do mês que vem é depois de hoje, seja qual for o dia de hoje. Com
/// "Mês seguinte", A conta no mês daqui a 2 meses e B no mês daqui a 3. A ocorrência deste mês (que pode nem
/// existir, se o último dia útil já passou) tem referência no mês que vem e não interfere.
/// </remarks>
public class ReceitasFixasTests : PageTest
{
    private const string Url = ContasDeTeste.Url;
    private const string Senha = "Senha@123";
    private const string Fuso = "America/Sao_Paulo";
    private const string Descricao = "Salário fixo";

    private static readonly string[] NomesDosMeses = ["janeiro", "fevereiro", "março", "abril", "maio", "junho",
        "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"];

    /// <summary>Hoje no fuso do navegador (fixado em São Paulo), o mesmo que a tela envia para a API.</summary>
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(Fuso)));

    private static readonly DateOnly MesQueVem = new DateOnly(Hoje.Year, Hoje.Month, 1).AddMonths(1);

    /// <summary>Ocorrência A: último dia útil do mês que vem; referência no mês seguinte a ele.</summary>
    private static readonly DateOnly DataA = UltimoDiaUtil(MesQueVem);
    private static readonly DateOnly ReferenciaA = MesQueVem.AddMonths(1);

    /// <summary>Ocorrência B: último dia útil do mês depois do que vem; referência no mês seguinte a ele.</summary>
    private static readonly DateOnly DataB = UltimoDiaUtil(MesQueVem.AddMonths(1));
    private static readonly DateOnly ReferenciaB = MesQueVem.AddMonths(2);

    private ILocator Alerta => Page.GetByRole(AriaRole.Alert);
    private ILocator Botao(string nome) => Page.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });
    private ILocator FiltroMes => Page.GetByLabel("Mês", new() { Exact = true });

    private ILocator ItemNa(string lista, string descricao) =>
        Page.GetByRole(AriaRole.List, new() { Name = lista }).GetByRole(AriaRole.Listitem)
            .Filter(new() { Has = Page.GetByText(descricao, new() { Exact = true }) });

    /// <summary>Último dia do mês que não é sábado nem domingo (a regra que a API aplica; sem feriados).</summary>
    private static DateOnly UltimoDiaUtil(DateOnly qualquerDiaDoMes)
    {
        var data = new DateOnly(qualquerDiaDoMes.Year, qualquerDiaDoMes.Month, 1).AddMonths(1).AddDays(-1);
        while (data.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) data = data.AddDays(-1);
        return data;
    }

    private static string Mes(DateOnly d) => d.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    private static string MesBr(DateOnly d) => d.ToString("MM/yyyy", CultureInfo.InvariantCulture);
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

    private async Task CriarSalarioFixoAsync()
    {
        await Botao("Recorrências").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Recorrências", Exact = true })).ToBeVisibleAsync();
        await Page.GetByLabel("Tipo").SelectOptionAsync(new SelectOptionValue { Label = "Receita" });
        // As categorias do seletor passam a ser as de receita.
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Salário" })).ToHaveCountAsync(1);
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Moradia" })).ToHaveCountAsync(0);
        await Page.GetByLabel("Descrição").FillAsync(Descricao);
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Salário" });
        await Page.GetByLabel("Valor (R$)").FillAsync("3000,00");
        await Page.GetByLabel("Quando cai").SelectOptionAsync(new SelectOptionValue { Label = "Último dia útil" });
        await Expect(Page.GetByLabel("Dia do mês")).ToHaveCountAsync(0);
        await Page.GetByLabel("Mês de referência").SelectOptionAsync(new SelectOptionValue { Label = "Mês seguinte" });
        await Botao("Adicionar recorrência").ClickAsync();

        await Expect(Alerta).ToHaveCountAsync(0);
        var item = ItemNa("Lista de recorrências", Descricao);
        await Expect(item).ToHaveCountAsync(1);
        await Expect(item.GetByTestId("tipo-recorrencia")).ToHaveTextAsync("Receita");
        await Expect(item.GetByTestId("regra-do-dia")).ToHaveTextAsync("último dia útil");
        await Expect(item.GetByTestId("mes-de-referencia")).ToHaveTextAsync("referência: mês seguinte");
        await Expect(item).ToContainTextAsync("R$ 3.000,00");
    }

    private async Task AbrirReceitasNoMesAsync(DateOnly mes)
    {
        await Botao("Receitas").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Receitas", Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Salário" })).ToHaveCountAsync(1);
        await FiltroMes.FillAsync(Mes(mes));
    }

    /// <summary>Abre o Início no mês da referência A (daqui a 2 meses).</summary>
    private async Task AbrirSaldoDaReferenciaAAsync()
    {
        await Botao("Início").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Saldo do mês" })).ToBeVisibleAsync();
        await Botao("Próximo mês").ClickAsync();
        await Botao("Próximo mês").ClickAsync();
        await Expect(Page.GetByTestId("mes-do-saldo")).ToHaveTextAsync(NomeDoMes(ReferenciaA));
    }

    [Fact]
    public async Task Receita_fixa_no_ultimo_dia_util_com_mes_seguinte_aparece_recebe_edita_e_exclui()
    {
        await CriarSalarioFixoAsync();

        // Receitas do mês da referência A: a ocorrência A, prevista, com o selo e a data do último dia útil.
        await AbrirReceitasNoMesAsync(ReferenciaA);
        var a = ItemNa("Lista de receitas", Descricao);
        await Expect(a).ToHaveCountAsync(1);
        await Expect(a.GetByTestId("selo-recorrente")).ToHaveTextAsync("Recorrente");
        await Expect(a).ToContainTextAsync(Br(DataA));
        await Expect(a).ToContainTextAsync($"Referência: {MesBr(ReferenciaA)}");
        await Expect(a).ToContainTextAsync("R$ 3.000,00");
        await Expect(a).ToContainTextAsync("Prevista");

        // Antes de receber: no Início, o mês de referência A tem 3.000,00 previstos e nada recebido.
        await AbrirSaldoDaReferenciaAAsync();
        await Expect(Page.GetByTestId("receitas-previstas")).ToHaveTextAsync("R$ 3.000,00");
        await Expect(Page.GetByTestId("receitas-recebidas")).ToHaveTextAsync("R$ 0,00");

        // Marca A como recebida pela tela de Receitas.
        await AbrirReceitasNoMesAsync(ReferenciaA);
        await ItemNa("Lista de receitas", Descricao).GetByRole(AriaRole.Button, new() { Name = $"Editar {Descricao}" }).ClickAsync();
        await Page.GetByLabel("Status").SelectOptionAsync("Recebida");
        await Botao("Salvar alterações").ClickAsync();
        await Expect(Alerta).ToHaveCountAsync(0);
        await Expect(ItemNa("Lista de receitas", Descricao)).ToContainTextAsync("Recebida");

        // Depois de receber: o saldo do mês de referência muda.
        await AbrirSaldoDaReferenciaAAsync();
        await Expect(Page.GetByTestId("receitas-previstas")).ToHaveTextAsync("R$ 0,00");
        await Expect(Page.GetByTestId("receitas-recebidas")).ToHaveTextAsync("R$ 3.000,00");
        await Expect(Page.GetByTestId("total-receitas")).ToHaveTextAsync("R$ 3.000,00");

        // Edita a recorrência para 3.200,00: a recebida (A) fica; a futura não recebida (B) muda.
        await Botao("Recorrências").ClickAsync();
        await ItemNa("Lista de recorrências", Descricao).GetByRole(AriaRole.Button, new() { Name = $"Editar {Descricao}" }).ClickAsync();
        await Expect(Page.GetByLabel("Quando cai")).ToHaveValueAsync("UltimoDiaUtil");
        await Expect(Page.GetByLabel("Mês de referência")).ToHaveValueAsync("MesSeguinte");
        await Page.GetByLabel("Valor (R$)").FillAsync("3200,00");
        await Botao("Salvar alterações").ClickAsync();
        await Expect(Alerta).ToHaveCountAsync(0);
        await Expect(ItemNa("Lista de recorrências", Descricao)).ToContainTextAsync("R$ 3.200,00");

        await AbrirReceitasNoMesAsync(ReferenciaA);
        await Expect(ItemNa("Lista de receitas", Descricao)).ToContainTextAsync("R$ 3.000,00");
        await Expect(ItemNa("Lista de receitas", Descricao)).ToContainTextAsync("Recebida");
        await FiltroMes.FillAsync(Mes(ReferenciaB));
        var b = ItemNa("Lista de receitas", Descricao);
        await Expect(b).ToContainTextAsync("R$ 3.200,00");
        await Expect(b).ToContainTextAsync(Br(DataB));
        await Expect(b).ToContainTextAsync("Prevista");
        await Expect(b.GetByTestId("selo-recorrente")).ToHaveTextAsync("Recorrente");

        // Exclui a recorrência: a recebida fica no histórico, sem o selo; a futura (B) some.
        await Botao("Recorrências").ClickAsync();
        await ItemNa("Lista de recorrências", Descricao).GetByRole(AriaRole.Button, new() { Name = $"Excluir {Descricao}" }).ClickAsync();
        await Page.GetByRole(AriaRole.Group, new() { Name = $"Exclusão de {Descricao}" })
            .GetByRole(AriaRole.Button, new() { Name = "Confirmar exclusão" }).ClickAsync();
        await Expect(Page.GetByText("Nenhuma recorrência cadastrada.")).ToBeVisibleAsync();

        await AbrirReceitasNoMesAsync(ReferenciaA);
        var historico = ItemNa("Lista de receitas", Descricao);
        await Expect(historico).ToContainTextAsync("R$ 3.000,00");
        await Expect(historico).ToContainTextAsync("Recebida");
        await Expect(historico.GetByTestId("selo-recorrente")).ToHaveCountAsync(0);
        await FiltroMes.FillAsync(Mes(ReferenciaB));
        await Expect(Page.GetByText("Nenhuma receita neste mês.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Excluir_uma_ocorrencia_de_receita_fixa_sozinha_mostra_a_mensagem_da_regra()
    {
        await CriarSalarioFixoAsync();

        await AbrirReceitasNoMesAsync(ReferenciaA);
        await Page.GetByRole(AriaRole.Button, new() { Name = $"Excluir {Descricao}" }).ClickAsync();

        await Expect(Alerta).ToHaveTextAsync("Exclua ou edite a recorrência.");
        await Expect(ItemNa("Lista de receitas", Descricao)).ToHaveCountAsync(1);
    }
}
