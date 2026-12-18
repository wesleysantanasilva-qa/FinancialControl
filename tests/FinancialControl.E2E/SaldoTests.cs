using System.Globalization;
using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

/// <summary>
/// Painel de saldo da tela inicial. Os valores esperados foram calculados à mão e ficam escritos nos testes.
/// Os lançamentos são criados pela API na sessão do próprio navegador; o que se verifica é a tela.
/// </summary>
public class SaldoTests : PageTest
{
    private const string Url = "http://localhost:5173";
    private const string Senha = "Senha@123";
    private const string Fuso = "America/Sao_Paulo";

    // IDs fixos das categorias padrão (CategoriasPadrao.cs).
    private const string Salario = "0b6f4b3e-0001-4c3a-9a10-000000000001";
    private const string Moradia = "0b6f4b3e-0001-4c3a-9a10-000000000003";

    /// <summary>Hoje no fuso do navegador (fixado em São Paulo), o mesmo que a tela envia para a API.</summary>
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(Fuso)));

    private static readonly DateOnly PrimeiroDia = new(Hoje.Year, Hoje.Month, 1);
    private static readonly DateOnly UltimoDia = PrimeiroDia.AddMonths(1).AddDays(-1);

    private ILocator Valor(string testId) => Page.GetByTestId(testId);
    private ILocator MesNaTela => Page.GetByTestId("mes-do-saldo");
    private ILocator Botao(string nome) => Page.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });

    private static string Iso(DateOnly data) => data.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string NomeDoMes(DateOnly data) =>
        $"{CultureInfo.GetCultureInfo("pt-BR").DateTimeFormat.GetMonthName(data.Month)} de {data.Year}";

    public override BrowserNewContextOptions ContextOptions() => new() { TimezoneId = Fuso, Locale = "pt-BR" };

    /// <summary>Cadastra um usuário novo e entra; a tela inicial é o saldo.</summary>
    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        var email = $"{Guid.NewGuid():N}@exemplo.com";
        var cadastro = await Page.APIRequest.PostAsync($"{Url}/auth/register",
            new() { DataObject = new { email, password = Senha } });
        Assert.True(cadastro.Ok);

        await Page.GotoAsync(Url);
        await Page.GetByLabel("E-mail").FillAsync(email);
        await Page.GetByLabel("Senha").FillAsync(Senha);
        await Botao("Entrar").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Saldo do mês" })).ToBeVisibleAsync();
    }

    // ---- Lançamentos pela API, com o cookie da sessão do navegador ----

    private async Task ReceitaAsync(decimal valor, DateOnly data, string status)
    {
        var r = await Page.APIRequest.PostAsync($"{Url}/receitas", new()
        {
            DataObject = new { descricao = "Receita", categoriaId = Salario, valor, data = Iso(data), status },
        });
        Assert.True(r.Ok, await r.TextAsync());
    }

    private async Task<string> DespesaAsync(decimal valor, DateOnly vencimento)
    {
        var r = await Page.APIRequest.PostAsync($"{Url}/despesas", new()
        {
            DataObject = new { descricao = "Despesa", categoriaId = Moradia, valor, vencimento = Iso(vencimento) },
        });
        Assert.True(r.Ok, await r.TextAsync());
        return (await r.JsonAsync())!.Value.GetProperty("id").GetString()!;
    }

    private async Task DespesaPagaAsync(decimal valor, DateOnly vencimento)
    {
        var id = await DespesaAsync(valor, vencimento);
        // Sem corpo: paga hoje.
        var r = await Page.APIRequest.PostAsync($"{Url}/despesas/{id}/pagamento",
            new() { Headers = new Dictionary<string, string> { ["X-Fuso-Horario"] = Fuso } });
        Assert.True(r.Ok, await r.TextAsync());
    }

    private async Task RecarregarAsync()
    {
        await Page.ReloadAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Saldo do mês" })).ToBeVisibleAsync();
    }

    // ---- Testes ----

    [Fact]
    public async Task Tela_inicial_mostra_o_mes_atual_com_saldo_zero_para_usuario_novo()
    {
        await Expect(MesNaTela).ToHaveTextAsync(NomeDoMes(Hoje));
        await Expect(Valor("saldo-projetado")).ToHaveTextAsync("R$ 0,00");
        await Expect(Valor("saldo-realizado")).ToHaveTextAsync("R$ 0,00");
        await Expect(Valor("total-receitas")).ToHaveTextAsync("R$ 0,00");
        await Expect(Valor("total-despesas")).ToHaveTextAsync("R$ 0,00");
        await Expect(Valor("saldo-projetado")).Not.ToHaveClassAsync("valor-negativo");
    }

    [Fact]
    public async Task Cenario_de_referencia_mostra_projetado_2699_25_realizado_1799_50_e_os_totais()
    {
        await ReceitaAsync(3000.00m, PrimeiroDia, "Recebida");
        await ReceitaAsync(2000.00m, UltimoDia, "Prevista");
        await DespesaPagaAsync(1200.50m, PrimeiroDia);
        await DespesaAsync(800.25m, UltimoDia);   // vence hoje ou depois: pendente
        await DespesaAsync(300.00m, PrimeiroDia); // venceu antes de hoje: atrasada (salvo no dia 1)

        await RecarregarAsync();

        await Expect(Valor("saldo-projetado")).ToHaveTextAsync("R$ 2.699,25");
        await Expect(Valor("saldo-realizado")).ToHaveTextAsync("R$ 1.799,50");
        await Expect(Valor("receitas-previstas")).ToHaveTextAsync("R$ 2.000,00");
        await Expect(Valor("receitas-recebidas")).ToHaveTextAsync("R$ 3.000,00");
        await Expect(Valor("total-receitas")).ToHaveTextAsync("R$ 5.000,00");
        await Expect(Valor("despesas-pagas")).ToHaveTextAsync("R$ 1.200,50");
        await Expect(Valor("total-despesas")).ToHaveTextAsync("R$ 2.300,75");
        if (Hoje.Day > 1)
        {
            await Expect(Valor("despesas-pendentes")).ToHaveTextAsync("R$ 800,25");
            await Expect(Valor("despesas-atrasadas")).ToHaveTextAsync("R$ 300,00");
        }
        else
        {
            // No dia 1 nada venceu antes de hoje: a de 300,00 ainda está pendente (800,25 + 300,00).
            await Expect(Valor("despesas-pendentes")).ToHaveTextAsync("R$ 1.100,25");
            await Expect(Valor("despesas-atrasadas")).ToHaveTextAsync("R$ 0,00");
        }
    }

    [Fact]
    public async Task Centavos_somam_sem_erro_de_arredondamento()
    {
        await ReceitaAsync(0.10m, PrimeiroDia, "Recebida");
        await ReceitaAsync(0.20m, PrimeiroDia, "Recebida");

        await RecarregarAsync();

        await Expect(Valor("saldo-projetado")).ToHaveTextAsync("R$ 0,30");
        await Expect(Valor("saldo-realizado")).ToHaveTextAsync("R$ 0,30");
    }

    [Fact]
    public async Task Saldo_negativo_aparece_destacado()
    {
        await ReceitaAsync(100.00m, PrimeiroDia, "Recebida");
        await DespesaPagaAsync(250.75m, PrimeiroDia);

        await RecarregarAsync();

        // 100,00 − 250,75 = −150,75
        await Expect(Valor("saldo-projetado")).ToHaveTextAsync("-R$ 150,75 (negativo)");
        await Expect(Valor("saldo-projetado")).ToHaveClassAsync("valor-negativo");
        await Expect(Valor("saldo-realizado")).ToHaveTextAsync("-R$ 150,75 (negativo)");
        await Expect(Valor("saldo-realizado")).ToHaveClassAsync("valor-negativo");
    }

    [Fact]
    public async Task Navega_para_o_mes_anterior_e_para_o_proximo()
    {
        var anterior = PrimeiroDia.AddMonths(-1);
        var proximo = PrimeiroDia.AddMonths(1);
        await ReceitaAsync(111.11m, anterior.AddDays(14), "Recebida");
        await ReceitaAsync(222.22m, proximo.AddDays(14), "Prevista");
        await RecarregarAsync();
        await Expect(MesNaTela).ToHaveTextAsync(NomeDoMes(Hoje));
        await Expect(Valor("saldo-projetado")).ToHaveTextAsync("R$ 0,00");

        await Botao("Mês anterior").ClickAsync();

        await Expect(MesNaTela).ToHaveTextAsync(NomeDoMes(anterior));
        await Expect(Valor("saldo-projetado")).ToHaveTextAsync("R$ 111,11");
        await Expect(Valor("saldo-realizado")).ToHaveTextAsync("R$ 111,11");

        await Botao("Próximo mês").ClickAsync();
        await Botao("Próximo mês").ClickAsync();

        await Expect(MesNaTela).ToHaveTextAsync(NomeDoMes(proximo));
        await Expect(Valor("saldo-projetado")).ToHaveTextAsync("R$ 222,22");
        await Expect(Valor("saldo-realizado")).ToHaveTextAsync("R$ 0,00");
    }

    [Fact]
    public async Task Despesa_cadastrada_pela_tela_aparece_no_saldo_ao_voltar_para_o_inicio()
    {
        await Botao("Despesas").ClickAsync();
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Moradia" })).ToHaveCountAsync(1);
        await Page.GetByLabel("Descrição").FillAsync("Conta de luz");
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Moradia" });
        await Page.GetByLabel("Valor (R$)").FillAsync("45,90");
        await Page.GetByLabel("Vencimento").FillAsync(Iso(Hoje));
        await Botao("Adicionar despesa").ClickAsync();
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");

        await Botao("Início").ClickAsync();

        await Expect(MesNaTela).ToHaveTextAsync(NomeDoMes(Hoje));
        await Expect(Valor("despesas-pendentes")).ToHaveTextAsync("R$ 45,90");
        await Expect(Valor("saldo-projetado")).ToHaveTextAsync("-R$ 45,90 (negativo)");
        await Expect(Valor("saldo-realizado")).ToHaveTextAsync("R$ 0,00");
    }
}
