namespace FinancialControl.Domain.Usuarios;

/// <summary>Papéis de acesso. Cada usuário tem exatamente um.</summary>
public static class Papeis
{
    /// <summary>Administra usuários. Não vê dados financeiros de outros usuários.</summary>
    public const string Admin = "Admin";

    /// <summary>Usuário comum: só acessa os próprios dados.</summary>
    public const string Usuario = "Usuario";

    public static readonly IReadOnlyList<string> Todos = [Admin, Usuario];

    /// <summary>Lê o papel pelo nome, sem diferenciar maiúsculas. Nulo se não for um papel conhecido.</summary>
    public static string? Ler(string? texto) =>
        Todos.FirstOrDefault(p => string.Equals(p, texto?.Trim(), StringComparison.OrdinalIgnoreCase));
}
