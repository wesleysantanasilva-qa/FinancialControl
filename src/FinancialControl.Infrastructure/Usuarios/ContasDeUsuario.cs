using FinancialControl.Application.Usuarios;
using FinancialControl.Domain.Usuarios;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FinancialControl.Infrastructure.Usuarios;

/// <summary>IDs fixos dos papéis, semeados pela migration.</summary>
public static class PapeisPadrao
{
    public const string IdAdmin = "6c1f0a52-0000-4a3e-9d0b-00000000a001";
    public const string IdUsuario = "6c1f0a52-0000-4a3e-9d0b-00000000a002";

    public static IEnumerable<IdentityRole> Todos =>
    [
        new() { Id = IdAdmin, Name = Papeis.Admin, NormalizedName = "ADMIN", ConcurrencyStamp = IdAdmin },
        new() { Id = IdUsuario, Name = Papeis.Usuario, NormalizedName = "USUARIO", ConcurrencyStamp = IdUsuario },
    ];
}

public class ContasDeUsuario(UserManager<IdentityUser> usuarios, AppDbContext db) : IContasDeUsuario
{
    /// <summary>
    /// Bloqueio pelo admin: lockout sem prazo. Fica distinto do lockout temporário por tentativas de senha erradas.
    /// (DateTimeOffset.MaxValue perderia precisão no PostgreSQL; esta data volta igual do banco.)
    /// </summary>
    public static readonly DateTimeOffset FimDoBloqueio = new(9999, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static bool Bloqueado(DateTimeOffset? fim) => fim >= FimDoBloqueio;

    public async Task<List<ContaDeUsuario>> ListarAsync(CancellationToken ct = default)
    {
        var admins = await IdsDosAdminsAsync(ct);
        var todos = await db.Users.OrderBy(u => u.Email).Select(u => new { u.Id, u.Email, u.LockoutEnd })
            .ToListAsync(ct);
        return todos.Select(u => new ContaDeUsuario(u.Id, u.Email ?? "",
            admins.Contains(u.Id) ? Papeis.Admin : Papeis.Usuario, Bloqueado(u.LockoutEnd))).ToList();
    }

    public async Task<ContaDeUsuario?> ObterAsync(string id, CancellationToken ct = default) =>
        await ParaContaAsync(await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct), ct);

    public async Task<ContaDeUsuario?> ObterPorEmailAsync(string email, CancellationToken ct = default) =>
        await ParaContaAsync(await usuarios.FindByEmailAsync(email), ct);

    public async Task<IReadOnlyList<string>> CriarAsync(string email, string senha, string papel,
        CancellationToken ct = default)
    {
        var usuario = new IdentityUser { UserName = email, Email = email };
        var criado = await usuarios.CreateAsync(usuario, senha);
        if (!criado.Succeeded) return Mensagens(criado);
        var comPapel = await usuarios.AddToRoleAsync(usuario, papel);
        return comPapel.Succeeded ? [] : Mensagens(comPapel);
    }

    public async Task BloquearAsync(string id, CancellationToken ct = default)
    {
        var usuario = await UsuarioAsync(id);
        await usuarios.SetLockoutEnabledAsync(usuario, true);
        await usuarios.SetLockoutEndDateAsync(usuario, FimDoBloqueio);
        // Invalida refresh tokens e cookies emitidos antes do bloqueio.
        await usuarios.UpdateSecurityStampAsync(usuario);
    }

    public async Task DesbloquearAsync(string id, CancellationToken ct = default)
    {
        var usuario = await UsuarioAsync(id);
        await usuarios.SetLockoutEndDateAsync(usuario, null);
        await usuarios.ResetAccessFailedCountAsync(usuario);
    }

    public async Task<IReadOnlyList<string>> RedefinirSenhaAsync(string id, string senha,
        CancellationToken ct = default)
    {
        var usuario = await UsuarioAsync(id);
        // O token de redefinição valida a regra de senha antes de trocar: se a nova for recusada, a antiga continua.
        var token = await usuarios.GeneratePasswordResetTokenAsync(usuario);
        var resultado = await usuarios.ResetPasswordAsync(usuario, token, senha);
        return resultado.Succeeded ? [] : Mensagens(resultado);
    }

    public async Task DefinirPapelAsync(string id, string papel, CancellationToken ct = default)
    {
        var usuario = await UsuarioAsync(id);
        var atuais = await usuarios.GetRolesAsync(usuario);
        if (atuais.Count > 0) await usuarios.RemoveFromRolesAsync(usuario, atuais);
        await usuarios.AddToRoleAsync(usuario, papel);
        // Sessões abertas carregam o papel antigo; força nova validação.
        await usuarios.UpdateSecurityStampAsync(usuario);
    }

    public async Task<int> ContarAdminsAtivosAsync(CancellationToken ct = default)
    {
        var admins = await IdsDosAdminsAsync(ct);
        var fins = await db.Users.Where(u => admins.Contains(u.Id)).Select(u => u.LockoutEnd).ToListAsync(ct);
        return fins.Count(f => !Bloqueado(f));
    }

    public async Task<bool> EstaAtivaAsync(string id, CancellationToken ct = default)
    {
        var conta = await db.Users.Where(u => u.Id == id).Select(u => new { u.LockoutEnd }).FirstOrDefaultAsync(ct);
        return conta is not null && !Bloqueado(conta.LockoutEnd);
    }

    public async Task<bool> SenhaConfereAsync(string id, string senha, CancellationToken ct = default)
    {
        var usuario = await usuarios.FindByIdAsync(id);
        // UserManager.CheckPasswordAsync não mexe no contador de tentativas (o SignInManager é que mexe).
        return usuario is not null && await usuarios.CheckPasswordAsync(usuario, senha);
    }

    private async Task<HashSet<string>> IdsDosAdminsAsync(CancellationToken ct) =>
        (await db.UserRoles.Where(r => r.RoleId == PapeisPadrao.IdAdmin).Select(r => r.UserId).ToListAsync(ct))
        .ToHashSet();

    private async Task<ContaDeUsuario?> ParaContaAsync(IdentityUser? usuario, CancellationToken ct)
    {
        if (usuario is null) return null;
        var admin = await db.UserRoles.AnyAsync(r => r.UserId == usuario.Id && r.RoleId == PapeisPadrao.IdAdmin, ct);
        return new ContaDeUsuario(usuario.Id, usuario.Email ?? "", admin ? Papeis.Admin : Papeis.Usuario,
            Bloqueado(usuario.LockoutEnd));
    }

    private async Task<IdentityUser> UsuarioAsync(string id) =>
        await usuarios.FindByIdAsync(id) ?? throw new InvalidOperationException($"Usuário {id} não encontrado.");

    /// <summary>Mensagens já em português (DescritorDeErrosEmPortugues), sem repetição.</summary>
    private static IReadOnlyList<string> Mensagens(IdentityResult resultado) =>
        resultado.Errors.Select(e => e.Description).Distinct().ToList();
}
