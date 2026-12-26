using FinancialControl.Application.Usuarios;

namespace FinancialControl.Web;

/// <summary>
/// Garante o primeiro admin na inicialização, a partir de Admin:Email e Admin:Senha
/// (user-secrets ou variáveis de ambiente Admin__Email e Admin__Senha). A senha nunca é registrada no log.
/// </summary>
public static class AdminInicial
{
    public static async Task GarantirAsync(IServiceProvider services, IConfiguration configuracao, ILogger logger,
        CancellationToken ct = default)
    {
        var email = configuracao["Admin:Email"];
        try
        {
            await using var scope = services.CreateAsyncScope();
            var servico = scope.ServiceProvider.GetRequiredService<AdminUsuariosService>();
            var garantido = await servico.GarantirAdminInicialAsync(email, configuracao["Admin:Senha"], ct);
            var mensagens = garantido.Mensagens;

            switch (garantido.Resultado)
            {
                case ResultadoAdminInicial.SemConfiguracao:
                    logger.LogWarning(
                        "Admin:Email não configurado: nenhum administrador foi criado. Configure Admin:Email e Admin:Senha.");
                    break;
                case ResultadoAdminInicial.SemSenha:
                    logger.LogWarning(
                        "Admin:Senha não configurada e o e-mail {Email} não existe: nenhum administrador foi criado.", email);
                    break;
                case ResultadoAdminInicial.Recusado:
                    logger.LogError("Administrador {Email} não foi criado: {Erros}", email, string.Join(" ", mensagens));
                    break;
                case ResultadoAdminInicial.Criado:
                    logger.LogInformation("Administrador {Email} criado.", email);
                    break;
                case ResultadoAdminInicial.Promovido:
                    logger.LogInformation("Usuário {Email} promovido a administrador.", email);
                    break;
            }

            if (garantido.SenhaDiferente)
                logger.LogWarning(
                    "A conta {Email} já existia e Admin:Senha não confere com a senha gravada: a senha não é trocada " +
                    "na inicialização, então o login com Admin:Senha vai falhar. Entre com a senha original, " +
                    "configure outro e-mail ou redefina a senha pela administração.", email);
            if (garantido.Bloqueado)
                logger.LogWarning("A conta {Email} está bloqueada: o login vai falhar até ela ser desbloqueada.", email);
        }
        catch (Exception ex)
        {
            // Sem banco (ou sem migrations) a API ainda sobe; o admin é garantido na próxima inicialização.
            logger.LogError(ex, "Não foi possível garantir o administrador inicial.");
        }
    }
}
