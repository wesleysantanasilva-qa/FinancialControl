using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

public class LoginTests : PageTest
{
    private const string Url = ContasDeTeste.Url;
    private const string Senha = "Senha@123";

    private async Task<string> CadastrarAsync()
    {
        var email = ContasDeTeste.NovoEmail();
        await ContasDeTeste.CriarAsync(Playwright, email, Senha);
        return email;
    }

    private async Task EntrarAsync(string email, string senha)
    {
        await Page.GotoAsync(Url);
        await Page.GetByLabel("E-mail").FillAsync(email);
        await Page.GetByLabel("Senha").FillAsync(senha);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Entrar" }).ClickAsync();
    }

    [Fact]
    public async Task Login_valido_mostra_o_usuario()
    {
        var email = await CadastrarAsync();
        await EntrarAsync(email, Senha);
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync($"Olá, {email}");
    }

    [Fact]
    public async Task Senha_errada_mostra_erro()
    {
        var email = await CadastrarAsync();
        await EntrarAsync(email, "Errada@123");
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("E-mail ou senha inválidos");
    }

    [Fact]
    public async Task Tela_de_login_nao_oferece_criar_conta()
    {
        await Page.GotoAsync(Url);

        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Entrar");
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Criar conta" })).ToHaveCountAsync(0);
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Cadastrar" })).ToHaveCountAsync(0);
        await Expect(Page.GetByText("Não tem conta? Peça ao administrador.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Registro_publico_pela_api_e_recusado()
    {
        var email = ContasDeTeste.NovoEmail();

        var resposta = await Page.APIRequest.PostAsync($"{Url}/auth/register",
            new() { DataObject = new { email, password = Senha } });

        Assert.Equal(401, resposta.Status);
        await EntrarAsync(email, Senha);
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("E-mail ou senha inválidos");
    }

    [Fact]
    public async Task Usuario_comum_nao_ve_a_tela_de_usuarios()
    {
        var email = await CadastrarAsync();
        await EntrarAsync(email, Senha);

        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync($"Olá, {email}");
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Receitas", Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Usuários", Exact = true })).ToHaveCountAsync(0);
    }
}
