using System.Net;
using System.Net.Http.Json;
using FinancialControl.Web;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FinancialControl.Tests;

/// <summary>Logger que guarda o que foi registrado.</summary>
public sealed class LoggerDeTeste : ILogger
{
    public List<(LogLevel Nivel, string Mensagem)> Registros { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) => Registros.Add((logLevel, formatter(state, exception)));
}

/// <summary>
/// Primeiro admin a partir de Admin:Email e Admin:Senha. A API destes testes sobe sem essa configuração;
/// cada teste chama a inicialização com a configuração que quer testar.
/// </summary>
public class AdminInicialTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static IConfiguration Configuracao(string? email, string? senha) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Admin:Email"] = email, ["Admin:Senha"] = senha })
            .Build();

    private async Task<LoggerDeTeste> GarantirAsync(string? email, string? senha)
    {
        var logger = new LoggerDeTeste();
        await AdminInicial.GarantirAsync(factory.Services, Configuracao(email, senha), logger);
        return logger;
    }

    private async Task<IList<string>> PapeisDeAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        var usuarios = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var usuario = await usuarios.FindByEmailAsync(email);
        return usuario is null ? [] : await usuarios.GetRolesAsync(usuario);
    }

    private async Task<int> QuantidadeDeAdminsAsync()
    {
        using var scope = factory.Services.CreateScope();
        var usuarios = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        return (await usuarios.GetUsersInRoleAsync("Admin")).Count;
    }

    private Task<HttpResponseMessage> LoginAsync(string email, string senha) =>
        factory.CreateClient().PostAsJsonAsync("/auth/login", new { email, password = senha });

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "Admin@123")]
    [InlineData("   ", "Admin@123")]
    public async Task Sem_email_configurado_nao_cria_nada_e_registra_aviso(string? email, string? senha)
    {
        var antes = await QuantidadeDeAdminsAsync();

        var logger = await GarantirAsync(email, senha);

        Assert.Equal(antes, await QuantidadeDeAdminsAsync());
        var aviso = Assert.Single(logger.Registros);
        Assert.Equal(LogLevel.Warning, aviso.Nivel);
        Assert.Contains("Admin:Email não configurado", aviso.Mensagem);
    }

    [Fact]
    public async Task Email_novo_com_senha_cria_o_admin_que_entra_e_acessa_a_administracao()
    {
        var email = UsuariosDeTeste.NovoEmail();

        var logger = await GarantirAsync(email, "Admin@123");

        Assert.Equal(["Admin"], await PapeisDeAsync(email));
        Assert.Equal(LogLevel.Information, Assert.Single(logger.Registros).Nivel);
        var admin = await factory.ClienteLogadoAsync(email, "Admin@123");
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/admin/usuarios")).StatusCode);
    }

    [Fact]
    public async Task Usuario_que_ja_existe_e_promovido_a_admin_sem_trocar_a_senha()
    {
        var email = await factory.CriarUsuarioAsync();

        var logger = await GarantirAsync(email.ToUpperInvariant(), "OutraSenha@1");

        Assert.Equal(["Admin"], await PapeisDeAsync(email));
        Assert.Collection(logger.Registros,
            r => Assert.Contains("promovido", r.Mensagem),
            r => Assert.Contains("não confere com a senha gravada", r.Mensagem));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, UsuariosDeTeste.Senha)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, "OutraSenha@1")).StatusCode);
    }

    [Fact]
    public async Task Usuario_que_ja_existe_promovido_com_a_mesma_senha_nao_registra_aviso_de_senha()
    {
        var email = await factory.CriarUsuarioAsync();

        var logger = await GarantirAsync(email, UsuariosDeTeste.Senha);

        Assert.Contains("promovido", Assert.Single(logger.Registros).Mensagem);
    }

    [Fact]
    public async Task Admin_que_ja_existe_com_senha_configurada_diferente_registra_aviso_sem_trocar_nem_mostrar_a_senha()
    {
        var email = UsuariosDeTeste.NovoEmail();
        await GarantirAsync(email, "Admin@123");

        var logger = await GarantirAsync(email, "SenhaNova@9");

        var aviso = Assert.Single(logger.Registros);
        Assert.Equal(LogLevel.Warning, aviso.Nivel);
        Assert.Contains("Admin:Senha não confere com a senha gravada", aviso.Mensagem);
        Assert.DoesNotContain("SenhaNova@9", aviso.Mensagem);
        Assert.DoesNotContain("Admin@123", aviso.Mensagem);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, "Admin@123")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, "SenhaNova@9")).StatusCode);
    }

    [Fact]
    public async Task Admin_que_ja_existe_sem_senha_configurada_nao_registra_nada()
    {
        var email = UsuariosDeTeste.NovoEmail();
        await GarantirAsync(email, "Admin@123");

        var logger = await GarantirAsync(email, null);

        Assert.Empty(logger.Registros);
    }

    [Fact]
    public async Task Conferir_a_senha_diferente_varias_vezes_nao_conta_tentativa_nem_bloqueia_o_admin()
    {
        var email = UsuariosDeTeste.NovoEmail();
        await GarantirAsync(email, "Admin@123");

        for (var i = 0; i < 6; i++) await GarantirAsync(email, "SenhaNova@9");

        using (var scope = factory.Services.CreateScope())
        {
            var usuarios = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var usuario = await usuarios.FindByEmailAsync(email);
            Assert.Equal(0, await usuarios.GetAccessFailedCountAsync(usuario!));
        }
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, "Admin@123")).StatusCode);
    }

    [Fact]
    public async Task Admin_que_ja_existe_bloqueado_registra_aviso_de_bloqueio()
    {
        var email = UsuariosDeTeste.NovoEmail();
        await GarantirAsync(email, "Admin@123");
        using (var scope = factory.Services.CreateScope())
        {
            var usuarios = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var usuario = await usuarios.FindByEmailAsync(email);
            await usuarios.SetLockoutEndDateAsync(usuario!,
                FinancialControl.Infrastructure.Usuarios.ContasDeUsuario.FimDoBloqueio);
        }

        var logger = await GarantirAsync(email, "Admin@123");

        var aviso = Assert.Single(logger.Registros);
        Assert.Equal(LogLevel.Warning, aviso.Nivel);
        Assert.Contains("está bloqueada", aviso.Mensagem);
    }

    [Fact]
    public async Task Usuario_que_ja_existe_e_promovido_mesmo_sem_senha_configurada()
    {
        var email = await factory.CriarUsuarioAsync();

        await GarantirAsync(email, null);

        Assert.Equal(["Admin"], await PapeisDeAsync(email));
    }

    [Fact]
    public async Task Rodar_de_novo_com_o_mesmo_admin_nao_muda_nada()
    {
        var email = UsuariosDeTeste.NovoEmail();
        await GarantirAsync(email, "Admin@123");
        var antes = await QuantidadeDeAdminsAsync();

        var logger = await GarantirAsync(email, "Admin@123");

        Assert.Equal(antes, await QuantidadeDeAdminsAsync());
        Assert.Empty(logger.Registros);
        Assert.Equal(["Admin"], await PapeisDeAsync(email));
    }

    [Fact]
    public async Task Email_novo_sem_senha_nao_cria_nada_e_registra_aviso()
    {
        var email = UsuariosDeTeste.NovoEmail();

        var logger = await GarantirAsync(email, null);

        Assert.Empty(await PapeisDeAsync(email));
        var aviso = Assert.Single(logger.Registros);
        Assert.Equal(LogLevel.Warning, aviso.Nivel);
        Assert.Contains("Admin:Senha não configurada", aviso.Mensagem);
    }

    [Fact]
    public async Task Senha_configurada_fraca_nao_cria_o_admin_e_o_log_nao_mostra_a_senha()
    {
        var email = UsuariosDeTeste.NovoEmail();

        var logger = await GarantirAsync(email, "fraquinha");

        Assert.Empty(await PapeisDeAsync(email));
        var erro = Assert.Single(logger.Registros);
        Assert.Equal(LogLevel.Error, erro.Nivel);
        Assert.Contains("A senha deve ter ao menos uma letra maiúscula.", erro.Mensagem);
        Assert.DoesNotContain("fraquinha", erro.Mensagem);
    }
}

/// <summary>Fixture própria: nada aqui cria admin, então a contagem reflete só a inicialização.</summary>
public class ApiSemAdminConfiguradoTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Api_que_sobe_sem_configuracao_de_admin_nao_tem_nenhum_admin()
    {
        using var scope = factory.Services.CreateScope();
        var usuarios = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();

        Assert.Empty(await usuarios.GetUsersInRoleAsync("Admin"));
    }
}
