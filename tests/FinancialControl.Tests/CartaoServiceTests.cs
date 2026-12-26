using FinancialControl.Application.Cartoes;
using FinancialControl.Domain.Cartoes;

namespace FinancialControl.Tests;

public class CartaoServiceTests
{
    private const string Usuario = "usuario-1";

    private sealed class RepositorioEmMemoria : ICartaoRepositorio
    {
        public List<Cartao> Itens { get; } = [];

        public Task<List<Cartao>> ListarAsync(string usuarioId, bool somenteAtivos, CancellationToken ct = default) =>
            Task.FromResult(Itens.Where(c => c.PertenceA(usuarioId) && (!somenteAtivos || c.Ativo)).ToList());

        public Task<Cartao?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
            Task.FromResult(Itens.FirstOrDefault(c => c.Id == id && c.PertenceA(usuarioId)));

        public Task<bool> NomeEmUsoAsync(string usuarioId, string nomeNormalizado, Guid? ignorarId,
            CancellationToken ct = default) =>
            Task.FromResult(Itens.Any(c =>
                c.PertenceA(usuarioId) && c.NomeNormalizado == nomeNormalizado && c.Id != ignorarId));

        public void Adicionar(Cartao cartao) => Itens.Add(cartao);
        public void Remover(Cartao cartao) => Itens.Remove(cartao);
        public Task SalvarAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class ComprasFixas(bool temCompras) : IUsoDeCartao
    {
        public List<Guid> Consultados { get; } = [];

        public Task<bool> TemComprasAsync(Guid cartaoId, CancellationToken ct = default)
        {
            Consultados.Add(cartaoId);
            return Task.FromResult(temCompras);
        }

        public Task<bool> TemRecorrenciasAsync(Guid cartaoId, CancellationToken ct = default) => Task.FromResult(false);
    }

    [Fact]
    public async Task Cartao_com_compras_nao_pode_ser_excluido()
    {
        var repositorio = new RepositorioEmMemoria();
        var compras = new ComprasFixas(temCompras: true);
        var servico = new CartaoService(repositorio, compras);
        var cartao = (await servico.CriarAsync(Usuario, "Nubank", 5, 15)).Cartao!;

        var resultado = await servico.ExcluirAsync(cartao.Id, Usuario);

        Assert.Equal(ErroCartao.TemCompras, resultado.Erro);
        Assert.Contains(cartao, repositorio.Itens);
        Assert.Equal([cartao.Id], compras.Consultados);
    }

    [Fact]
    public async Task Cartao_sem_compras_pode_ser_excluido()
    {
        var repositorio = new RepositorioEmMemoria();
        var servico = new CartaoService(repositorio, new ComprasFixas(temCompras: false));
        var cartao = (await servico.CriarAsync(Usuario, "Nubank", 5, 15)).Cartao!;

        var resultado = await servico.ExcluirAsync(cartao.Id, Usuario);

        Assert.True(resultado.Sucesso);
        Assert.DoesNotContain(cartao, repositorio.Itens);
    }

    [Fact]
    public async Task Cartao_inativo_com_compras_tambem_nao_pode_ser_excluido()
    {
        var repositorio = new RepositorioEmMemoria();
        var servico = new CartaoService(repositorio, new ComprasFixas(temCompras: true));
        var cartao = (await servico.CriarAsync(Usuario, "Nubank", 5, 15)).Cartao!;
        await servico.InativarAsync(cartao.Id, Usuario);

        var resultado = await servico.ExcluirAsync(cartao.Id, Usuario);

        Assert.Equal(ErroCartao.TemCompras, resultado.Erro);
        Assert.Contains(cartao, repositorio.Itens);
    }

    [Fact]
    public async Task Excluir_cartao_de_outro_usuario_e_nao_encontrado_antes_de_olhar_compras()
    {
        var repositorio = new RepositorioEmMemoria();
        var compras = new ComprasFixas(temCompras: true);
        var servico = new CartaoService(repositorio, compras);
        var cartao = (await servico.CriarAsync(Usuario, "Nubank", 5, 15)).Cartao!;

        var resultado = await servico.ExcluirAsync(cartao.Id, "usuario-2");

        Assert.Equal(ErroCartao.NaoEncontrado, resultado.Erro);
        Assert.Empty(compras.Consultados);
        Assert.Contains(cartao, repositorio.Itens);
    }

    [Fact]
    public async Task Nome_repetido_entre_ativo_e_inativo_e_recusado()
    {
        var repositorio = new RepositorioEmMemoria();
        var servico = new CartaoService(repositorio, new ComprasFixas(temCompras: false));
        var cartao = (await servico.CriarAsync(Usuario, "Nubank", 5, 15)).Cartao!;
        await servico.InativarAsync(cartao.Id, Usuario);

        var resultado = await servico.CriarAsync(Usuario, " NUBANK ", 1, 10);

        Assert.Equal(ErroCartao.NomeRepetido, resultado.Erro);
        Assert.Single(repositorio.Itens);
    }
}
