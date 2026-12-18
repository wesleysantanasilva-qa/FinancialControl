using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

public class CategoriasTests : PageTest
{
    private const string Url = "http://localhost:5173";
    private const string Senha = "Senha@123";

    private ILocator Despesas => Page.GetByRole(AriaRole.List, new() { Name = "Despesas" });
    private ILocator Receitas => Page.GetByRole(AriaRole.List, new() { Name = "Receitas" });
    private ILocator Alerta => Page.GetByRole(AriaRole.Alert);

    private static ILocator Item(ILocator lista, string nome) =>
        lista.GetByRole(AriaRole.Listitem).Filter(new() { Has = lista.Page.GetByText(nome, new() { Exact = true }) });

    /// <summary>Cadastra um usuário novo, entra, abre Categorias e espera as categorias padrão aparecerem.</summary>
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
        await AbrirCategoriasAsync();
    }

    /// <summary>A tela inicial é o saldo do mês (US05): abre Categorias e espera as padrão aparecerem.</summary>
    private async Task AbrirCategoriasAsync()
    {
        await Page.GetByRole(AriaRole.Button, new() { Name = "Categorias", Exact = true }).ClickAsync();
        await Expect(Item(Despesas, "Alimentação")).ToBeVisibleAsync();
    }

    private async Task RecarregarAsync()
    {
        await Page.ReloadAsync();
        await AbrirCategoriasAsync();
    }

    private async Task AdicionarAsync(string nome, string tipo)
    {
        await Page.GetByLabel("Nova categoria").FillAsync(nome);
        await Page.GetByLabel("Tipo").SelectOptionAsync(tipo);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Adicionar" }).ClickAsync();
    }

    [Fact]
    public async Task Usuario_novo_ve_as_categorias_padrao()
    {
        await Expect(Receitas.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(2);
        await Expect(Despesas.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(6);
        await Expect(Item(Receitas, "Salário")).ToContainTextAsync("(padrão)");
        await Expect(Item(Despesas, "Lazer").GetByRole(AriaRole.Button)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Cria_categoria()
    {
        await AdicionarAsync("Pets", "Despesa");

        await Expect(Item(Despesas, "Pets")).ToBeVisibleAsync();
        await Expect(Item(Receitas, "Pets")).ToHaveCountAsync(0);
        await Expect(Page.GetByLabel("Nova categoria")).ToHaveValueAsync("");
        await Expect(Alerta).ToHaveCountAsync(0);

        await RecarregarAsync();
        await Expect(Item(Despesas, "Pets")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Renomeia_categoria()
    {
        await AdicionarAsync("Freelas", "Receita");
        await Expect(Item(Receitas, "Freelas")).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Renomear Freelas" }).ClickAsync();
        await Page.GetByLabel("Novo nome de Freelas").FillAsync("Freelances");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Salvar" }).ClickAsync();

        await Expect(Item(Receitas, "Freelances")).ToBeVisibleAsync();
        await Expect(Item(Receitas, "Freelas")).ToHaveCountAsync(0);

        await RecarregarAsync();
        await Expect(Item(Receitas, "Freelances")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Exclui_categoria()
    {
        await AdicionarAsync("Academia", "Despesa");
        await Expect(Item(Despesas, "Academia")).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Excluir Academia" }).ClickAsync();

        await Expect(Item(Despesas, "Academia")).ToHaveCountAsync(0);
        await RecarregarAsync();
        await Expect(Item(Despesas, "Alimentação")).ToBeVisibleAsync();
        await Expect(Item(Despesas, "Academia")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Nome_repetido_no_mesmo_tipo_mostra_erro()
    {
        await AdicionarAsync("  alimentação ", "Despesa");

        await Expect(Alerta).ToHaveTextAsync("Já existe uma categoria de despesa com esse nome.");
        await Expect(Despesas.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(6);
    }

    [Fact]
    public async Task Renomear_para_nome_repetido_mostra_erro()
    {
        await AdicionarAsync("Pets", "Despesa");
        await Expect(Item(Despesas, "Pets")).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Renomear Pets" }).ClickAsync();
        await Page.GetByLabel("Novo nome de Pets").FillAsync("LAZER");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Salvar" }).ClickAsync();

        await Expect(Alerta).ToHaveTextAsync("Já existe uma categoria de despesa com esse nome.");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Cancelar" }).ClickAsync();
        await Expect(Item(Despesas, "Pets")).ToBeVisibleAsync();
    }
}
