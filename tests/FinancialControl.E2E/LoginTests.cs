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
        await Page.GetByLabel("Senha", new() { Exact = true }).FillAsync(senha);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Entrar" }).ClickAsync();
    }

    [Fact]
    public async Task Login_valido_mostra_o_usuario()
    {
        var email = await CadastrarAsync();
        await EntrarAsync(email, Senha);
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync($"Olá, {email}");
    }

    private ILocator CampoSenha => Page.GetByLabel("Senha", new() { Exact = true });

    /// <summary>Compara o valor do campo sem pôr a senha na mensagem de falha.</summary>
    private async Task AssertSenhaDigitadaIntactaAsync() =>
        Assert.True(await CampoSenha.InputValueAsync() == Senha, "O texto digitado no campo Senha mudou.");

    [Fact]
    public async Task Tela_de_login_tem_o_titulo_Financial_Control()
    {
        await Page.GotoAsync(Url);

        await Expect(Page).ToHaveTitleAsync("Financial Control");
    }

    [Fact]
    public async Task Botao_de_senha_mostra_e_oculta_sem_mudar_o_texto_digitado()
    {
        await Page.GotoAsync(Url);
        await CampoSenha.FillAsync(Senha);
        await Expect(CampoSenha).ToHaveAttributeAsync("type", "password");
        await Expect(CampoSenha).ToHaveAttributeAsync("autocomplete", "current-password");

        var mostrar = Page.GetByRole(AriaRole.Button, new() { Name = "Mostrar senha", Exact = true });
        await Expect(mostrar).ToHaveAttributeAsync("aria-pressed", "false");
        await mostrar.ClickAsync();

        await Expect(CampoSenha).ToHaveAttributeAsync("type", "text");
        await AssertSenhaDigitadaIntactaAsync();
        var ocultar = Page.GetByRole(AriaRole.Button, new() { Name = "Ocultar senha", Exact = true });
        await Expect(ocultar).ToHaveAttributeAsync("aria-pressed", "true");
        await ocultar.ClickAsync();

        await Expect(CampoSenha).ToHaveAttributeAsync("type", "password");
        await AssertSenhaDigitadaIntactaAsync();
        await Expect(mostrar).ToHaveAttributeAsync("aria-pressed", "false");
        // O botão não envia o formulário: continua na tela de login, sem erro.
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Entrar");
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Tab_vai_do_campo_senha_para_o_botao_de_mostrar_e_depois_para_Entrar()
    {
        await Page.GotoAsync(Url);
        await CampoSenha.FocusAsync();

        await Page.Keyboard.PressAsync("Tab");
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Mostrar senha", Exact = true })).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Tab");
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Entrar", Exact = true })).ToBeFocusedAsync();
    }

    [Fact]
    public async Task Senha_visivel_volta_a_ficar_oculta_ao_sair_e_voltar_para_o_login()
    {
        var email = await CadastrarAsync();
        await Page.GotoAsync(Url);
        await Page.GetByLabel("E-mail").FillAsync(email);
        await CampoSenha.FillAsync(Senha);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Mostrar senha", Exact = true }).ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Entrar", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync($"Olá, {email}");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Sair", Exact = true }).ClickAsync();

        await Expect(CampoSenha).ToHaveAttributeAsync("type", "password");
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Mostrar senha", Exact = true })).ToHaveAttributeAsync("aria-pressed", "false");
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
