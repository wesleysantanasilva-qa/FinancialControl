using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace FinancialControl.Tests;

public class AuthTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Senha = UsuariosDeTeste.Senha;
    private readonly HttpClient _client = factory.CreateClient();

    private Task<string> CadastrarAsync() => factory.CriarUsuarioAsync();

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

    // ---- Registro público desativado ----

    [Fact]
    public async Task Registro_publico_sem_login_e_recusado_e_nao_cria_usuario()
    {
        var email = UsuariosDeTeste.NovoEmail();

        var response = await _client.PostAsJsonAsync("/auth/register", new { email, password = Senha });

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, Senha)).StatusCode);
    }

    [Fact]
    public async Task Registro_por_usuario_logado_tambem_e_recusado()
    {
        var logado = await factory.NovoClienteAsync();
        var email = UsuariosDeTeste.NovoEmail();

        var response = await logado.PostAsJsonAsync("/auth/register", new { email, password = Senha });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, Senha)).StatusCode);
    }

    // ---- Sessão ----

    [Fact]
    public async Task Logout_encerra_a_sessao_por_cookie()
    {
        var email = await CadastrarAsync();
        var login = await _client.PostAsJsonAsync("/auth/login?useCookies=true", new { email, password = Senha });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/me")).StatusCode);

        var logout = await _client.PostAsync("/auth/logout", null);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/me")).StatusCode);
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
