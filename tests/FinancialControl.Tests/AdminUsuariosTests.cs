using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialControl.Tests;

/// <summary>Ações do admin em /admin/usuarios: listar, criar, bloquear, desbloquear, redefinir senha e papel.</summary>
public class AdminUsuariosTests(ApiComAdmin factory) : IClassFixture<ApiComAdmin>
{
    private const string Senha = UsuariosDeTeste.Senha;

    private record UsuarioJson(string Id, string Email, string Papel, bool Bloqueado);

    private static async Task<string?> DetalheAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    private Task<HttpResponseMessage> LoginAsync(string email, string senha) =>
        factory.CreateClient().PostAsJsonAsync("/auth/login", new { email, password = senha });

    private static async Task<UsuarioJson> CriarOkAsync(HttpClient admin, string email, string senha = Senha,
        string? papel = null)
    {
        var response = await admin.PostAsJsonAsync("/admin/usuarios", new { email, senha, papel });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<UsuarioJson>())!;
    }

    private async Task<string> IdDoAdminAsync()
    {
        using var scope = factory.Services.CreateScope();
        var usuarios = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        return (await usuarios.FindByEmailAsync(ApiComAdmin.EmailAdmin))!.Id;
    }

    // ---- Listar ----

    [Fact]
    public async Task Lista_traz_o_admin_e_os_usuarios_com_papel_e_situacao()
    {
        var email = await factory.CriarUsuarioAsync();
        var admin = await factory.AdminAsync();

        var usuarios = (await admin.GetFromJsonAsync<List<UsuarioJson>>("/admin/usuarios"))!;

        var oAdmin = Assert.Single(usuarios, u => u.Email == ApiComAdmin.EmailAdmin);
        var comum = Assert.Single(usuarios, u => u.Email == email);
        Assert.Equal(("Admin", false), (oAdmin.Papel, oAdmin.Bloqueado));
        Assert.Equal(("Usuario", false), (comum.Papel, comum.Bloqueado));
    }

    // ---- Criar ----

    [Fact]
    public async Task Admin_cria_usuario_com_senha_temporaria_que_consegue_entrar()
    {
        var admin = await factory.AdminAsync();
        var email = UsuariosDeTeste.NovoEmail();

        var criado = await CriarOkAsync(admin, $"  {email}  ", "Temporaria@1");

        Assert.Equal(email, criado.Email);
        Assert.Equal("Usuario", criado.Papel);
        Assert.False(criado.Bloqueado);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, "Temporaria@1")).StatusCode);
        var novo = await factory.ClienteLogadoAsync(email, "Temporaria@1");
        Assert.Equal(HttpStatusCode.Forbidden, (await novo.GetAsync("/admin/usuarios")).StatusCode);
        Assert.Equal("Usuario", (await novo.GetFromJsonAsync<JsonElement>("/me")).GetProperty("papel").GetString());
    }

    [Fact]
    public async Task Admin_cria_outro_admin_que_acessa_a_administracao()
    {
        var admin = await factory.AdminAsync();
        var email = UsuariosDeTeste.NovoEmail();

        var criado = await CriarOkAsync(admin, email, papel: "admin");

        Assert.Equal("Admin", criado.Papel);
        var novoAdmin = await factory.ClienteLogadoAsync(email);
        Assert.Equal(HttpStatusCode.OK, (await novoAdmin.GetAsync("/admin/usuarios")).StatusCode);
    }

    [Fact]
    public async Task Email_repetido_e_recusado_sem_criar_outra_conta()
    {
        var admin = await factory.AdminAsync();
        var email = await factory.CriarUsuarioAsync();

        var response = await admin.PostAsJsonAsync("/admin/usuarios",
            new { email = email.ToUpperInvariant(), senha = "Outra@456" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Este e-mail já está cadastrado.", await DetalheAsync(response));
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, "Outra@456")).StatusCode);
    }

    [Theory]
    [InlineData("Abc@1", "A senha deve ter ao menos 6 caracteres.")]
    [InlineData("senha@123", "A senha deve ter ao menos uma letra maiúscula.")]
    [InlineData("SENHA@123", "A senha deve ter ao menos uma letra minúscula.")]
    [InlineData("Senha@abc", "A senha deve ter ao menos um número.")]
    [InlineData("Senha1234", "A senha deve ter ao menos um símbolo.")]
    public async Task Senha_temporaria_fraca_e_recusada_com_a_regra_de_senha(string senha, string mensagem)
    {
        var admin = await factory.AdminAsync();
        var email = UsuariosDeTeste.NovoEmail();

        var response = await admin.PostAsJsonAsync("/admin/usuarios", new { email, senha });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(mensagem, await DetalheAsync(response));
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, senha)).StatusCode);
    }

    [Fact]
    public async Task Senha_com_varios_problemas_lista_todas_as_regras_que_faltam()
    {
        var admin = await factory.AdminAsync();

        var response = await admin.PostAsJsonAsync("/admin/usuarios",
            new { email = UsuariosDeTeste.NovoEmail(), senha = "abc" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("A senha deve ter ao menos 6 caracteres. A senha deve ter ao menos um símbolo. " +
                     "A senha deve ter ao menos um número. A senha deve ter ao menos uma letra maiúscula.",
            await DetalheAsync(response));
    }

    [Theory]
    [InlineData(null, "Senha@123", "Informe o e-mail.")]
    [InlineData("   ", "Senha@123", "Informe o e-mail.")]
    [InlineData("sem-arroba", "Senha@123", "E-mail inválido.")]
    [InlineData("novo@exemplo.com", null, "Informe a senha.")]
    [InlineData("novo@exemplo.com", "", "Informe a senha.")]
    public async Task Email_ou_senha_ausentes_ou_invalidos_sao_recusados(string? email, string? senha, string mensagem)
    {
        var admin = await factory.AdminAsync();

        var response = await admin.PostAsJsonAsync("/admin/usuarios", new { email, senha });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(mensagem, await DetalheAsync(response));
    }

    [Fact]
    public async Task Papel_desconhecido_e_recusado()
    {
        var admin = await factory.AdminAsync();
        var email = UsuariosDeTeste.NovoEmail();

        var response = await admin.PostAsJsonAsync("/admin/usuarios", new { email, senha = Senha, papel = "Dono" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Papel inválido: use Admin ou Usuario.", await DetalheAsync(response));
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, Senha)).StatusCode);
    }

    // ---- Bloquear e desbloquear ----

    [Fact]
    public async Task Usuario_bloqueado_nao_entra_e_perde_a_sessao_aberta()
    {
        var admin = await factory.AdminAsync();
        var criado = await CriarOkAsync(admin, UsuariosDeTeste.NovoEmail());
        var sessaoAberta = await factory.ClienteLogadoAsync(criado.Email);

        var response = await admin.PostAsync($"/admin/usuarios/{criado.Id}/bloquear", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<UsuarioJson>())!.Bloqueado);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(criado.Email, Senha)).StatusCode);
        var recusada = await sessaoAberta.GetAsync("/receitas");
        Assert.Equal(HttpStatusCode.Unauthorized, recusada.StatusCode);
        Assert.Equal("Sua conta está bloqueada.", await DetalheAsync(recusada));
    }

    [Fact]
    public async Task Usuario_desbloqueado_volta_a_entrar()
    {
        var admin = await factory.AdminAsync();
        var criado = await CriarOkAsync(admin, UsuariosDeTeste.NovoEmail());
        await admin.PostAsync($"/admin/usuarios/{criado.Id}/bloquear", null);

        var response = await admin.PostAsync($"/admin/usuarios/{criado.Id}/desbloquear", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await response.Content.ReadFromJsonAsync<UsuarioJson>())!.Bloqueado);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(criado.Email, Senha)).StatusCode);
    }

    [Fact]
    public async Task Bloquear_duas_vezes_e_desbloquear_quem_nao_esta_bloqueado_nao_dao_erro()
    {
        var admin = await factory.AdminAsync();
        var criado = await CriarOkAsync(admin, UsuariosDeTeste.NovoEmail());

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/admin/usuarios/{criado.Id}/desbloquear", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/admin/usuarios/{criado.Id}/bloquear", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/admin/usuarios/{criado.Id}/bloquear", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(criado.Email, Senha)).StatusCode);
    }

    [Fact]
    public async Task Admin_nao_pode_bloquear_a_si_mesmo()
    {
        var admin = await factory.AdminAsync();
        var meuId = await IdDoAdminAsync();

        var response = await admin.PostAsync($"/admin/usuarios/{meuId}/bloquear", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Você não pode bloquear a si mesmo.", await DetalheAsync(response));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/admin/usuarios")).StatusCode);
    }

    [Fact]
    public async Task Admin_pode_bloquear_outro_admin()
    {
        var admin = await factory.AdminAsync();
        var outroAdmin = await CriarOkAsync(admin, UsuariosDeTeste.NovoEmail(), papel: "Admin");

        var response = await admin.PostAsync($"/admin/usuarios/{outroAdmin.Id}/bloquear", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(outroAdmin.Email, Senha)).StatusCode);
    }

    [Fact]
    public async Task Bloqueio_pelo_admin_nao_se_confunde_com_as_tentativas_de_senha_errada()
    {
        var admin = await factory.AdminAsync();
        var criado = await CriarOkAsync(admin, UsuariosDeTeste.NovoEmail());
        // 5 tentativas erradas disparam o lockout temporário do Identity (5 minutos).
        for (var i = 0; i < 5; i++) await LoginAsync(criado.Email, "Errada@123");
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(criado.Email, Senha)).StatusCode);

        var usuarios = (await admin.GetFromJsonAsync<List<UsuarioJson>>("/admin/usuarios"))!;

        Assert.False(Assert.Single(usuarios, u => u.Id == criado.Id).Bloqueado);
    }

    // ---- Redefinir senha ----

    [Fact]
    public async Task Redefinir_senha_troca_a_senha_antiga_pela_nova()
    {
        var admin = await factory.AdminAsync();
        var criado = await CriarOkAsync(admin, UsuariosDeTeste.NovoEmail());

        var response = await admin.PostAsJsonAsync($"/admin/usuarios/{criado.Id}/senha", new { senha = "Nova@2027" });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(criado.Email, Senha)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(criado.Email, "Nova@2027")).StatusCode);
    }

    [Theory]
    [InlineData("fraca", "A senha deve ter ao menos 6 caracteres. A senha deve ter ao menos um símbolo. " +
                         "A senha deve ter ao menos um número. A senha deve ter ao menos uma letra maiúscula.")]
    [InlineData("Senha1234", "A senha deve ter ao menos um símbolo.")]
    [InlineData("", "Informe a senha.")]
    [InlineData(null, "Informe a senha.")]
    public async Task Redefinir_com_senha_fraca_ou_vazia_e_recusado_e_mantem_a_senha_antiga(string? senha,
        string mensagem)
    {
        var admin = await factory.AdminAsync();
        var criado = await CriarOkAsync(admin, UsuariosDeTeste.NovoEmail());

        var response = await admin.PostAsJsonAsync($"/admin/usuarios/{criado.Id}/senha", new { senha });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(mensagem, await DetalheAsync(response));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(criado.Email, Senha)).StatusCode);
    }

    // ---- Papel ----

    [Fact]
    public async Task Promover_usuario_a_admin_e_rebaixar_de_volta()
    {
        var admin = await factory.AdminAsync();
        var criado = await CriarOkAsync(admin, UsuariosDeTeste.NovoEmail());

        var promover = await admin.PutAsJsonAsync($"/admin/usuarios/{criado.Id}/papel", new { papel = "Admin" });
        Assert.Equal("Admin", (await promover.Content.ReadFromJsonAsync<UsuarioJson>())!.Papel);
        var comoAdmin = await factory.ClienteLogadoAsync(criado.Email);
        Assert.Equal(HttpStatusCode.OK, (await comoAdmin.GetAsync("/admin/usuarios")).StatusCode);

        var rebaixar = await admin.PutAsJsonAsync($"/admin/usuarios/{criado.Id}/papel", new { papel = "Usuario" });
        Assert.Equal("Usuario", (await rebaixar.Content.ReadFromJsonAsync<UsuarioJson>())!.Papel);
        var comoUsuario = await factory.ClienteLogadoAsync(criado.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await comoUsuario.GetAsync("/admin/usuarios")).StatusCode);
    }

    [Theory]
    [InlineData("Dono")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Papel_invalido_ao_trocar_e_recusado(string? papel)
    {
        var admin = await factory.AdminAsync();
        var criado = await CriarOkAsync(admin, UsuariosDeTeste.NovoEmail());

        var response = await admin.PutAsJsonAsync($"/admin/usuarios/{criado.Id}/papel", new { papel });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Papel inválido: use Admin ou Usuario.", await DetalheAsync(response));
    }

    // ---- Usuário inexistente ----

    [Fact]
    public async Task Acoes_sobre_usuario_inexistente_retornam_404()
    {
        var admin = await factory.AdminAsync();
        var id = Guid.NewGuid();

        var respostas = new[]
        {
            await admin.PostAsync($"/admin/usuarios/{id}/bloquear", null),
            await admin.PostAsync($"/admin/usuarios/{id}/desbloquear", null),
            await admin.PostAsJsonAsync($"/admin/usuarios/{id}/senha", new { senha = "Nova@2027" }),
            await admin.PutAsJsonAsync($"/admin/usuarios/{id}/papel", new { papel = "Admin" }),
        };

        foreach (var r in respostas)
        {
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            Assert.Equal("Usuário não encontrado.", await DetalheAsync(r));
        }
    }
}

/// <summary>
/// "Não remover o último admin". Fixture própria: aqui o único admin é o da configuração.
/// </summary>
public class AdminUltimoAdminTests(ApiComAdmin factory) : IClassFixture<ApiComAdmin>
{
    private const string MensagemUltimoAdmin = "Não é possível remover o último administrador ativo.";

    private record UsuarioJson(string Id, string Email, string Papel, bool Bloqueado);

    [Fact]
    public async Task Ultimo_admin_nao_pode_ser_rebaixado_mas_com_outro_admin_ativo_pode()
    {
        var admin = await factory.AdminAsync();
        var todos = (await admin.GetFromJsonAsync<List<UsuarioJson>>("/admin/usuarios"))!;
        var eu = Assert.Single(todos, u => u.Email == ApiComAdmin.EmailAdmin);
        Assert.Single(todos, u => u.Papel == "Admin");

        // Sozinho: não pode deixar de ser admin.
        var sozinho = await admin.PutAsJsonAsync($"/admin/usuarios/{eu.Id}/papel", new { papel = "Usuario" });
        Assert.Equal(HttpStatusCode.Conflict, sozinho.StatusCode);
        Assert.Equal(MensagemUltimoAdmin,
            (await sozinho.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());

        // Um segundo admin, bloqueado, não conta como admin ativo.
        var criado = await admin.PostAsJsonAsync("/admin/usuarios",
            new { email = UsuariosDeTeste.NovoEmail(), senha = UsuariosDeTeste.Senha, papel = "Admin" });
        var segundo = (await criado.Content.ReadFromJsonAsync<UsuarioJson>())!;
        await admin.PostAsync($"/admin/usuarios/{segundo.Id}/bloquear", null);
        var comBloqueado = await admin.PutAsJsonAsync($"/admin/usuarios/{eu.Id}/papel", new { papel = "Usuario" });
        Assert.Equal(HttpStatusCode.Conflict, comBloqueado.StatusCode);

        // Com o segundo admin ativo, o primeiro pode virar usuário comum.
        await admin.PostAsync($"/admin/usuarios/{segundo.Id}/desbloquear", null);
        var rebaixado = await admin.PutAsJsonAsync($"/admin/usuarios/{eu.Id}/papel", new { papel = "Usuario" });
        Assert.Equal(HttpStatusCode.OK, rebaixado.StatusCode);

        // Agora o segundo é o último admin ativo: também não pode ser rebaixado.
        var segundoAdmin = await factory.ClienteLogadoAsync(segundo.Email);
        var ultimo = await segundoAdmin.PutAsJsonAsync($"/admin/usuarios/{segundo.Id}/papel", new { papel = "Usuario" });
        Assert.Equal(HttpStatusCode.Conflict, ultimo.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await factory.AdminAsync()).GetAsync("/admin/usuarios")).StatusCode);

        // Devolve o papel ao admin da configuração.
        Assert.Equal(HttpStatusCode.OK,
            (await segundoAdmin.PutAsJsonAsync($"/admin/usuarios/{eu.Id}/papel", new { papel = "Admin" })).StatusCode);
    }
}
