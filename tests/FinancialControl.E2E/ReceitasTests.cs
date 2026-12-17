using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

public class ReceitasTests : PageTest
{
    private const string Url = "http://localhost:5173";
    private const string Senha = "Senha@123";

    private ILocator Lista => Page.GetByRole(AriaRole.List, new() { Name = "Lista de receitas" });
    private ILocator Alerta => Page.GetByRole(AriaRole.Alert);

    private ILocator Item(string descricao) =>
        Lista.GetByRole(AriaRole.Listitem).Filter(new() { Has = Page.GetByText(descricao, new() { Exact = true }) });

    private static string MesAtual => DateTime.Today.ToString("yyyy-MM");

    /// <summary>Cadastra um usuário novo, entra e abre a tela de receitas.</summary>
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
        await Page.GetByRole(AriaRole.Button, new() { Name = "Entrar", Exact = true }).ClickAsync();
        await AbrirReceitasAsync();
    }

    private async Task AbrirReceitasAsync()
    {
        await Page.GetByRole(AriaRole.Button, new() { Name = "Receitas", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Receitas", Exact = true })).ToBeVisibleAsync();
        // As categorias carregam junto com a tela; espera a padrão aparecer no seletor.
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Salário" })).ToHaveCountAsync(1);
    }

    private async Task PreencherAsync(string descricao, string categoria, string valor, string? data = null,
        string? status = null)
    {
        await Page.GetByLabel("Descrição").FillAsync(descricao);
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = categoria });
        await Page.GetByLabel("Valor (R$)").FillAsync(valor);
        if (data is not null) await Page.GetByLabel("Data").FillAsync(data);
        if (status is not null) await Page.GetByLabel("Status").SelectOptionAsync(status);
    }

    private async Task AdicionarAsync(string descricao, string categoria, string valor, string? data = null,
        string? status = null)
    {
        await PreencherAsync(descricao, categoria, valor, data, status);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Adicionar receita" }).ClickAsync();
    }

    [Fact]
    public async Task Cria_receita()
    {
        await AdicionarAsync("Salário de dezembro", "Salário", "5000,50");

        var item = Item("Salário de dezembro");
        await Expect(item).ToBeVisibleAsync();
        await Expect(item).ToContainTextAsync("R$ 5.000,50");
        await Expect(item).ToContainTextAsync("Prevista");
        await Expect(Alerta).ToHaveCountAsync(0);
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");

        await Page.ReloadAsync();
        await AbrirReceitasAsync();
        await Expect(Item("Salário de dezembro")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Edita_receita()
    {
        await AdicionarAsync("Freela", "Outras receitas", "300");
        await Expect(Item("Freela")).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Editar Freela" }).ClickAsync();
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("Freela");
        await Page.GetByLabel("Descrição").FillAsync("Freela do site");
        await Page.GetByLabel("Valor (R$)").FillAsync("450,75");
        await Page.GetByLabel("Status").SelectOptionAsync("Recebida");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Salvar alterações" }).ClickAsync();

        var item = Item("Freela do site");
        await Expect(item).ToContainTextAsync("R$ 450,75");
        await Expect(item).ToContainTextAsync("Recebida");
        await Expect(Item("Freela")).ToHaveCountAsync(0);
        await Expect(Lista.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);

        await Page.ReloadAsync();
        await AbrirReceitasAsync();
        await Expect(Item("Freela do site")).ToContainTextAsync("Recebida");
    }

    [Fact]
    public async Task Exclui_receita()
    {
        await AdicionarAsync("Aluguel recebido", "Outras receitas", "1200");
        await Expect(Item("Aluguel recebido")).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Excluir Aluguel recebido" }).ClickAsync();

        await Expect(Item("Aluguel recebido")).ToHaveCountAsync(0);
        await Expect(Page.GetByText("Nenhuma receita neste mês.")).ToBeVisibleAsync();

        await Page.ReloadAsync();
        await AbrirReceitasAsync();
        await Expect(Page.GetByText("Nenhuma receita neste mês.")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData("0", "O valor deve ser maior que zero.")]
    [InlineData("-10", "O valor deve ser maior que zero.")]
    [InlineData("10,123", "O valor deve ter no máximo 2 casas decimais.")]
    public async Task Valor_invalido_mostra_erro_e_nao_cria_receita(string valor, string mensagem)
    {
        await AdicionarAsync("Receita inválida", "Salário", valor);

        await Expect(Alerta).ToHaveTextAsync(mensagem);
        await Expect(Lista).ToHaveCountAsync(0);
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("Receita inválida");
    }

    [Fact]
    public async Task Filtra_receitas_por_mes()
    {
        var mesPassado = DateTime.Today.AddMonths(-1);
        await AdicionarAsync("Deste mês", "Salário", "100");
        await Expect(Item("Deste mês")).ToBeVisibleAsync();
        await AdicionarAsync("Do mês passado", "Salário", "200", mesPassado.ToString("yyyy-MM-15"));

        await Expect(Page.GetByLabel("Mês", new() { Exact = true })).ToHaveValueAsync(MesAtual);
        await Expect(Item("Deste mês")).ToBeVisibleAsync();
        await Expect(Item("Do mês passado")).ToHaveCountAsync(0);

        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync(mesPassado.ToString("yyyy-MM"));
        await Expect(Item("Do mês passado")).ToBeVisibleAsync();
        await Expect(Item("Deste mês")).ToHaveCountAsync(0);

        await Page.GetByRole(AriaRole.Button, new() { Name = "Ver todas" }).ClickAsync();
        await Expect(Lista.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(2);
    }

    [Fact]
    public async Task Categoria_em_uso_nao_pode_ser_excluida()
    {
        await Page.GetByRole(AriaRole.Button, new() { Name = "Categorias", Exact = true }).ClickAsync();
        await Page.GetByLabel("Nova categoria").FillAsync("Freelas");
        await Page.GetByLabel("Tipo").SelectOptionAsync("Receita");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Adicionar" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Excluir Freelas" })).ToBeVisibleAsync();

        await AbrirReceitasAsync();
        await AdicionarAsync("Site da padaria", "Freelas", "800");
        await Expect(Item("Site da padaria")).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Categorias", Exact = true }).ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Excluir Freelas" }).ClickAsync();

        await Expect(Alerta).ToHaveTextAsync("Esta categoria está em uso e não pode ser excluída.");
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Excluir Freelas" })).ToBeVisibleAsync();
    }
}
