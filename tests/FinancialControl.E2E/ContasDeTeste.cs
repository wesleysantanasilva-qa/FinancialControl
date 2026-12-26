using Microsoft.Extensions.Configuration;
using Microsoft.Playwright;

namespace FinancialControl.E2E;

/// <summary>
/// Cria usuários de teste pelo admin, em /admin/usuarios: o registro público não existe mais.
/// As credenciais do admin vêm das variáveis de ambiente Admin__Email e Admin__Senha (como no CI)
/// ou, na máquina local, dos user-secrets da API.
/// </summary>
public static class ContasDeTeste
{
    public const string Url = "http://localhost:5173";

    // Mesmo UserSecretsId de src/FinancialControl.Web.
    private const string UserSecretsDaApi = "08b66b32-8592-460f-8790-3c43557a125f";

    private static readonly Lazy<(string Email, string Senha)> CredenciaisDoAdmin = new(() =>
    {
        var config = new ConfigurationBuilder()
            .AddUserSecrets(UserSecretsDaApi)
            .AddEnvironmentVariables()
            .Build();
        var email = config["Admin:Email"];
        var senha = config["Admin:Senha"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(senha))
            throw new InvalidOperationException(
                "Configure o admin dos testes E2E: variáveis de ambiente Admin__Email e Admin__Senha " +
                "(as mesmas da API) ou Admin:Email e Admin:Senha nos user-secrets da API.");
        return (email, senha);
    });

    public static string EmailDoAdmin => CredenciaisDoAdmin.Value.Email;
    public static string SenhaDoAdmin => CredenciaisDoAdmin.Value.Senha;

    public static string NovoEmail() => $"{Guid.NewGuid():N}@exemplo.com";

    /// <summary>
    /// Cria a conta pelo admin, numa sessão de API à parte: os cookies do navegador do teste não mudam.
    /// </summary>
    public static async Task CriarAsync(IPlaywright playwright, string email, string senha, string papel = "Usuario")
    {
        await using var admin = await playwright.APIRequest.NewContextAsync(new() { BaseURL = Url });
        var login = await admin.PostAsync("/auth/login?useCookies=true",
            new() { DataObject = new { email = EmailDoAdmin, password = SenhaDoAdmin } });
        Assert.True(login.Ok, $"Login do admin dos testes falhou ({login.Status}). Confira Admin__Email e Admin__Senha.");

        var criado = await admin.PostAsync("/admin/usuarios", new() { DataObject = new { email, senha, papel } });
        Assert.True(criado.Ok, await criado.TextAsync());
    }
}
