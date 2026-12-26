using System.Net;
using System.Net.Http.Json;
using FinancialControl.Infrastructure.Usuarios;
using FinancialControl.Web;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FinancialControl.Tests;

/// <summary>
/// Comando "redefinir-senha-admin": recupera o acesso do admin no banco local de desenvolvimento.
/// Cada teste chama o comando com a configuração e o ambiente que quer testar.
/// </summary>
public class RedefinirSenhaAdminTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string SenhaNova = "SenhaNova@9";

    private sealed class Ambiente(string nome) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = nome;
        public string ApplicationName { get; set; } = "FinancialControl.Web";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static IConfiguration Configuracao(string? email, string? senha) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Admin:Email"] = email, ["Admin:Senha"] = senha })
            .Build();

    private async Task<(int Codigo, LoggerDeTeste Logger)> ExecutarAsync(string? email, string? senha,
        string ambiente = "Development")
    {
        var logger = new LoggerDeTeste();
        var codigo = await RedefinirSenhaAdmin.ExecutarAsync(factory.Services, Configuracao(email, senha),
            new Ambiente(ambiente), logger);
        return (codigo, logger);
    }

    private Task<HttpResponseMessage> LoginAsync(string email, string senha) =>
        factory.CreateClient().PostAsJsonAsync("/auth/login", new { email, password = senha });

    private async Task<T> ComUsuariosAsync<T>(Func<UserManager<IdentityUser>, Task<T>> acao)
    {
        using var scope = factory.Services.CreateScope();
        return await acao(scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>());
    }

    private Task<IList<string>> PapeisDeAsync(string email) => ComUsuariosAsync(async u =>
    {
        var usuario = await u.FindByEmailAsync(email);
        return usuario is null ? (IList<string>)[] : await u.GetRolesAsync(usuario);
    });

    private Task BloquearPeloAdminAsync(string email) => ComUsuariosAsync(async u =>
    {
        var usuario = await u.FindByEmailAsync(email);
        await u.SetLockoutEnabledAsync(usuario!, true);
        return await u.SetLockoutEndDateAsync(usuario!, ContasDeUsuario.FimDoBloqueio);
    });

    private static void SemSenhaNoLog(LoggerDeTeste logger, params string[] senhas)
    {
        foreach (var (_, mensagem) in logger.Registros)
            foreach (var senha in senhas)
                Assert.DoesNotContain(senha, mensagem);
    }

    [Fact]
    public async Task Admin_existente_tem_a_senha_trocada_e_entra_so_com_a_nova()
    {
        var email = await factory.CriarUsuarioAsync(papel: "Admin");

        var (codigo, logger) = await ExecutarAsync(email, SenhaNova);

        Assert.Equal(RedefinirSenhaAdmin.Sucesso, codigo);
        var registro = Assert.Single(logger.Registros);
        Assert.Equal(LogLevel.Information, registro.Nivel);
        Assert.Contains("redefinida", registro.Mensagem);
        SemSenhaNoLog(logger, SenhaNova, UsuariosDeTeste.Senha);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, SenhaNova)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, UsuariosDeTeste.Senha)).StatusCode);
        Assert.Equal(["Admin"], await PapeisDeAsync(email));
    }

    [Fact]
    public async Task Email_com_maiusculas_e_espacos_encontra_a_conta_existente()
    {
        var email = await factory.CriarUsuarioAsync(papel: "Admin");

        var (codigo, _) = await ExecutarAsync($"  {email.ToUpperInvariant()}  ", SenhaNova);

        Assert.Equal(RedefinirSenhaAdmin.Sucesso, codigo);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, SenhaNova)).StatusCode);
    }

    [Fact]
    public async Task Usuario_comum_existente_vira_admin_com_a_senha_nova()
    {
        var email = await factory.CriarUsuarioAsync();

        var (codigo, _) = await ExecutarAsync(email, SenhaNova);

        Assert.Equal(RedefinirSenhaAdmin.Sucesso, codigo);
        Assert.Equal(["Admin"], await PapeisDeAsync(email));
        var admin = await factory.ClienteLogadoAsync(email, SenhaNova);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/admin/usuarios")).StatusCode);
    }

    [Theory]
    [InlineData("fraquinha", "A senha deve ter ao menos uma letra maiúscula.")]
    [InlineData("Ab@1", "A senha deve ter ao menos 6 caracteres.")]
    [InlineData("SemNumero@", "A senha deve ter ao menos um número.")]
    public async Task Senha_invalida_e_recusada_sem_mudar_nada_e_sem_mostrar_a_senha(string senha, string erro)
    {
        var email = await factory.CriarUsuarioAsync();
        await BloquearPeloAdminAsync(email);

        var (codigo, logger) = await ExecutarAsync(email, senha);

        Assert.Equal(RedefinirSenhaAdmin.Erro, codigo);
        var registro = Assert.Single(logger.Registros);
        Assert.Equal(LogLevel.Error, registro.Nivel);
        Assert.Contains(erro, registro.Mensagem);
        SemSenhaNoLog(logger, senha);
        // Nada mudou: continua usuário comum, bloqueado e com a senha antiga.
        Assert.Equal(["Usuario"], await PapeisDeAsync(email));
        Assert.True(await ComUsuariosAsync(async u =>
            await u.GetLockoutEndDateAsync((await u.FindByEmailAsync(email))!) == ContasDeUsuario.FimDoBloqueio));
        Assert.True(await ComUsuariosAsync(async u =>
            await u.CheckPasswordAsync((await u.FindByEmailAsync(email))!, UsuariosDeTeste.Senha)));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Testing")]
    public async Task Fora_de_Development_recusa_com_erro_e_nao_muda_nada(string ambiente)
    {
        var email = await factory.CriarUsuarioAsync(papel: "Admin");
        var novo = UsuariosDeTeste.NovoEmail();

        var (codigo, logger) = await ExecutarAsync(email, SenhaNova, ambiente);
        var (codigoNovo, _) = await ExecutarAsync(novo, SenhaNova, ambiente);

        Assert.Equal(RedefinirSenhaAdmin.Erro, codigo);
        Assert.Equal(RedefinirSenhaAdmin.Erro, codigoNovo);
        var registro = Assert.Single(logger.Registros);
        Assert.Equal(LogLevel.Error, registro.Nivel);
        Assert.Contains("só roda no ambiente Development", registro.Mensagem);
        SemSenhaNoLog(logger, SenhaNova);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, UsuariosDeTeste.Senha)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, SenhaNova)).StatusCode);
        Assert.Empty(await PapeisDeAsync(novo));
    }

    [Fact]
    public async Task Conta_bloqueada_pelo_admin_fica_desbloqueada_e_entra()
    {
        var email = await factory.CriarUsuarioAsync(papel: "Admin");
        await BloquearPeloAdminAsync(email);

        var (codigo, _) = await ExecutarAsync(email, SenhaNova);

        Assert.Equal(RedefinirSenhaAdmin.Sucesso, codigo);
        Assert.Null(await ComUsuariosAsync(async u => await u.GetLockoutEndDateAsync((await u.FindByEmailAsync(email))!)));
        var admin = await factory.ClienteLogadoAsync(email, SenhaNova);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/me")).StatusCode);
    }

    [Fact]
    public async Task Conta_bloqueada_por_tentativas_erradas_fica_desbloqueada_e_zera_o_contador()
    {
        var email = await factory.CriarUsuarioAsync(papel: "Admin");
        // O Identity bloqueia temporariamente depois de 5 tentativas erradas (padrão).
        for (var i = 0; i < 5; i++) await LoginAsync(email, "Errada@123");
        Assert.True(await ComUsuariosAsync(async u => await u.IsLockedOutAsync((await u.FindByEmailAsync(email))!)));

        var (codigo, _) = await ExecutarAsync(email, SenhaNova);

        Assert.Equal(RedefinirSenhaAdmin.Sucesso, codigo);
        Assert.False(await ComUsuariosAsync(async u => await u.IsLockedOutAsync((await u.FindByEmailAsync(email))!)));
        Assert.Equal(0, await ComUsuariosAsync(async u =>
            await u.GetAccessFailedCountAsync((await u.FindByEmailAsync(email))!)));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, SenhaNova)).StatusCode);
    }

    [Fact]
    public async Task Conta_inexistente_e_criada_como_admin_e_entra()
    {
        var email = UsuariosDeTeste.NovoEmail();

        var (codigo, logger) = await ExecutarAsync(email, SenhaNova);

        Assert.Equal(RedefinirSenhaAdmin.Sucesso, codigo);
        Assert.Contains("criada como administrador", Assert.Single(logger.Registros).Mensagem);
        SemSenhaNoLog(logger, SenhaNova);
        Assert.Equal(["Admin"], await PapeisDeAsync(email));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, SenhaNova)).StatusCode);
    }

    [Fact]
    public async Task Conta_inexistente_com_senha_invalida_nao_e_criada()
    {
        var email = UsuariosDeTeste.NovoEmail();

        var (codigo, logger) = await ExecutarAsync(email, "fraquinha");

        Assert.Equal(RedefinirSenhaAdmin.Erro, codigo);
        SemSenhaNoLog(logger, "fraquinha");
        Assert.Empty(await PapeisDeAsync(email));
        Assert.Null(await ComUsuariosAsync(u => u.FindByEmailAsync(email)));
    }

    [Theory]
    [InlineData(null, SenhaNova, "Admin:Email não configurado")]
    [InlineData("", SenhaNova, "Admin:Email não configurado")]
    [InlineData("   ", SenhaNova, "Admin:Email não configurado")]
    [InlineData("existente", null, "Admin:Senha não configurada")]
    [InlineData("existente", "", "Admin:Senha não configurada")]
    public async Task Sem_email_ou_sem_senha_configurados_sai_com_erro_sem_mudar_nada(
        string? email, string? senha, string mensagem)
    {
        var existente = await factory.CriarUsuarioAsync(papel: "Admin");
        if (email == "existente") email = existente;

        var (codigo, logger) = await ExecutarAsync(email, senha);

        Assert.Equal(RedefinirSenhaAdmin.Erro, codigo);
        Assert.Contains(mensagem, Assert.Single(logger.Registros).Mensagem);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(existente, UsuariosDeTeste.Senha)).StatusCode);
    }

    [Fact]
    public async Task Rodar_duas_vezes_com_a_mesma_senha_continua_funcionando()
    {
        var email = await factory.CriarUsuarioAsync(papel: "Admin");

        await ExecutarAsync(email, SenhaNova);
        var (codigo, _) = await ExecutarAsync(email, SenhaNova);

        Assert.Equal(RedefinirSenhaAdmin.Sucesso, codigo);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, SenhaNova)).StatusCode);
    }

    [Theory]
    [InlineData(new[] { "redefinir-senha-admin" }, true)]
    [InlineData(new[] { "REDEFINIR-SENHA-ADMIN" }, true)]
    [InlineData(new[] { "--urls", "http://localhost:5000", "redefinir-senha-admin" }, true)]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "redefinir-senha" }, false)]
    public void Comando_so_e_reconhecido_pelo_nome_exato(string[] args, bool esperado)
    {
        Assert.Equal(esperado, RedefinirSenhaAdmin.FoiPedido(args));
    }
}
