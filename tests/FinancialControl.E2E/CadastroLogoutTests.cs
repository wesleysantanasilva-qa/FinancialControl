using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

public class CadastroLogoutTests : PageTest
{
    private const string Url = "http://localhost:5173";
    private const string Senha = "Senha@123";

    private static string NovoEmail() => $"{Guid.NewGuid():N}@exemplo.com";

    private async Task CadastrarPelaApiAsync(string email)
    {
        var response = await Page.APIRequest.PostAsync($"{Url}/auth/register",
            new() { DataObject = new { email, password = Senha } });
        Assert.True(response.Ok);
    }

    private async Task CadastrarPelaTelaAsync(string email, string senha)
    {
        await Page.GotoAsync(Url);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Criar conta" }).ClickAsync();
        await Page.GetByLabel("E-mail").FillAsync(email);
        await Page.GetByLabel("Senha").FillAsync(senha);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Cadastrar" }).ClickAsync();
    }

    private async Task EntrarAsync(string email)
    {
        await Page.GotoAsync(Url);
        await Page.GetByLabel("E-mail").FillAsync(email);
        await Page.GetByLabel("Senha").FillAsync(Senha);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Entrar", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync($"Olá, {email}");
    }

    [Fact]
    public async Task Cadastro_com_sucesso_entra_na_conta()
    {
        var email = NovoEmail();

        await CadastrarPelaTelaAsync(email, Senha);

        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync($"Olá, {email}");
    }

    [Fact]
    public async Task Cadastro_com_email_repetido_mostra_erro()
    {
        var email = NovoEmail();
        await CadastrarPelaApiAsync(email);

        await CadastrarPelaTelaAsync(email, Senha);

        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Este e-mail já está cadastrado");
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Criar conta");
    }

    [Fact]
    public async Task Cadastro_com_senha_fraca_mostra_erro()
    {
        await CadastrarPelaTelaAsync(NovoEmail(), "abc");

        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync(new Regex("^A senha deve ter ao menos 6 caracteres"));
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Criar conta");
    }

    [Fact]
    public async Task Logout_volta_para_a_tela_de_login()
    {
        var email = NovoEmail();
        await CadastrarPelaApiAsync(email);
        await EntrarAsync(email);

        await Page.GetByRole(AriaRole.Button, new() { Name = "Sair" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Entrar");

        await Page.ReloadAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Entrar");
    }

    [Fact]
    public async Task Atualizar_a_pagina_mantem_o_login()
    {
        var email = NovoEmail();
        await CadastrarPelaApiAsync(email);
        await EntrarAsync(email);

        await Page.ReloadAsync();

        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync($"Olá, {email}");
    }
}
