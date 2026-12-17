using FinancialControl.Application.Categorias;
using FinancialControl.Domain.Categorias;

namespace FinancialControl.Tests;

public class CategoriaServiceTests
{
    private const string Usuario = "usuario-1";

    private sealed class RepositorioEmMemoria : ICategoriaRepositorio
    {
        public List<Categoria> Itens { get; } = [.. CategoriasPadrao.Todas];

        private IEnumerable<Categoria> Visiveis(string usuarioId) =>
            Itens.Where(c => c.Padrao || c.UsuarioId == usuarioId);

        public Task<List<Categoria>> ListarVisiveisAsync(string usuarioId, CancellationToken ct = default) =>
            Task.FromResult(Visiveis(usuarioId).ToList());

        public Task<Categoria?> ObterVisivelAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
            Task.FromResult(Visiveis(usuarioId).FirstOrDefault(c => c.Id == id));

        public Task<bool> NomeEmUsoAsync(string usuarioId, TipoCategoria tipo, string nomeNormalizado, Guid? ignorarId,
            CancellationToken ct = default) =>
            Task.FromResult(Visiveis(usuarioId).Any(c =>
                c.Tipo == tipo && c.NomeNormalizado == nomeNormalizado && c.Id != ignorarId));

        public void Adicionar(Categoria categoria) => Itens.Add(categoria);
        public void Remover(Categoria categoria) => Itens.Remove(categoria);
        public Task SalvarAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class UsoFixo(bool emUso) : IUsoDeCategoria
    {
        public Task<bool> EmUsoAsync(Guid categoriaId, CancellationToken ct = default) => Task.FromResult(emUso);
    }

    [Fact]
    public async Task Categoria_em_uso_nao_pode_ser_excluida()
    {
        var repositorio = new RepositorioEmMemoria();
        var servico = new CategoriaService(repositorio, new UsoFixo(emUso: true));
        var categoria = (await servico.CriarAsync(Usuario, "Pets", TipoCategoria.Despesa)).Categoria!;

        var resultado = await servico.ExcluirAsync(categoria.Id, Usuario);

        Assert.Equal(ErroCategoria.EmUso, resultado.Erro);
        Assert.Contains(categoria, repositorio.Itens);
    }

    [Fact]
    public async Task Categoria_fora_de_uso_pode_ser_excluida()
    {
        var repositorio = new RepositorioEmMemoria();
        var servico = new CategoriaService(repositorio, new UsoFixo(emUso: false));
        var categoria = (await servico.CriarAsync(Usuario, "Pets", TipoCategoria.Despesa)).Categoria!;

        var resultado = await servico.ExcluirAsync(categoria.Id, Usuario);

        Assert.True(resultado.Sucesso);
        Assert.DoesNotContain(categoria, repositorio.Itens);
    }

    [Theory]
    [InlineData("  Pets  ", "PETS")]
    [InlineData("alimentação", "ALIMENTAÇÃO")]
    [InlineData("Saúde ", "SAÚDE")]
    public void Normaliza_aparando_e_ignorando_maiusculas(string nome, string esperado) =>
        Assert.Equal(esperado, Categoria.NormalizarNome(nome));

    [Fact]
    public void Categoria_padrao_nao_pode_ser_renomeada_no_dominio()
    {
        var padrao = CategoriasPadrao.Todas[0];

        Assert.Throws<InvalidOperationException>(() => padrao.Renomear("Outro"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Nome_vazio_nao_cria_categoria_no_dominio(string nome) =>
        Assert.Throws<ArgumentException>(() => Categoria.CriarDoUsuario(Usuario, nome, TipoCategoria.Despesa));
}
