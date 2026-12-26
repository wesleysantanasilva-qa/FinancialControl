using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FinancialControl.Tests;

/// <summary>Sobe a API no ambiente Production (o <see cref="ApiFactory"/> padrão roda em Development).</summary>
public class ApiFactoryProducao : ApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseEnvironment("Production");
    }
}

internal static class CookieDeSessao
{
    private const string Nome = ".AspNetCore.Identity.Application";

    /// <summary>Faz login por cookie na URL base informada e devolve o Set-Cookie da sessão, em minúsculas.</summary>
    public static async Task<string> LoginAsync(WebApplicationFactory<Program> factory, string baseAddress)
    {
        var email = await factory.CriarUsuarioAsync();
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(baseAddress),
            HandleCookies = false,
        });

        var resposta = await client.PostAsJsonAsync("/auth/login?useCookies=true",
            new { email, password = UsuariosDeTeste.Senha });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.True(resposta.Headers.TryGetValues("Set-Cookie", out var cookies), "Login não devolveu Set-Cookie.");
        var sessao = Assert.Single(cookies, c => c.StartsWith(Nome + "="));
        return sessao.ToLowerInvariant();
    }

    public static string[] Atributos(string setCookie) =>
        setCookie.Split(';', StringSplitOptions.TrimEntries).Skip(1).ToArray();
}

public class CookieDeSessaoEmDevelopmentTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Development_por_http_cookie_e_HttpOnly_sem_Secure_para_o_acesso_pela_rede_local()
    {
        var cookie = await CookieDeSessao.LoginAsync(factory, "http://192.168.0.10:5173");
        var atributos = CookieDeSessao.Atributos(cookie);

        Assert.Contains("httponly", atributos);
        Assert.Contains("samesite=lax", atributos);
        Assert.DoesNotContain("secure", atributos);
    }

    [Fact]
    public async Task Development_por_https_cookie_e_Secure_e_HttpOnly()
    {
        var cookie = await CookieDeSessao.LoginAsync(factory, "https://localhost");
        var atributos = CookieDeSessao.Atributos(cookie);

        Assert.Contains("httponly", atributos);
        Assert.Contains("secure", atributos);
    }

    [Fact]
    public async Task Development_login_por_cookie_via_http_mantem_a_sessao()
    {
        var email = await factory.CriarUsuarioAsync();
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://192.168.0.10:5173"),
        });

        var login = await client.PostAsJsonAsync("/auth/login?useCookies=true",
            new { email, password = UsuariosDeTeste.Senha });

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/me")).StatusCode);
    }
}

public class CookieDeSessaoEmProducaoTests(ApiFactoryProducao factory) : IClassFixture<ApiFactoryProducao>
{
    [Fact]
    public async Task Producao_por_https_cookie_e_Secure_HttpOnly_e_SameSite_Lax()
    {
        var cookie = await CookieDeSessao.LoginAsync(factory, "https://localhost");
        var atributos = CookieDeSessao.Atributos(cookie);

        Assert.Contains("httponly", atributos);
        Assert.Contains("secure", atributos);
        Assert.Contains("samesite=lax", atributos);
    }

    [Fact]
    public async Task Producao_mesmo_por_http_cookie_continua_Secure_e_HttpOnly()
    {
        var cookie = await CookieDeSessao.LoginAsync(factory, "http://192.168.0.10:5173");
        var atributos = CookieDeSessao.Atributos(cookie);

        Assert.Contains("httponly", atributos);
        Assert.Contains("secure", atributos);
    }
}
