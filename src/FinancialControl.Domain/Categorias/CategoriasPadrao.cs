namespace FinancialControl.Domain.Categorias;

/// <summary>Categorias que todo usuário já encontra ao criar a conta. Os IDs são fixos (usados no seed).</summary>
public static class CategoriasPadrao
{
    public static IReadOnlyList<Categoria> Todas { get; } =
    [
        Categoria.CriarPadrao(new Guid("0b6f4b3e-0001-4c3a-9a10-000000000001"), "Salário", TipoCategoria.Receita),
        Categoria.CriarPadrao(new Guid("0b6f4b3e-0001-4c3a-9a10-000000000002"), "Outras receitas", TipoCategoria.Receita),
        Categoria.CriarPadrao(new Guid("0b6f4b3e-0001-4c3a-9a10-000000000003"), "Moradia", TipoCategoria.Despesa),
        Categoria.CriarPadrao(new Guid("0b6f4b3e-0001-4c3a-9a10-000000000004"), "Alimentação", TipoCategoria.Despesa),
        Categoria.CriarPadrao(new Guid("0b6f4b3e-0001-4c3a-9a10-000000000005"), "Transporte", TipoCategoria.Despesa),
        Categoria.CriarPadrao(new Guid("0b6f4b3e-0001-4c3a-9a10-000000000006"), "Saúde", TipoCategoria.Despesa),
        Categoria.CriarPadrao(new Guid("0b6f4b3e-0001-4c3a-9a10-000000000007"), "Lazer", TipoCategoria.Despesa),
        Categoria.CriarPadrao(new Guid("0b6f4b3e-0001-4c3a-9a10-000000000008"), "Educação", TipoCategoria.Despesa),
    ];
}
