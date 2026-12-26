using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinancialControl.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace FinancialControl.Tests;

public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:18").Build();

    public string ConnectionString => _db.GetConnectionString();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", _db.GetConnectionString());
        // Ignora um admin configurado na máquina (user-secrets): quem precisa dele usa ApiComAdmin.
        builder.UseSetting("Admin:Email", "");
        builder.UseSetting("Admin:Senha", "");
    }

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        // As migrations rodam antes de o host subir: a inicialização da API (admin inicial) já encontra as tabelas.
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_db.GetConnectionString()).Options;
        await using (var db = new AppDbContext(options))
            await db.Database.MigrateAsync();
        _ = Services; // sobe o host
    }

    async Task IAsyncLifetime.DisposeAsync() => await _db.DisposeAsync();
}

/// <summary>
/// Cria usuários direto pelo Identity, sem passar pela API: o registro público não existe mais.
/// </summary>
public static class UsuariosDeTeste
{
    public const string Senha = "Senha@123";

    public static string NovoEmail() => $"{Guid.NewGuid():N}@exemplo.com";

    /// <summary>Cria um usuário com e-mail único (ou o informado) e devolve o e-mail.</summary>
    public static async Task<string> CriarUsuarioAsync(this WebApplicationFactory<Program> factory,
        string? email = null, string senha = Senha, string? papel = "Usuario")
    {
        email ??= NovoEmail();
        using var scope = factory.Services.CreateScope();
        var usuarios = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var usuario = new IdentityUser { UserName = email, Email = email };
        var criado = await usuarios.CreateAsync(usuario, senha);
        Assert.True(criado.Succeeded, string.Join("; ", criado.Errors.Select(e => e.Code)));
        if (papel is not null)
        {
            var comPapel = await usuarios.AddToRoleAsync(usuario, papel);
            Assert.True(comPapel.Succeeded, string.Join("; ", comPapel.Errors.Select(e => e.Code)));
        }
        return email;
    }

    /// <summary>Faz login por token e devolve um cliente autenticado.</summary>
    public static async Task<HttpClient> ClienteLogadoAsync(this WebApplicationFactory<Program> factory,
        string email, string senha = Senha)
    {
        var client = factory.CreateClient();
        var resposta = await client.PostAsJsonAsync("/auth/login", new { email, password = senha });
        Assert.True(resposta.IsSuccessStatusCode, $"Login de {email} falhou: {(int)resposta.StatusCode}");
        var login = await resposta.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        return client;
    }

    /// <summary>Cria um usuário comum e devolve um cliente já logado com ele.</summary>
    public static async Task<HttpClient> NovoClienteAsync(this WebApplicationFactory<Program> factory) =>
        await factory.ClienteLogadoAsync(await factory.CriarUsuarioAsync());
}
