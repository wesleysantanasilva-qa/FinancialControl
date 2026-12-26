using FinancialControl.Domain.Cartoes;

namespace FinancialControl.Application.Cartoes;

public interface ICartaoRepositorio
{
    /// <summary>Cartões do usuário, ativos e inativos; com <paramref name="somenteAtivos"/>, só os ativos.</summary>
    Task<List<Cartao>> ListarAsync(string usuarioId, bool somenteAtivos, CancellationToken ct = default);

    /// <summary>Um cartão do usuário; nulo se não existir ou for de outro usuário.</summary>
    Task<Cartao?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default);

    /// <summary>Há outro cartão do usuário (ativo ou inativo) com esse nome normalizado?</summary>
    Task<bool> NomeEmUsoAsync(string usuarioId, string nomeNormalizado, Guid? ignorarId, CancellationToken ct = default);

    void Adicionar(Cartao cartao);
    void Remover(Cartao cartao);
    Task SalvarAsync(CancellationToken ct = default);
}

/// <summary>Diz se um cartão já tem compras lançadas.</summary>
public interface IUsoDeCartao
{
    Task<bool> TemComprasAsync(Guid cartaoId, CancellationToken ct = default);

    /// <summary>Alguma recorrência (compra recorrente) usa o cartão?</summary>
    Task<bool> TemRecorrenciasAsync(Guid cartaoId, CancellationToken ct = default);
}

public enum ErroCartao
{
    NaoEncontrado,
    NomeVazio,
    NomeLongo,
    DiaFechamentoInvalido,
    DiaVencimentoInvalido,
    NomeRepetido,
    TemCompras,
    TemRecorrencias,
}

public sealed record ResultadoCartao(Cartao? Cartao, ErroCartao? Erro)
{
    public bool Sucesso => Erro is null;
    public static ResultadoCartao Ok(Cartao? cartao = null) => new(cartao, null);
    public static ResultadoCartao Falha(ErroCartao erro) => new(null, erro);
}

public class CartaoService(ICartaoRepositorio repositorio, IUsoDeCartao uso)
{
    public Task<List<Cartao>> ListarAsync(string usuarioId, bool somenteAtivos = false, CancellationToken ct = default) =>
        repositorio.ListarAsync(usuarioId, somenteAtivos, ct);

    public Task<Cartao?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        repositorio.ObterAsync(id, usuarioId, ct);

    public async Task<ResultadoCartao> CriarAsync(string usuarioId, string? nome, int? diaFechamento,
        int? diaVencimento, CancellationToken ct = default)
    {
        if (Validar(nome, diaFechamento, diaVencimento) is { } erro) return ResultadoCartao.Falha(erro);
        if (await repositorio.NomeEmUsoAsync(usuarioId, Cartao.NormalizarNome(nome), null, ct))
            return ResultadoCartao.Falha(ErroCartao.NomeRepetido);

        var cartao = Cartao.Criar(usuarioId, nome!, diaFechamento!.Value, diaVencimento!.Value);
        repositorio.Adicionar(cartao);
        await repositorio.SalvarAsync(ct);
        return ResultadoCartao.Ok(cartao);
    }

    public async Task<ResultadoCartao> EditarAsync(Guid id, string usuarioId, string? nome, int? diaFechamento,
        int? diaVencimento, CancellationToken ct = default)
    {
        var cartao = await repositorio.ObterAsync(id, usuarioId, ct);
        if (cartao is null) return ResultadoCartao.Falha(ErroCartao.NaoEncontrado);
        if (Validar(nome, diaFechamento, diaVencimento) is { } erro) return ResultadoCartao.Falha(erro);
        if (await repositorio.NomeEmUsoAsync(usuarioId, Cartao.NormalizarNome(nome), id, ct))
            return ResultadoCartao.Falha(ErroCartao.NomeRepetido);

        // Novo dia de fechamento vale só para compras lançadas daqui em diante (ver Cartao).
        cartao.Alterar(nome!, diaFechamento!.Value, diaVencimento!.Value);
        await repositorio.SalvarAsync(ct);
        return ResultadoCartao.Ok(cartao);
    }

    public Task<ResultadoCartao> InativarAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        MudarSituacaoAsync(id, usuarioId, c => c.Inativar(), ct);

    public Task<ResultadoCartao> ReativarAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        MudarSituacaoAsync(id, usuarioId, c => c.Reativar(), ct);

    public async Task<ResultadoCartao> ExcluirAsync(Guid id, string usuarioId, CancellationToken ct = default)
    {
        var cartao = await repositorio.ObterAsync(id, usuarioId, ct);
        if (cartao is null) return ResultadoCartao.Falha(ErroCartao.NaoEncontrado);
        if (await uso.TemComprasAsync(id, ct)) return ResultadoCartao.Falha(ErroCartao.TemCompras);
        if (await uso.TemRecorrenciasAsync(id, ct)) return ResultadoCartao.Falha(ErroCartao.TemRecorrencias);

        repositorio.Remover(cartao);
        await repositorio.SalvarAsync(ct);
        return ResultadoCartao.Ok();
    }

    private async Task<ResultadoCartao> MudarSituacaoAsync(Guid id, string usuarioId, Action<Cartao> mudar,
        CancellationToken ct)
    {
        var cartao = await repositorio.ObterAsync(id, usuarioId, ct);
        if (cartao is null) return ResultadoCartao.Falha(ErroCartao.NaoEncontrado);
        mudar(cartao);
        await repositorio.SalvarAsync(ct);
        return ResultadoCartao.Ok(cartao);
    }

    private static ErroCartao? Validar(string? nome, int? diaFechamento, int? diaVencimento)
    {
        if (!Cartao.NomeValido(nome)) return ErroCartao.NomeVazio;
        if (!Cartao.NomeCabe(nome!)) return ErroCartao.NomeLongo;
        if (diaFechamento is not { } f || !Cartao.DiaValido(f)) return ErroCartao.DiaFechamentoInvalido;
        if (diaVencimento is not { } v || !Cartao.DiaValido(v)) return ErroCartao.DiaVencimentoInvalido;
        return null;
    }
}
