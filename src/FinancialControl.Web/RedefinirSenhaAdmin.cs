using FinancialControl.Application.Usuarios;

namespace FinancialControl.Web;

/// <summary>
/// Comando "redefinir-senha-admin" (dotnet run --project src/FinancialControl.Web -- redefinir-senha-admin):
/// recupera o acesso do admin no banco LOCAL de desenvolvimento, com Admin:Email e Admin:Senha
/// (user-secrets ou variáveis de ambiente Admin__Email e Admin__Senha). Só roda em Development.
/// A senha nunca é registrada no log.
/// </summary>
public static class RedefinirSenhaAdmin
{
    public const string Comando = "redefinir-senha-admin";

    public const int Sucesso = 0;
    public const int Erro = 1;

    public static bool FoiPedido(IEnumerable<string> args) =>
        args.Any(a => string.Equals(a, Comando, StringComparison.OrdinalIgnoreCase));

    /// <summary>Executa o comando e devolve o código de saída do processo (0 = sucesso).</summary>
    public static async Task<int> ExecutarAsync(IServiceProvider services, IConfiguration configuracao,
        IHostEnvironment ambiente, ILogger logger, CancellationToken ct = default)
    {
        // Confere o ambiente antes de tocar no banco.
        if (!ambiente.IsDevelopment())
        {
            logger.LogError(
                "O comando {Comando} só roda no ambiente Development (banco local). Ambiente atual: {Ambiente}. " +
                "Nada foi alterado.", Comando, ambiente.EnvironmentName);
            return Erro;
        }

        var email = configuracao["Admin:Email"]?.Trim();
        try
        {
            await using var scope = services.CreateAsyncScope();
            var servico = scope.ServiceProvider.GetRequiredService<AdminUsuariosService>();
            var redefinido = await servico.RedefinirSenhaDoAdminAsync(email, configuracao["Admin:Senha"], ct);

            switch (redefinido.Resultado)
            {
                case ResultadoRedefinicaoAdmin.SemEmail:
                    logger.LogError("Admin:Email não configurado. Configure Admin:Email e Admin:Senha. Nada foi alterado.");
                    break;
                case ResultadoRedefinicaoAdmin.SemSenha:
                    logger.LogError("Admin:Senha não configurada. Nada foi alterado.");
                    break;
                case ResultadoRedefinicaoAdmin.Recusado:
                    logger.LogError("A senha do administrador {Email} não foi trocada: {Erros} Nada foi alterado.",
                        email, string.Join(" ", redefinido.Mensagens));
                    break;
                case ResultadoRedefinicaoAdmin.Criado:
                    logger.LogInformation("A conta {Email} não existia e foi criada como administrador.", email);
                    break;
                case ResultadoRedefinicaoAdmin.Redefinido:
                    logger.LogInformation(
                        "Senha do administrador {Email} redefinida; bloqueio e tentativas erradas limpos; papel Admin garantido.",
                        email);
                    break;
            }

            return redefinido.Sucesso ? Sucesso : Erro;
        }
        catch (Exception ex)
        {
            // A mensagem da exceção não carrega a senha (só e-mail e dados do banco).
            logger.LogError(ex, "Não foi possível redefinir a senha do administrador. O banco está no ar e com as migrations?");
            return Erro;
        }
    }
}
