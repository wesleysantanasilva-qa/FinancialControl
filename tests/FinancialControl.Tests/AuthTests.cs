using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinancialControl.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace FinancialControl.Tests;

public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:18").Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("ConnectionStrings:Default", _db.GetConnectionString());

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync() => await _db.DisposeAsync();
}

public class AuthTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Senha = "Senha@123";
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<string> CadastrarAsync()
    {
        var email = $"{Guid.NewGuid():N}@exemplo.com";
        var response = await _client.PostAsJsonAsync("/auth/register", new { email, password = Senha });
        response.EnsureSuccessStatusCode();
        return email;
    }

    private Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        _client.PostAsJsonAsync("/auth/login", new { email, password });

    [Fact]
    public async Task Usuario_cadastrado_acessa_seus_dados()
    {
        var email = await CadastrarAsync();
        var login = await (await LoginAsync(email, Senha)).Content.ReadFromJsonAsync<JsonElement>();

        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        var me = await _client.GetFromJsonAsync<JsonElement>("/me");

        Assert.Equal(email, me.GetProperty("email").GetString());
    }

    [Fact]
    public async Task Sem_login_retorna_401()
    {
        var response = await _client.GetAsync("/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Senha_errada_e_email_inexistente_tem_a_mesma_resposta()
    {
        var email = await CadastrarAsync();

        var senhaErrada = await LoginAsync(email, "Errada@123");
        var inexistente = await LoginAsync("ninguem@exemplo.com", Senha);

        Assert.Equal(HttpStatusCode.Unauthorized, senhaErrada.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, inexistente.StatusCode);
        var a = await senhaErrada.Content.ReadFromJsonAsync<JsonElement>();
        var b = await inexistente.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(a.GetProperty("detail").GetString(), b.GetProperty("detail").GetString());
    }
}