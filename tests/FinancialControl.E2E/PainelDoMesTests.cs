using System.Globalization;
using System.Text.RegularExpressions;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

/// <summary>
/// Painel do mês na tela Início (US12): renda comprometida, vencimentos, comparação com o mês anterior, gastos por
/// categoria e fixo × variável.
/// </summary>
/// <remarks>
/// Os E2E não controlam o relógio da API, então o cenário principal usa meses FUTUROS: o mês principal M é daqui a 3
/// meses e o anterior (M−1), daqui a 2. O Cartão Painel fecha no dia 1 e vence no dia 10: qualquer compra feita hoje
/// cai na fatura que vence no dia 10 do mês que vem. Assim:
/// - Notebook (Educação), 900,00 em 3x feito hoje: parcelas de 300,00 nas faturas de +1, +2 (M−1) e +3 (M).
/// - Streaming (Lazer), 50,00 todo mês a partir de hoje: a ocorrência de cada mês cai na fatura do mês seguinte, então
///   as faturas de M−1 e M têm uma ocorrência de 50,00 cada.
/// Mês M: receitas 4.000,00 + 1.000,00 (previstas); Aluguel 1.500,00 (Moradia, todo mês a partir de M, dia 5);
/// Mercado do mês 600,00 (Alimentação, dia 15); fatura de 350,00 (300 + 50) no dia 10.
///   Consumo 1.500 + 600 + 350 = 2.450,00 = 49% de 5.000,00 (Normal); saldo projetado 2.550,00.
///   Categorias: Moradia 1.500 (61,22%), Alimentação 600 (24,49%), Educação 300 (12,24%), Lazer 50 (2,04%).
///   Fixo: Aluguel 1.500 + Streaming 50 = 1.550,00 (63,27%); variável 900,00 (36,73%).
/// Mês M−1: receita 4.000,00; Viagem 2.200,00 (Lazer, dia 12); fatura de 350,00. Consumo 2.550,00 (63,75%);
///   saldo 1.450,00. Comparação de M: receitas +1.000,00 (+25%); consumo −100,00 (−3,92%); saldo +1.100,00 (+75,86%).
/// Todos os valores esperados foram calculados à mão; só os meses são calculados a partir de hoje.
/// </remarks>
public class PainelDoMesTests : PageTest
{
    private const string Url = ContasDeTeste.Url;
    private const string Senha = "Senha@123";
    private const string Fuso = "America/Sao_Paulo";
    private const string NomeDoCartao = "Cartão Painel";
    private const string AvisoDeFalha = "Não foi possível carregar o planejamento do mês";

    private const string Salario = "0b6f4b3e-0001-4c3a-9a10-000000000001";
    private const string Moradia = "0b6f4b3e-0001-4c3a-9a10-000000000003";
    private const string Alimentacao = "0b6f4b3e-0001-4c3a-9a10-000000000004";
    private const string Lazer = "0b6f4b3e-0001-4c3a-9a10-000000000007";

    private static readonly string[] NomesDosMeses = ["janeiro", "fevereiro", "março", "abril", "maio", "junho",
        "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"];

    /// <summary>Hoje no fuso do navegador (fixado em São Paulo), o mesmo que a tela envia para a API.</summary>
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(Fuso)));

    private static readonly DateOnly MesAtual = new(Hoje.Year, Hoje.Month, 1);
    private static readonly DateOnly MesM = MesAtual.AddMonths(3);
    private static readonly DateOnly MesAnteriorAM = MesAtual.AddMonths(2);

    private readonly List<string> _errosNoConsole = [];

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
        await Expect(Card("renda")).ToHaveAttributeAsync("aria-busy", "false");

        Page.Console += (_, m) => { if (m.Type == "error") _errosNoConsole.Add($"{m.Text} ({m.Location})"); };
        Page.PageError += (_, e) => _errosNoConsole.Add(e);
    }

    // ---------------- Utilitários ----------------

    private ILocator Botao(string nome) => Page.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });
    private ILocator Caixa => Page.GetByRole(AriaRole.Checkbox, new() { Name = "Repetir todo mês" });
    private ILocator Card(string id) => Page.GetByTestId($"card-{id}");
    private ILocator Cards => Page.Locator("[data-testid^='card-']");
    private ILocator Vencimentos =>
        Page.GetByRole(AriaRole.List, new() { Name = "Lista de vencimentos do mês" }).GetByRole(AriaRole.Listitem);
    private ILocator Categorias =>
        Page.GetByRole(AriaRole.List, new() { Name = "Lista de gastos por categoria" }).GetByRole(AriaRole.Listitem);

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Mes(DateOnly d) => d.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    private static string DiaMes(DateOnly d) => d.ToString("dd/MM", CultureInfo.InvariantCulture);
    private static string NomeDoMes(DateOnly d) => $"{NomesDosMeses[d.Month - 1]} de {d.Year}";
    private static DateOnly Dia(DateOnly mes, int dia) => new(mes.Year, mes.Month, dia);

    /// <summary>"dezembro de 2026" vira 01/12/2026.</summary>
    private static DateOnly LerMes(string nome)
    {
        var partes = nome.Trim().ToLowerInvariant().Split(" de ");
        return new DateOnly(int.Parse(partes[1], CultureInfo.InvariantCulture), Array.IndexOf(NomesDosMeses, partes[0]) + 1, 1);
    }

    private static Regex Planejamento(DateOnly mes) => new($@"/planejamento\?mes={Mes(mes)}$");

    private void SemErrosNoConsole() => Assert.True(_errosNoConsole.Count == 0, string.Join(" | ", _errosNoConsole));

    /// <summary>
    /// Abre o Início e avança ou volta do mês mostrado (o atual ao abrir; se o Início já estava aberto, o que estava
    /// na tela) até <paramref name="mes"/>, esperando o painel carregar.
    /// </summary>
    private async Task IrParaAsync(DateOnly mes)
    {
        await Botao("Início").ClickAsync();
        await Expect(Page.GetByTestId("mes-do-saldo")).ToBeVisibleAsync();
        // TextContent, não InnerText: o CSS põe a 1ª letra em maiúscula só na apresentação.
        var mostrado = LerMes(await Page.GetByTestId("mes-do-saldo").TextContentAsync() ?? "");
        var diferenca = (mes.Year * 12 + mes.Month) - (mostrado.Year * 12 + mostrado.Month);
        for (var i = 0; i < Math.Abs(diferenca); i++)
            await Botao(diferenca > 0 ? "Próximo mês" : "Mês anterior").ClickAsync();
        await EsperarMesAsync(mes);
    }

    private async Task EsperarMesAsync(DateOnly mes)
    {
        await Expect(Page.GetByTestId("mes-do-saldo")).ToHaveTextAsync(NomeDoMes(mes));
        await Expect(Card("renda")).ToHaveAttributeAsync("aria-busy", "false");
        await Expect(Page.GetByTestId("renda-percentual")).ToBeVisibleAsync();
    }

    private async Task AbrirAsync(string menu, string titulo, string? categoria = null)
    {
        await Botao(menu).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = titulo, Exact = true })).ToBeVisibleAsync();
        if (categoria is not null)
            await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = categoria })).ToHaveCountAsync(1);
    }

    private async Task NovaReceitaAsync(string descricao, string valor, DateOnly data)
    {
        await Page.GetByLabel("Descrição").FillAsync(descricao);
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Salário" });
        await Page.GetByLabel("Valor (R$)").FillAsync(valor);
        await Page.GetByLabel("Data").FillAsync(Iso(data));
        await Page.GetByLabel("Status").SelectOptionAsync("Prevista");
        await Botao("Adicionar receita").ClickAsync();
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");
    }

    private async Task NovaDespesaAsync(string descricao, string categoria, string valor, DateOnly vencimento,
        bool repetir = false)
    {
        await Page.GetByLabel("Descrição").FillAsync(descricao);
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = categoria });
        await Page.GetByLabel("Valor (R$)").FillAsync(valor);
        await Page.GetByLabel("Vencimento").FillAsync(Iso(vencimento));
        if (repetir) await Caixa.CheckAsync();
        await Botao("Adicionar despesa").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");
    }

    private async Task NovaCompraAsync(string descricao, string categoria, string valor, string parcelas,
        bool repetir = false)
    {
        await Page.GetByLabel("Descrição").FillAsync(descricao);
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = categoria });
        await Page.GetByLabel("Valor (R$)").FillAsync(valor);
        await Page.GetByLabel("Parcelas", new() { Exact = true }).FillAsync(parcelas);
        await Page.GetByLabel("Data da compra").FillAsync(Iso(Hoje));
        await Page.GetByLabel(new Regex("^Cartão")).SelectOptionAsync(new SelectOptionValue { Label = NomeDoCartao });
        if (repetir) await Caixa.CheckAsync();
        await Botao("Adicionar compra").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");
    }

    /// <summary>Monta, pelas telas, o cenário principal descrito no resumo da classe.</summary>
    private async Task CenarioPrincipalPelasTelasAsync()
    {
        await AbrirAsync("Cartões", "Cartões");
        await Page.GetByLabel("Nome do cartão").FillAsync(NomeDoCartao);
        await Page.GetByLabel("Dia de fechamento").FillAsync("1");
        await Page.GetByLabel("Dia de vencimento").FillAsync("10");
        await Botao("Adicionar cartão").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.List, new() { Name = "Lista de cartões" })).ToContainTextAsync(NomeDoCartao);

        await AbrirAsync("Compras no cartão", "Compras no cartão", "Educação");
        await Expect(Page.GetByLabel(new Regex("^Cartão")).Locator("option", new() { HasText = NomeDoCartao }))
            .ToHaveCountAsync(1);
        await NovaCompraAsync("Notebook", "Educação", "900,00", "3");
        await NovaCompraAsync("Streaming", "Lazer", "50,00", "1", repetir: true);

        await AbrirAsync("Receitas", "Receitas", "Salário");
        await NovaReceitaAsync("Salário", "4000,00", Dia(MesM, 5));
        await NovaReceitaAsync("Freela", "1000,00", Dia(MesM, 20));
        await NovaReceitaAsync("Salário anterior", "4000,00", Dia(MesAnteriorAM, 5));

        await AbrirAsync("Despesas", "Despesas", "Moradia");
        await NovaDespesaAsync("Aluguel", "Moradia", "1500,00", Dia(MesM, 5), repetir: true);
        await NovaDespesaAsync("Mercado do mês", "Alimentação", "600,00", Dia(MesM, 15));
        await NovaDespesaAsync("Viagem", "Lazer", "2200,00", Dia(MesAnteriorAM, 12));
    }

    private async Task CriarPelaApiAsync(string caminho, object corpo)
    {
        var r = await Page.APIRequest.PostAsync($"{Url}/{caminho}", new() { DataObject = corpo });
        Assert.True(r.Ok, await r.TextAsync());
    }

    // ---------------- Cenário principal ----------------

    [Fact]
    public async Task Cenario_principal_mostra_os_cinco_cards_troca_de_mes_e_tira_a_despesa_paga_dos_vencimentos()
    {
        await CenarioPrincipalPelasTelasAsync();
        await IrParaAsync(MesM);

        // A) Renda comprometida
        await Expect(Page.GetByTestId("renda-percentual")).ToHaveTextAsync("49%");
        await Expect(Page.GetByTestId("renda-nivel")).ToHaveTextAsync("Normal");
        await Expect(Page.GetByTestId("renda-texto")).ToHaveTextAsync("R$ 2.450,00 de R$ 5.000,00 da renda do mês");
        var barra = Page.GetByRole(AriaRole.Progressbar, new() { Name = "Renda comprometida" });
        await Expect(barra).ToHaveAttributeAsync("aria-valuenow", "49");
        await Expect(barra).ToHaveAttributeAsync("aria-valuemin", "0");
        await Expect(barra).ToHaveAttributeAsync("aria-valuemax", "100");
        await Expect(Page.GetByTestId("investimentos")).ToHaveTextAsync("Investimentos: R$ 0,00 (0%)");

        // B) Vencimentos do mês
        await Expect(Vencimentos).ToHaveCountAsync(3);
        await Expect(Vencimentos.Nth(0)).ToContainTextAsync($"{DiaMes(Dia(MesM, 5))}Aluguel");
        await Expect(Vencimentos.Nth(0)).ToContainTextAsync("DespesaPendente");
        await Expect(Vencimentos.Nth(0)).ToContainTextAsync("R$ 1.500,00");
        await Expect(Vencimentos.Nth(1)).ToContainTextAsync($"{DiaMes(Dia(MesM, 10))}Fatura {NomeDoCartao}");
        await Expect(Vencimentos.Nth(1)).ToContainTextAsync($"Fatura · {NomeDoCartao}Aberta");
        await Expect(Vencimentos.Nth(1)).ToContainTextAsync("R$ 350,00");
        await Expect(Vencimentos.Nth(2)).ToContainTextAsync($"{DiaMes(Dia(MesM, 15))}Mercado do mês");
        await Expect(Vencimentos.Nth(2)).ToContainTextAsync("R$ 600,00");
        await Expect(Page.GetByTestId("vencimentos-total")).ToHaveTextAsync("Total a pagar: R$ 2.450,00");

        // C) Comparação com o mês anterior
        await Expect(Card("comparacao")).ToContainTextAsync($"Em relação a {NomeDoMes(MesAnteriorAM)}");
        await Expect(Page.GetByTestId("comparacao-receitas")).ToHaveTextAsync("ReceitasR$ 5.000,00R$ 1.000,00 a mais (+25%)");
        await Expect(Page.GetByTestId("comparacao-consumo")).ToHaveTextAsync("ConsumoR$ 2.450,00R$ 100,00 a menos (-3,9%)");
        await Expect(Page.GetByTestId("comparacao-saldo")).ToHaveTextAsync("Saldo projetadoR$ 2.550,00R$ 1.100,00 a mais (+75,9%)");
        await Expect(Page.GetByTestId("comparacao-sem-lancamentos")).ToHaveCountAsync(0);

        // D) Gastos por categoria
        await Expect(Categorias).ToHaveTextAsync(
        [
            "MoradiaR$ 1.500,00 (61,2%)",
            "AlimentaçãoR$ 600,00 (24,5%)",
            "EducaçãoR$ 300,00 (12,2%)",
            "LazerR$ 50,00 (2%)",
        ]);

        // E) Fixo × variável
        await Expect(Page.GetByTestId("fixo")).ToHaveTextAsync("Fixo (recorrências): R$ 1.550,00 (63,3%)");
        await Expect(Page.GetByTestId("variavel")).ToHaveTextAsync("Variável (avulsos e parcelados): R$ 900,00 (36,7%)");

        // Trocar de mês atualiza os cards: M−1.
        await Botao("Mês anterior").ClickAsync();
        await EsperarMesAsync(MesAnteriorAM);
        await Expect(Page.GetByTestId("renda-percentual")).ToHaveTextAsync("63,8%"); // 2.550 ÷ 4.000 = 63,75%
        await Expect(Page.GetByTestId("renda-texto")).ToHaveTextAsync("R$ 2.550,00 de R$ 4.000,00 da renda do mês");
        await Expect(Vencimentos).ToHaveCountAsync(2);
        await Expect(Vencimentos.Nth(0)).ToContainTextAsync($"Fatura {NomeDoCartao}");
        await Expect(Vencimentos.Nth(1)).ToContainTextAsync("Viagem");
        await Expect(Page.GetByTestId("vencimentos-total")).ToHaveTextAsync("Total a pagar: R$ 2.550,00");
        await Expect(Page.GetByTestId("fixo")).ToHaveTextAsync("Fixo (recorrências): R$ 50,00 (2%)");          // 1,96%
        await Expect(Page.GetByTestId("variavel")).ToHaveTextAsync("Variável (avulsos e parcelados): R$ 2.500,00 (98%)");

        // Marcar o Mercado do mês como pago o tira dos vencimentos de M (o consumo não muda).
        await AbrirAsync("Despesas", "Despesas", "Moradia");
        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync(Mes(MesM));
        await Page.GetByRole(AriaRole.Button, new() { Name = "Marcar Mercado do mês como paga" }).ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Confirmar pagamento" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Desfazer pagamento de Mercado do mês" })).ToBeVisibleAsync();

        await IrParaAsync(MesM);
        await Expect(Vencimentos).ToHaveCountAsync(2);
        await Expect(Card("vencimentos")).Not.ToContainTextAsync("Mercado do mês");
        await Expect(Page.GetByTestId("vencimentos-total")).ToHaveTextAsync("Total a pagar: R$ 1.850,00");
        await Expect(Page.GetByTestId("renda-percentual")).ToHaveTextAsync("49%");
        SemErrosNoConsole();
    }

    [Fact]
    public async Task Links_dos_vencimentos_abrem_despesas_e_faturas()
    {
        await IrParaAsync(MesAtual);
        await Card("vencimentos").GetByRole(AriaRole.Link, new() { Name = "Ver despesas" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Despesas", Exact = true })).ToBeVisibleAsync();

        await IrParaAsync(MesAtual);
        await Card("vencimentos").GetByRole(AriaRole.Link, new() { Name = "Ver faturas" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Faturas", Exact = true })).ToBeVisibleAsync();
    }

    // ---------------- Mês passado, sem receita, vazio e formatos ----------------

    [Fact]
    public async Task Mes_passado_sem_receita_mostra_a_despesa_atrasada_e_sem_receita_cadastrada()
    {
        var mesPassado = MesAtual.AddMonths(-1);
        await AbrirAsync("Despesas", "Despesas", "Moradia");
        await NovaDespesaAsync("Conta atrasada", "Moradia", "500,00", Dia(mesPassado, 10));

        await IrParaAsync(mesPassado);

        await Expect(Page.GetByTestId("renda-percentual")).ToHaveTextAsync("sem receita cadastrada");
        await Expect(Page.GetByTestId("renda-nivel")).ToHaveCountAsync(0);
        await Expect(Page.GetByRole(AriaRole.Progressbar)).ToHaveCountAsync(0);
        await Expect(Page.GetByTestId("renda-texto")).ToHaveTextAsync("R$ 500,00 de consumo no mês");
        await Expect(Page.GetByTestId("investimentos")).ToHaveTextAsync("Investimentos: R$ 0,00");
        await Expect(Vencimentos).ToHaveCountAsync(1);
        await Expect(Vencimentos.Nth(0)).ToContainTextAsync($"{DiaMes(Dia(mesPassado, 10))}Conta atrasada");
        await Expect(Vencimentos.Nth(0)).ToContainTextAsync("DespesaAtrasada");
        await Expect(Page.GetByTestId("vencimentos-total")).ToHaveTextAsync("Total a pagar: R$ 500,00");
        // Mês anterior vazio: sem percentual (sem base) e o aviso de sem lançamentos.
        await Expect(Page.GetByTestId("comparacao-consumo")).ToHaveTextAsync("ConsumoR$ 500,00R$ 500,00 a mais");
        await Expect(Page.GetByTestId("comparacao-receitas")).ToHaveTextAsync("ReceitasR$ 0,00igual ao mês anterior");
        await Expect(Page.GetByTestId("comparacao-saldo")).ToHaveTextAsync("Saldo projetado-R$ 500,00R$ 500,00 a menos");
        await Expect(Page.GetByTestId("comparacao-sem-lancamentos")).ToHaveTextAsync("Sem lançamentos no mês anterior.");
        await Expect(Categorias).ToHaveTextAsync(["MoradiaR$ 500,00 (100%)"]);
        await Expect(Page.GetByTestId("variavel")).ToHaveTextAsync("Variável (avulsos e parcelados): R$ 500,00 (100%)");

        // Atrasada de mês anterior não aparece no mês atual.
        await IrParaAsync(MesAtual);
        await Expect(Page.GetByTestId("vencimentos-vazio")).ToHaveTextAsync("Nada a pagar neste mês");
    }

    [Fact]
    public async Task Mes_vazio_mostra_as_mensagens_de_vazio_e_percentual_minusculo_aparece_como_menor_que_0_1()
    {
        var vazio = MesAtual.AddMonths(6);
        var minusculo = MesAtual.AddMonths(7);
        await CriarPelaApiAsync("receitas", new { descricao = "Prêmio", categoriaId = Salario, valor = 100000.00m, data = Iso(Dia(minusculo, 5)), status = "Prevista" });
        await CriarPelaApiAsync("despesas", new { descricao = "Café", categoriaId = Alimentacao, valor = 30.00m, vencimento = Iso(Dia(minusculo, 6)) });

        await IrParaAsync(vazio);
        await Expect(Page.GetByTestId("renda-percentual")).ToHaveTextAsync("sem receita cadastrada");
        await Expect(Page.GetByTestId("vencimentos-vazio")).ToHaveTextAsync("Nada a pagar neste mês");
        await Expect(Page.GetByTestId("vencimentos-total")).ToHaveTextAsync("Total a pagar: R$ 0,00");
        await Expect(Page.GetByTestId("categorias-vazio")).ToHaveTextAsync("Sem gastos neste mês");
        await Expect(Page.GetByTestId("fixo-variavel-vazio")).ToHaveTextAsync("Sem gastos neste mês");
        await Expect(Page.GetByTestId("comparacao-sem-lancamentos")).ToBeVisibleAsync();

        // 30 ÷ 100.000 = 0,03%.
        await Botao("Próximo mês").ClickAsync();
        await EsperarMesAsync(minusculo);
        await Expect(Page.GetByTestId("renda-percentual")).ToHaveTextAsync("<0,1%");
        await Expect(Page.GetByTestId("renda-nivel")).ToHaveTextAsync("Normal");
        await Expect(Page.GetByRole(AriaRole.Progressbar, new() { Name = "Renda comprometida" }))
            .ToHaveAttributeAsync("aria-valuenow", "0.03");
        await Expect(Page.GetByTestId("comparacao-receitas")).ToHaveTextAsync("ReceitasR$ 100.000,00R$ 100.000,00 a mais");
    }

    [Fact]
    public async Task Consumo_acima_da_receita_mostra_o_percentual_real_e_limita_a_barra_em_100()
    {
        var mes = MesAtual.AddMonths(8);
        await CriarPelaApiAsync("receitas", new { descricao = "Salário", categoriaId = Salario, valor = 1000.00m, data = Iso(Dia(mes, 5)), status = "Prevista" });
        await CriarPelaApiAsync("despesas", new { descricao = "Reforma", categoriaId = Moradia, valor = 1500.00m, vencimento = Iso(Dia(mes, 6)) });

        await IrParaAsync(mes);

        await Expect(Page.GetByTestId("renda-percentual")).ToHaveTextAsync("150%");
        await Expect(Page.GetByTestId("renda-nivel")).ToHaveTextAsync("Acima da receita");
        await Expect(Page.GetByRole(AriaRole.Progressbar, new() { Name = "Renda comprometida" }))
            .ToHaveAttributeAsync("aria-valuenow", "100");
    }

    // ---------------- Respostas antigas e falhas ----------------

    [Fact]
    public async Task Trocar_de_mes_duas_vezes_rapido_com_a_primeira_resposta_atrasada_mostra_o_ultimo_mes()
    {
        var primeiro = MesAtual.AddMonths(1);
        var segundo = MesAtual.AddMonths(2);
        await CriarPelaApiAsync("receitas", new { descricao = "Primeiro", categoriaId = Salario, valor = 1000.00m, data = Iso(Dia(primeiro, 5)), status = "Prevista" });
        await CriarPelaApiAsync("receitas", new { descricao = "Segundo", categoriaId = Salario, valor = 2000.00m, data = Iso(Dia(segundo, 5)), status = "Prevista" });
        await IrParaAsync(MesAtual);

        var atrasada = await RotaSegurada.SegurarAsync(Page, Planejamento(primeiro));
        await Botao("Próximo mês").ClickAsync();
        await atrasada.Chegou;
        await Botao("Próximo mês").ClickAsync();
        await EsperarMesAsync(segundo);
        await Expect(Page.GetByTestId("renda-texto")).ToHaveTextAsync("R$ 0,00 de R$ 2.000,00 da renda do mês");

        await atrasada.LiberarAsync();
        await Expect(Page.GetByTestId("mes-do-saldo")).ToHaveTextAsync(NomeDoMes(segundo));
        await Expect(Page.GetByTestId("renda-texto")).ToHaveTextAsync("R$ 0,00 de R$ 2.000,00 da renda do mês");
        await Expect(Page.GetByTestId("comparacao-receitas")).ToHaveTextAsync("ReceitasR$ 2.000,00R$ 1.000,00 a mais (+100%)");
        await Expect(Cards.Filter(new() { HasText = AvisoDeFalha })).ToHaveCountAsync(0);
        SemErrosNoConsole();
    }

    [Fact]
    public async Task Falha_ao_carregar_mostra_o_aviso_em_cada_card_sem_derrubar_o_saldo_e_some_na_recarga()
    {
        await IrParaAsync(MesAtual);
        await Page.RouteAsync(new Regex(@"/planejamento\?"), r => r.FulfillAsync(new() { Status = 500 }));

        await Botao("Próximo mês").ClickAsync();
        await Expect(Page.GetByTestId("mes-do-saldo")).ToHaveTextAsync(NomeDoMes(MesAtual.AddMonths(1)));
        await Expect(Cards).ToHaveCountAsync(5);
        await Expect(Cards.Filter(new() { HasText = AvisoDeFalha })).ToHaveCountAsync(5);
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync(AvisoDeFalha);
        await Expect(Page.GetByTestId("saldo-projetado")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("renda-percentual")).ToHaveCountAsync(0);

        await Page.UnrouteAllAsync();
        await Botao("Mês anterior").ClickAsync();
        await EsperarMesAsync(MesAtual);
        await Expect(Cards.Filter(new() { HasText = AvisoDeFalha })).ToHaveCountAsync(0);
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
    }

    // ---------------- Acessibilidade e capturas ----------------

    /// <summary>
    /// axe-core nos cards do painel, nos temas claro e escuro, em desktop e celular (390x844). Com a variável de
    /// ambiente FC_CAPTURAS (uma pasta FORA do repositório), salva uma captura de cada combinação.
    /// </summary>
    [Fact]
    public async Task Cards_do_painel_passam_no_axe_em_tema_claro_e_escuro_no_desktop_e_no_celular()
    {
        // Mesmo cenário principal, criado pela API para o teste ficar rápido (o teste principal usa as telas).
        var cartao = await Page.APIRequest.PostAsync($"{Url}/cartoes",
            new() { DataObject = new { nome = NomeDoCartao, diaFechamento = 1, diaVencimento = 10 } });
        Assert.True(cartao.Ok, await cartao.TextAsync());
        var cartaoId = (await cartao.JsonAsync())!.Value.GetProperty("id").GetString();
        await CriarPelaApiAsync("compras", new { descricao = "Notebook", categoriaId = "0b6f4b3e-0001-4c3a-9a10-000000000008", valor = 900.00m, dataCompra = Iso(Hoje), cartaoId, quantidadeParcelas = 3 });
        await CriarPelaApiAsync("compras", new { descricao = "Streaming", categoriaId = Lazer, valor = 50.00m, dataCompra = Iso(Hoje), cartaoId, quantidadeParcelas = 1, repetirTodoMes = true });
        await CriarPelaApiAsync("receitas", new { descricao = "Salário", categoriaId = Salario, valor = 4000.00m, data = Iso(Dia(MesM, 5)), status = "Prevista" });
        await CriarPelaApiAsync("despesas", new { descricao = "Aluguel", categoriaId = Moradia, valor = 1500.00m, vencimento = Iso(Dia(MesM, 5)), repetirTodoMes = true });
        await CriarPelaApiAsync("despesas", new { descricao = "Mercado do mês", categoriaId = Alimentacao, valor = 600.00m, vencimento = Iso(Dia(MesM, 15)) });
        await CriarPelaApiAsync("despesas", new { descricao = "Viagem", categoriaId = Lazer, valor = 2200.00m, vencimento = Iso(Dia(MesAnteriorAM, 12)) });

        var capturas = Environment.GetEnvironmentVariable("FC_CAPTURAS");
        var violacoes = new List<string>();
        foreach (var (nome, largura, altura) in new[] { ("desktop", 1280, 900), ("celular", 390, 844) })
        {
            await Page.SetViewportSizeAsync(largura, altura);
            foreach (var tema in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await Page.EmulateMediaAsync(new() { ColorScheme = tema });
                // No celular o menu fica fechado: o Início já é a tela aberta.
                if (nome == "celular") await Page.ReloadAsync();
                await IrParaInicioNoMesAsync(MesM, nome == "celular");
                await Expect(Vencimentos).ToHaveCountAsync(3);

                var resultado = await Page.Locator(".painel").RunAxe();
                violacoes.AddRange(resultado.Violations.Select(v =>
                    $"[{nome}/{tema}] {v.Id}: {v.Help} -> {string.Join(", ", v.Nodes.Select(n => n.Target?.ToString()))}"));

                if (!string.IsNullOrWhiteSpace(capturas))
                {
                    Directory.CreateDirectory(capturas);
                    await Page.ScreenshotAsync(new()
                    {
                        Path = Path.Combine(capturas, $"painel-{nome}-{(tema == ColorScheme.Dark ? "escuro" : "claro")}.png"),
                        FullPage = true,
                    });
                }
            }
        }
        Assert.True(violacoes.Count == 0, string.Join(Environment.NewLine, violacoes));
    }

    /// <summary>No celular, o Início é a tela que abre após recarregar; só avança os meses.</summary>
    private async Task IrParaInicioNoMesAsync(DateOnly mes, bool celular)
    {
        if (!celular)
        {
            await IrParaAsync(mes);
            return;
        }
        await Expect(Page.GetByTestId("mes-do-saldo")).ToHaveTextAsync(NomeDoMes(MesAtual));
        var diferenca = (mes.Year * 12 + mes.Month) - (MesAtual.Year * 12 + MesAtual.Month);
        for (var i = 0; i < diferenca; i++) await Botao("Próximo mês").ClickAsync();
        await EsperarMesAsync(mes);
    }
}
