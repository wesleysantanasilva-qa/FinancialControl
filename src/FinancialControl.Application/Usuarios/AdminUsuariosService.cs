using FinancialControl.Domain.Usuarios;

namespace FinancialControl.Application.Usuarios;

/// <summary>Uma conta de acesso, sem senha nem dados financeiros.</summary>
public sealed record ContaDeUsuario(string Id, string Email, string Papel, bool Bloqueado)
{
    public bool AdminAtivo => Papel == Papeis.Admin && !Bloqueado;
}

/// <summary>Acesso às contas (implementado com o ASP.NET Core Identity na Infrastructure).</summary>
public interface IContasDeUsuario
{
    Task<List<ContaDeUsuario>> ListarAsync(CancellationToken ct = default);
    Task<ContaDeUsuario?> ObterAsync(string id, CancellationToken ct = default);
    Task<ContaDeUsuario?> ObterPorEmailAsync(string email, CancellationToken ct = default);

    /// <summary>Cria a conta com a regra de senha do Identity. Devolve as mensagens de erro, vazia se deu certo.</summary>
    Task<IReadOnlyList<string>> CriarAsync(string email, string senha, string papel, CancellationToken ct = default);

    Task BloquearAsync(string id, CancellationToken ct = default);
    Task DesbloquearAsync(string id, CancellationToken ct = default);

    /// <summary>Troca a senha com a regra de senha do Identity. Devolve as mensagens de erro, vazia se deu certo.</summary>
    Task<IReadOnlyList<string>> RedefinirSenhaAsync(string id, string senha, CancellationToken ct = default);

    Task DefinirPapelAsync(string id, string papel, CancellationToken ct = default);
    Task<int> ContarAdminsAtivosAsync(CancellationToken ct = default);

    /// <summary>Falso se a conta não existe ou está bloqueada: a sessão dela deve ser recusada.</summary>
    Task<bool> EstaAtivaAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// Confere a senha com a gravada, sem login: não conta como tentativa errada nem bloqueia a conta.
    /// </summary>
    Task<bool> SenhaConfereAsync(string id, string senha, CancellationToken ct = default);
}

public enum ErroUsuario
{
    NaoEncontrado,
    EmailObrigatorio,
    SenhaObrigatoria,
    PapelInvalido,
    /// <summary>Recusado pelo Identity (senha fraca, e-mail repetido ou inválido); ver Mensagens.</summary>
    Recusado,
    BloquearASiMesmo,
    UltimoAdmin,
}

public sealed record ResultadoUsuario(ContaDeUsuario? Conta, ErroUsuario? Erro, IReadOnlyList<string> Mensagens)
{
    public bool Sucesso => Erro is null;
    public static ResultadoUsuario Ok(ContaDeUsuario? conta = null) => new(conta, null, []);
    public static ResultadoUsuario Falha(ErroUsuario erro, IReadOnlyList<string>? mensagens = null) =>
        new(null, erro, mensagens ?? []);
}

public enum ResultadoAdminInicial
{
    /// <summary>Admin:Email não configurado: nada foi criado.</summary>
    SemConfiguracao,
    /// <summary>O e-mail não existe e Admin:Senha não foi configurada: nada foi criado.</summary>
    SemSenha,
    /// <summary>O Identity recusou o e-mail ou a senha configurados (ver mensagens): nada foi criado.</summary>
    Recusado,
    Criado,
    Promovido,
    JaEraAdmin,
}

/// <summary>
/// Resultado da garantia do admin inicial. SenhaDiferente e Bloqueado só valem para conta que já existia:
/// a senha configurada não confere com a gravada (que não é trocada) ou a conta está bloqueada pelo admin.
/// </summary>
public sealed record AdminInicialGarantido(
    ResultadoAdminInicial Resultado,
    IReadOnlyList<string>? Mensagens = null,
    bool SenhaDiferente = false,
    bool Bloqueado = false)
{
    public IReadOnlyList<string> Mensagens { get; } = Mensagens ?? [];
}

public enum ResultadoRedefinicaoAdmin
{
    /// <summary>Admin:Email não configurado: nada mudou.</summary>
    SemEmail,
    /// <summary>Admin:Senha não configurada: nada mudou.</summary>
    SemSenha,
    /// <summary>O Identity recusou a senha (ou o e-mail, na criação); ver mensagens. Nada mudou.</summary>
    Recusado,
    /// <summary>A conta não existia e foi criada como admin.</summary>
    Criado,
    /// <summary>A conta existia: senha trocada, bloqueio e tentativas erradas limpos, papel Admin garantido.</summary>
    Redefinido,
}

public sealed record AdminRedefinido(ResultadoRedefinicaoAdmin Resultado, IReadOnlyList<string>? Mensagens = null)
{
    public IReadOnlyList<string> Mensagens { get; } = Mensagens ?? [];
    public bool Sucesso => Resultado is ResultadoRedefinicaoAdmin.Criado or ResultadoRedefinicaoAdmin.Redefinido;
}

/// <summary>Regras da administração de usuários.</summary>
public class AdminUsuariosService(IContasDeUsuario contas)
{
    public Task<List<ContaDeUsuario>> ListarAsync(CancellationToken ct = default) => contas.ListarAsync(ct);

    /// <summary>Cria uma conta com senha temporária. Sem papel informado, nasce como usuário comum.</summary>
    public async Task<ResultadoUsuario> CriarAsync(string? email, string? senha, string? papel,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email)) return ResultadoUsuario.Falha(ErroUsuario.EmailObrigatorio);
        if (string.IsNullOrEmpty(senha)) return ResultadoUsuario.Falha(ErroUsuario.SenhaObrigatoria);
        var papelLido = papel is null ? Papeis.Usuario : Papeis.Ler(papel);
        if (papelLido is null) return ResultadoUsuario.Falha(ErroUsuario.PapelInvalido);

        var erros = await contas.CriarAsync(email.Trim(), senha, papelLido, ct);
        if (erros.Count > 0) return ResultadoUsuario.Falha(ErroUsuario.Recusado, erros);
        return ResultadoUsuario.Ok(await contas.ObterPorEmailAsync(email.Trim(), ct));
    }

    /// <summary>Bloqueia a conta: ela não entra mais e as sessões abertas passam a ser recusadas.</summary>
    public async Task<ResultadoUsuario> BloquearAsync(string id, string idDoAdmin, CancellationToken ct = default)
    {
        var conta = await contas.ObterAsync(id, ct);
        if (conta is null) return ResultadoUsuario.Falha(ErroUsuario.NaoEncontrado);
        if (conta.Id == idDoAdmin) return ResultadoUsuario.Falha(ErroUsuario.BloquearASiMesmo);
        if (conta.AdminAtivo && await contas.ContarAdminsAtivosAsync(ct) <= 1)
            return ResultadoUsuario.Falha(ErroUsuario.UltimoAdmin);

        await contas.BloquearAsync(id, ct);
        return ResultadoUsuario.Ok(await contas.ObterAsync(id, ct));
    }

    public async Task<ResultadoUsuario> DesbloquearAsync(string id, CancellationToken ct = default)
    {
        if (await contas.ObterAsync(id, ct) is null) return ResultadoUsuario.Falha(ErroUsuario.NaoEncontrado);
        await contas.DesbloquearAsync(id, ct);
        return ResultadoUsuario.Ok(await contas.ObterAsync(id, ct));
    }

    /// <summary>Define uma nova senha temporária, com a mesma regra de senha do cadastro.</summary>
    public async Task<ResultadoUsuario> RedefinirSenhaAsync(string id, string? senha, CancellationToken ct = default)
    {
        if (await contas.ObterAsync(id, ct) is null) return ResultadoUsuario.Falha(ErroUsuario.NaoEncontrado);
        if (string.IsNullOrEmpty(senha)) return ResultadoUsuario.Falha(ErroUsuario.SenhaObrigatoria);

        var erros = await contas.RedefinirSenhaAsync(id, senha, ct);
        return erros.Count > 0 ? ResultadoUsuario.Falha(ErroUsuario.Recusado, erros) : ResultadoUsuario.Ok();
    }

    /// <summary>Troca o papel. Não deixa o sistema sem nenhum admin ativo.</summary>
    public async Task<ResultadoUsuario> DefinirPapelAsync(string id, string? papel, CancellationToken ct = default)
    {
        var conta = await contas.ObterAsync(id, ct);
        if (conta is null) return ResultadoUsuario.Falha(ErroUsuario.NaoEncontrado);
        var novo = Papeis.Ler(papel);
        if (novo is null) return ResultadoUsuario.Falha(ErroUsuario.PapelInvalido);
        if (novo == conta.Papel) return ResultadoUsuario.Ok(conta);
        if (conta.AdminAtivo && await contas.ContarAdminsAtivosAsync(ct) <= 1)
            return ResultadoUsuario.Falha(ErroUsuario.UltimoAdmin);

        await contas.DefinirPapelAsync(id, novo, ct);
        return ResultadoUsuario.Ok(await contas.ObterAsync(id, ct));
    }

    /// <summary>
    /// Garante o primeiro admin a partir da configuração: cria a conta se o e-mail não existe
    /// ou promove a conta que já existe (sem trocar a senha dela).
    /// Para uma conta que já existe, informa se a senha configurada não confere com a gravada
    /// e se a conta está bloqueada, porque nesses casos o login com a configuração falha.
    /// </summary>
    public async Task<AdminInicialGarantido> GarantirAdminInicialAsync(
        string? email, string? senha, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email)) return new(ResultadoAdminInicial.SemConfiguracao);
        email = email.Trim();

        var existente = await contas.ObterPorEmailAsync(email, ct);
        if (existente is not null)
        {
            var resultado = ResultadoAdminInicial.JaEraAdmin;
            if (existente.Papel != Papeis.Admin)
            {
                await contas.DefinirPapelAsync(existente.Id, Papeis.Admin, ct);
                resultado = ResultadoAdminInicial.Promovido;
            }

            var senhaDiferente = !string.IsNullOrEmpty(senha) && !await contas.SenhaConfereAsync(existente.Id, senha, ct);
            return new(resultado, SenhaDiferente: senhaDiferente, Bloqueado: existente.Bloqueado);
        }

        if (string.IsNullOrEmpty(senha)) return new(ResultadoAdminInicial.SemSenha);
        var erros = await contas.CriarAsync(email, senha, Papeis.Admin, ct);
        return erros.Count > 0 ? new(ResultadoAdminInicial.Recusado, erros) : new(ResultadoAdminInicial.Criado);
    }

    /// <summary>
    /// Recupera o acesso do admin configurado (uso só no banco local de desenvolvimento): troca a senha da conta
    /// pela informada, com a regra de senha do Identity, limpa o bloqueio e as tentativas erradas e garante o
    /// papel Admin. Se a senha for recusada, nada muda. Se a conta não existe, cria como admin.
    /// </summary>
    public async Task<AdminRedefinido> RedefinirSenhaDoAdminAsync(string? email, string? senha,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email)) return new(ResultadoRedefinicaoAdmin.SemEmail);
        if (string.IsNullOrEmpty(senha)) return new(ResultadoRedefinicaoAdmin.SemSenha);
        email = email.Trim();

        var existente = await contas.ObterPorEmailAsync(email, ct);
        if (existente is null)
        {
            var errosAoCriar = await contas.CriarAsync(email, senha, Papeis.Admin, ct);
            return errosAoCriar.Count > 0
                ? new(ResultadoRedefinicaoAdmin.Recusado, errosAoCriar)
                : new(ResultadoRedefinicaoAdmin.Criado);
        }

        // A senha vem primeiro: se o Identity recusar, o bloqueio e o papel ficam como estavam.
        var erros = await contas.RedefinirSenhaAsync(existente.Id, senha, ct);
        if (erros.Count > 0) return new(ResultadoRedefinicaoAdmin.Recusado, erros);

        await contas.DesbloquearAsync(existente.Id, ct);
        if (existente.Papel != Papeis.Admin) await contas.DefinirPapelAsync(existente.Id, Papeis.Admin, ct);
        return new(ResultadoRedefinicaoAdmin.Redefinido);
    }
}
