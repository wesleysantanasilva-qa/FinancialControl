using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

public class LoginTests : PageTest
{
    private const string Url = "http://localhost:5173";
    private const string Senha = "Senha@123";

    private async Task<string> CadastrarAsync()
    {
        var email = $"{Guid.NewGuid():N}@exemplo.com";
        var response = await Page.APIRequest.PostAsync($"{Url}/auth/register",
            new() { DataObject = new { email, password = Senha } });
        Assert.True(response.Ok);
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
}