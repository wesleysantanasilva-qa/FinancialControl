using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using FinancialControl.Web;
using Microsoft.AspNetCore.Hosting;

namespace FinancialControl.Tests;

/// <summary>API com o primeiro admin criado na inicialização, a partir de Admin:Email e Admin:Senha.</summary>
public class ApiComAdmin : ApiFactory
{
    public const string EmailAdmin = "admin-testes@exemplo.com";
    public const string SenhaAdmin = "Admin@123";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Admin:Email", EmailAdmin);
        builder.UseSetting("Admin:Senha", SenhaAdmin);
    }

    public Task<HttpClient> AdminAsync() => this.ClienteLogadoAsync(EmailAdmin, SenhaAdmin);
}

/// <summary>Quem pode chamar os endpoints de administração, e o que o admin não pode ver.</summary>
public class AdminAcessoTests(ApiComAdmin factory) : IClassFixture<ApiComAdmin>
{
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");

    /// <summary>Todos os endpoints de /admin/usuarios, com um corpo válido quando pedem um.</summary>
    public static TheoryData<string, string> EndpointsDeAdmin => new()
    {
        { "GET", "/admin/usuarios" },
        { "POST", "/admin/usuarios" },
        { "POST", "/admin/usuarios/{id}/bloquear" },
        { "POST", "/admin/usuarios/{id}/desbloquear" },
        { "POST", "/admin/usuarios/{id}/senha" },
        { "PUT", "/admin/usuarios/{id}/papel" },
    };

    private static HttpRequestMessage Requisicao(string metodo, string rota, string id)
    {
        var request = new HttpRequestMessage(new HttpMethod(metodo), rota.Replace("{id}", id));
        if (metodo != "GET")
            request.Content = JsonContent.Create(new
            {
                email = UsuariosDeTeste.NovoEmail(), senha = "Outra@456", papel = "Admin",
            });
        return request;
    }

    [Theory]
    [MemberData(nameof(EndpointsDeAdmin))]
    public async Task Usuario_comum_recebe_403_nos_endpoints_de_administracao(string metodo, string rota)
    {
        var comum = await factory.NovoClienteAsync();
        var alvoEmail = await factory.CriarUsuarioAsync();
        var alvoId = await IdDoUsuarioAsync(alvoEmail);

        var response = await comum.SendAsync(Requisicao(metodo, rota, alvoId));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(EndpointsDeAdmin))]
    public async Task Sem_login_os_endpoints_de_administracao_retornam_401(string metodo, string rota)
    {
        var anonimo = factory.CreateClient();

        var response = await anonimo.SendAsync(Requisicao(metodo, rota, Guid.NewGuid().ToString()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Usuario_comum_nao_consegue_se_promover_nem_criar_usuario()
    {
        var emailComum = await factory.CriarUsuarioAsync();
        var comum = await factory.ClienteLogadoAsync(emailComum);
        var meuId = await IdDoUsuarioAsync(emailComum);
        var novoEmail = UsuariosDeTeste.NovoEmail();

        var promover = await comum.PutAsJsonAsync($"/admin/usuarios/{meuId}/papel", new { papel = "Admin" });
        var criar = await comum.PostAsJsonAsync("/admin/usuarios", new { email = novoEmail, senha = "Outra@456" });

        Assert.Equal(HttpStatusCode.Forbidden, promover.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, criar.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await comum.GetAsync("/admin/usuarios")).StatusCode);
        var login = await factory.CreateClient().PostAsJsonAsync("/auth/login",
            new { email = novoEmail, password = "Outra@456" });
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    // ---- O admin não vê dados financeiros de outro usuário ----

    [Fact]
    public async Task Admin_nao_le_receitas_despesas_nem_saldo_de_outro_usuario()
    {
        var ana = await factory.NovoClienteAsync();
        ana.DefaultRequestHeaders.Add(RelogioDoUsuario.Cabecalho, "America/Sao_Paulo");
        var receita = await ana.PostAsJsonAsync("/receitas",
            new { descricao = "Salário da Ana", categoriaId = Salario, valor = 5000.00m, data = "2027-03-05" });
        var despesa = await ana.PostAsJsonAsync("/despesas",
            new { descricao = "Aluguel da Ana", categoriaId = Moradia, valor = 1500.00m, vencimento = "2027-03-10" });
        Assert.Equal(HttpStatusCode.Created, receita.StatusCode);
        Assert.Equal(HttpStatusCode.Created, despesa.StatusCode);
        var receitaId = (await receita.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        var despesaId = (await despesa.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();

        var admin = await factory.AdminAsync();
        admin.DefaultRequestHeaders.Add(RelogioDoUsuario.Cabecalho, "America/Sao_Paulo");

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/receitas/{receitaId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/despesas/{despesaId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.PutAsJsonAsync($"/receitas/{receitaId}",
                new { descricao = "Alterada", categoriaId = Salario, valor = 1m, data = "2027-03-05" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/despesas/{despesaId}")).StatusCode);
        Assert.Empty((await admin.GetFromJsonAsync<List<JsonElement>>("/receitas"))!);
        Assert.Empty((await admin.GetFromJsonAsync<List<JsonElement>>("/despesas"))!);
        var saldo = await admin.GetFromJsonAsync<JsonElement>("/saldo?mes=2027-03");
        Assert.Equal(0m, saldo.GetProperty("totalReceitas").GetDecimal());
        Assert.Equal(0m, saldo.GetProperty("totalDespesas").GetDecimal());
        Assert.Equal(0m, saldo.GetProperty("saldoProjetado").GetDecimal());

        // A Ana continua vendo os próprios dados, intactos.
        var saldoDaAna = await ana.GetFromJsonAsync<JsonElement>("/saldo?mes=2027-03");
        Assert.Equal(3500.00m, saldoDaAna.GetProperty("saldoProjetado").GetDecimal()); // 5000,00 − 1500,00
        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync($"/despesas/{despesaId}")).StatusCode);
    }

    [Fact]
    public async Task Listagem_de_usuarios_nao_expoe_dados_financeiros_nem_senha()
    {
        var email = await factory.CriarUsuarioAsync();
        var admin = await factory.AdminAsync();

        var usuarios = await admin.GetFromJsonAsync<List<JsonElement>>("/admin/usuarios");

        var usuario = Assert.Single(usuarios!, u => u.GetProperty("email").GetString() == email);
        var campos = usuario.EnumerateObject().Select(p => p.Name).Order().ToList();
        Assert.Equal(["bloqueado", "email", "id", "papel"], campos);
    }

    private async Task<string> IdDoUsuarioAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        var usuarios = scope.ServiceProvider
            .GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Microsoft.AspNetCore.Identity.IdentityUser>>();
        return (await usuarios.FindByEmailAsync(email))!.Id;
    }
}
