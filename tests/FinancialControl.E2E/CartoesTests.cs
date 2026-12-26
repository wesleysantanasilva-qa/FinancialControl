using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

public class CartoesTests : PageTest
{
    private const string Url = ContasDeTeste.Url;
    private const string Senha = "Senha@123";

    private ILocator Lista => Page.GetByRole(AriaRole.List, new() { Name = "Lista de cartões" });
    private ILocator Alerta => Page.GetByRole(AriaRole.Alert);

    private ILocator Item(string nome) =>
        Lista.GetByRole(AriaRole.Listitem).Filter(new() { Has = Page.GetByText(nome, new() { Exact = true }) });

    /// <summary>Cria um usuário novo pelo admin, entra e abre Cartões.</summary>
    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        var email = ContasDeTeste.NovoEmail();
        await ContasDeTeste.CriarAsync(Playwright, email, Senha);

        await Page.GotoAsync(Url);
        await Page.GetByLabel("E-mail").FillAsync(email);
        await Page.GetByLabel("Senha", new() { Exact = true }).FillAsync(Senha);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Entrar", Exact = true }).ClickAsync();
        await AbrirCartoesAsync();
    }

    private async Task AbrirCartoesAsync()
    {
        await Page.GetByRole(AriaRole.Button, new() { Name = "Cartões", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Cartões" })).ToBeVisibleAsync();
    }

    private async Task RecarregarAsync()
    {
        await Page.ReloadAsync();
        await AbrirCartoesAsync();
    }

    private async Task PreencherAsync(string nome, string fechamento, string vencimento)
    {
        await Page.GetByLabel("Nome do cartão").FillAsync(nome);
        await Page.GetByLabel("Dia de fechamento").FillAsync(fechamento);
        await Page.GetByLabel("Dia de vencimento").FillAsync(vencimento);
    }

    private async Task AdicionarAsync(string nome, string fechamento, string vencimento)
    {
        await PreencherAsync(nome, fechamento, vencimento);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Adicionar cartão" }).ClickAsync();
        await Expect(Item(nome.Trim())).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Usuario_novo_ve_lista_vazia()
    {
        await Expect(Page.GetByText("Nenhum cartão cadastrado.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Cria_cartao()
    {
        await AdicionarAsync("Nubank", "3", "10");

        await Expect(Item("Nubank")).ToContainTextAsync("fecha dia 3 · vence dia 10");
        await Expect(Item("Nubank")).Not.ToContainTextAsync("Inativo");
        await Expect(Page.GetByLabel("Nome do cartão")).ToHaveValueAsync("");
        await Expect(Alerta).ToHaveCountAsync(0);

        await RecarregarAsync();
        await Expect(Item("Nubank")).ToContainTextAsync("fecha dia 3 · vence dia 10");
    }

    [Fact]
    public async Task Edita_cartao()
    {
        await AdicionarAsync("Inter", "5", "15");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Editar Inter" }).ClickAsync();
        await Expect(Page.GetByLabel("Dia de fechamento")).ToHaveValueAsync("5");
        await PreencherAsync("Inter Black", "31", "8");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Salvar alterações" }).ClickAsync();

        await Expect(Item("Inter Black")).ToContainTextAsync("fecha dia 31 · vence dia 8");
        await Expect(Item("Inter")).ToHaveCountAsync(0);
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Adicionar cartão" })).ToBeVisibleAsync();

        await RecarregarAsync();
        await Expect(Item("Inter Black")).ToContainTextAsync("fecha dia 31 · vence dia 8");
    }

    [Fact]
    public async Task Inativa_e_reativa_cartao()
    {
        await AdicionarAsync("C6", "1", "7");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Inativar C6" }).ClickAsync();

        await Expect(Item("C6")).ToContainTextAsync("Inativo");
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Reativar C6" })).ToBeVisibleAsync();
        await RecarregarAsync();
        await Expect(Item("C6")).ToContainTextAsync("Inativo");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Reativar C6" }).ClickAsync();

        await Expect(Item("C6")).Not.ToContainTextAsync("Inativo");
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Inativar C6" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Nome_repetido_mostra_erro()
    {
        await AdicionarAsync("Nubank", "3", "10");

        await PreencherAsync("  NUBANK ", "5", "15");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Adicionar cartão" }).ClickAsync();

        await Expect(Alerta).ToHaveTextAsync("Já existe um cartão com esse nome.");
        await Expect(Lista.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Editar_para_nome_repetido_mostra_erro()
    {
        await AdicionarAsync("Nubank", "3", "10");
        await AdicionarAsync("Inter", "5", "15");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Editar Inter" }).ClickAsync();
        await Page.GetByLabel("Nome do cartão").FillAsync("nubank");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Salvar alterações" }).ClickAsync();

        await Expect(Alerta).ToHaveTextAsync("Já existe um cartão com esse nome.");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Cancelar" }).ClickAsync();
        await Expect(Item("Inter")).ToContainTextAsync("fecha dia 5 · vence dia 15");
    }

    [Fact]
    public async Task Dia_fora_de_1_a_31_mostra_erro()
    {
        await PreencherAsync("Itaú", "32", "10");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Adicionar cartão" }).ClickAsync();

        await Expect(Alerta).ToHaveTextAsync("Informe o dia de fechamento, de 1 a 31.");
        await Expect(Page.GetByText("Nenhum cartão cadastrado.")).ToBeVisibleAsync();
    }
}
