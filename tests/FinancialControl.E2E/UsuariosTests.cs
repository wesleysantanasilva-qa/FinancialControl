using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

/// <summary>
/// Tela "Usuários", só para admin. Cada teste cria o próprio admin (pelo admin da configuração)
/// e entra com ele, para não alterar o admin principal.
/// </summary>
public class UsuariosTests : PageTest
{
    private const string Url = ContasDeTeste.Url;
    private const string Senha = "Senha@123";

    private string _emailDoAdmin = "";

    private ILocator Lista => Page.GetByRole(AriaRole.List, new() { Name = "Lista de usuários" });
    private ILocator Item(string email) =>
        Lista.GetByRole(AriaRole.Listitem).Filter(new() { Has = Page.GetByText(email, new() { Exact = true }) });
    private ILocator Alerta => Page.GetByRole(AriaRole.Alert);
    private ILocator Status => Page.GetByRole(AriaRole.Status);
    private ILocator Botao(string nome) => Page.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _emailDoAdmin = ContasDeTeste.NovoEmail();
        await ContasDeTeste.CriarAsync(Playwright, _emailDoAdmin, Senha, "Admin");
        await EntrarAsync(_emailDoAdmin, Senha);
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync($"Olá, {_emailDoAdmin}");
        await Botao("Usuários").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Usuários", Exact = true })).ToBeVisibleAsync();
        await Expect(Item(_emailDoAdmin)).ToBeVisibleAsync();
    }

    private async Task EntrarAsync(string email, string senha)
    {
        await Page.GotoAsync(Url);
        await Page.GetByLabel("E-mail").FillAsync(email);
        await Page.GetByLabel("Senha", new() { Exact = true }).FillAsync(senha);
        await Botao("Entrar").ClickAsync();
    }

    private async Task SairAsync()
    {
        await Botao("Sair").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Entrar");
    }

    private async Task CriarPelaTelaAsync(string email, string senha, string? papel = null)
    {
        await Page.GetByLabel("E-mail").FillAsync(email);
        await Page.GetByLabel("Senha temporária").FillAsync(senha);
        if (papel is not null) await Page.GetByLabel("Papel").SelectOptionAsync(papel);
        await Botao("Criar usuário").ClickAsync();
    }

    [Fact]
    public async Task Admin_cria_usuario_pela_tela_e_ele_consegue_entrar()
    {
        var email = ContasDeTeste.NovoEmail();

        await CriarPelaTelaAsync(email, "Temporaria@1");

        await Expect(Status).ToHaveTextAsync($"Usuário {email} criado. Passe a senha temporária para ele.");
        await Expect(Item(email)).ToContainTextAsync("Usuário · Ativo");
        await Expect(Page.GetByLabel("E-mail")).ToHaveValueAsync("");

        await SairAsync();
        await EntrarAsync(email, "Temporaria@1");
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync($"Olá, {email}");
        await Expect(Botao("Usuários")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Email_repetido_mostra_erro_em_portugues()
    {
        await CriarPelaTelaAsync(_emailDoAdmin, "Outra@456");

        await Expect(Alerta).ToHaveTextAsync("Este e-mail já está cadastrado.");
    }

    [Fact]
    public async Task Senha_temporaria_fraca_mostra_a_regra_que_falta()
    {
        var email = ContasDeTeste.NovoEmail();

        await CriarPelaTelaAsync(email, "Senha1234");

        await Expect(Alerta).ToHaveTextAsync("A senha deve ter ao menos um símbolo.");
        await Expect(Item(email)).ToHaveCountAsync(0);
        await Expect(Page.GetByLabel("E-mail")).ToHaveValueAsync(email);
    }

    [Fact]
    public async Task Bloquear_impede_o_login_e_desbloquear_libera()
    {
        var email = ContasDeTeste.NovoEmail();
        await CriarPelaTelaAsync(email, Senha);
        await Expect(Item(email)).ToBeVisibleAsync();

        await Botao($"Bloquear {email}").ClickAsync();
        await Expect(Item(email)).ToContainTextAsync("Bloqueado");
        await SairAsync();
        await EntrarAsync(email, Senha);
        await Expect(Alerta).ToHaveTextAsync("E-mail ou senha inválidos");

        await EntrarAsync(_emailDoAdmin, Senha);
        await Botao("Usuários").ClickAsync();
        await Botao($"Desbloquear {email}").ClickAsync();
        await Expect(Item(email)).ToContainTextAsync("Ativo");
        await SairAsync();
        await EntrarAsync(email, Senha);
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync($"Olá, {email}");
    }

    [Fact]
    public async Task Admin_nao_tem_botao_para_bloquear_a_si_mesmo()
    {
        await Expect(Item(_emailDoAdmin)).ToContainTextAsync("Administrador · Ativo");
        await Expect(Botao($"Bloquear {_emailDoAdmin}")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Redefinir_senha_pela_tela_troca_a_senha_do_usuario()
    {
        var email = ContasDeTeste.NovoEmail();
        await CriarPelaTelaAsync(email, Senha);
        await Expect(Item(email)).ToBeVisibleAsync();

        await Botao($"Redefinir senha de {email}").ClickAsync();
        await Page.GetByLabel("Nova senha temporária").FillAsync("fraca");
        await Botao("Salvar senha").ClickAsync();
        await Expect(Alerta).ToContainTextAsync("A senha deve ter ao menos 6 caracteres.");
        await Page.GetByLabel("Nova senha temporária").FillAsync("Nova@2027");
        await Botao("Salvar senha").ClickAsync();
        await Expect(Status).ToHaveTextAsync($"Senha de {email} redefinida.");

        await SairAsync();
        await EntrarAsync(email, Senha);
        await Expect(Alerta).ToHaveTextAsync("E-mail ou senha inválidos");
        await EntrarAsync(email, "Nova@2027");
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync($"Olá, {email}");
    }

    [Fact]
    public async Task Tornar_administrador_libera_a_tela_de_usuarios_para_ele()
    {
        var email = ContasDeTeste.NovoEmail();
        await CriarPelaTelaAsync(email, Senha);
        await Expect(Item(email)).ToBeVisibleAsync();

        await Botao($"Tornar {email} administrador").ClickAsync();
        await Expect(Item(email)).ToContainTextAsync("Administrador");

        await SairAsync();
        await EntrarAsync(email, Senha);
        await Botao("Usuários").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Usuários", Exact = true })).ToBeVisibleAsync();
    }
}
