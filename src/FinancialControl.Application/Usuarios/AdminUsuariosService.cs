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
    /// </summary>
    public async Task<(ResultadoAdminInicial Resultado, IReadOnlyList<string> Mensagens)> GarantirAdminInicialAsync(
        string? email, string? senha, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email)) return (ResultadoAdminInicial.SemConfiguracao, []);
        email = email.Trim();

        var existente = await contas.ObterPorEmailAsync(email, ct);
        if (existente is not null)
        {
            if (existente.Papel == Papeis.Admin) return (ResultadoAdminInicial.JaEraAdmin, []);
            await contas.DefinirPapelAsync(existente.Id, Papeis.Admin, ct);
            return (ResultadoAdminInicial.Promovido, []);
        }

        if (string.IsNullOrEmpty(senha)) return (ResultadoAdminInicial.SemSenha, []);
        var erros = await contas.CriarAsync(email, senha, Papeis.Admin, ct);
        return erros.Count > 0 ? (ResultadoAdminInicial.Recusado, erros) : (ResultadoAdminInicial.Criado, []);
    }
}
