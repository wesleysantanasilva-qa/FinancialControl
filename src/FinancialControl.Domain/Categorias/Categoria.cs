namespace FinancialControl.Domain.Categorias;

public enum TipoCategoria
{
    Receita = 1,
    Despesa = 2,
}

public class Categoria
{
    private Categoria() { } // EF Core

    private Categoria(Guid id, string? usuarioId, string nome, TipoCategoria tipo, bool padrao)
    {
        Id = id;
        UsuarioId = usuarioId;
        Tipo = tipo;
        Padrao = padrao;
        DefinirNome(nome);
    }

    public Guid Id { get; private set; }

    /// <summary>Dono da categoria; nulo nas categorias padrão, que todos os usuários veem.</summary>
    public string? UsuarioId { get; private set; }

    public string Nome { get; private set; } = "";

    /// <summary>Nome aparado e em maiúsculas, usado para recusar nomes repetidos no mesmo tipo.</summary>
    public string NomeNormalizado { get; private set; } = "";

    public TipoCategoria Tipo { get; private set; }

    public bool Padrao { get; private set; }

    public static Categoria CriarDoUsuario(string usuarioId, string nome, TipoCategoria tipo)
    {
        if (string.IsNullOrWhiteSpace(usuarioId))
            throw new ArgumentException("Usuário obrigatório.", nameof(usuarioId));
        return new Categoria(Guid.NewGuid(), usuarioId, nome, tipo, padrao: false);
    }

    public static Categoria CriarPadrao(Guid id, string nome, TipoCategoria tipo) =>
        new(id, usuarioId: null, nome, tipo, padrao: true);

    public static string NormalizarNome(string? nome) => (nome ?? "").Trim().ToUpperInvariant();

    public static bool NomeValido(string? nome) => !string.IsNullOrWhiteSpace(nome);

    public bool PertenceA(string usuarioId) => UsuarioId == usuarioId;

    public void Renomear(string nome)
    {
        if (Padrao) throw new InvalidOperationException("Categorias padrão não podem ser renomeadas.");
        DefinirNome(nome);
    }

    private void DefinirNome(string nome)
    {
        if (!NomeValido(nome)) throw new ArgumentException("O nome da categoria é obrigatório.", nameof(nome));
        Nome = nome.Trim();
        NomeNormalizado = NormalizarNome(nome);
    }
}
