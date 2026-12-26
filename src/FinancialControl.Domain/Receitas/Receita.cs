using FinancialControl.Domain.Recorrencias;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Receitas;

public enum StatusReceita
{
    Prevista = 1,
    Recebida = 2,
}

public class Receita
{
    public const int TamanhoMaximoDescricao = 200;

    /// <summary>Maior valor que cabe na coluna (numeric(14,2)).</summary>
    public const decimal ValorMaximo = 999_999_999_999.99m;

    private Receita() { } // EF Core

    public Guid Id { get; private set; }

    public string UsuarioId { get; private set; } = "";

    public string Descricao { get; private set; } = "";

    public Guid CategoriaId { get; private set; }

    public decimal Valor { get; private set; }

    public DateOnly Data { get; private set; }

    public StatusReceita Status { get; private set; }

    /// <summary>
    /// Mês a que a receita pertence quando difere do mês da data (ex.: salário de fevereiro pago em 31/01).
    /// Nulo quando não foi informado.
    /// </summary>
    public MesDeReferencia? MesReferencia { get; private set; }

    /// <summary>Mês em que a receita entra na lista e no saldo: o de referência ou, sem ele, o da data.</summary>
    public MesDeReferencia MesEfetivo => MesReferencia ?? MesDeReferencia.De(Data);

    /// <summary>Recorrência (receita fixa) que gerou a receita (ocorrência); nulo numa receita avulsa.</summary>
    public Guid? RecorrenciaId { get; private set; }

    /// <summary>
    /// Mês da ocorrência na recorrência (um por mês, chave do índice único); nulo numa receita avulsa.
    /// Não é o mês de referência: este fica em <see cref="MesReferencia"/>, como em qualquer receita.
    /// </summary>
    public MesDeReferencia? MesOcorrencia { get; private set; }

    /// <summary>Ocorrência editada pelo usuário: é preservada quando a recorrência é editada.</summary>
    public bool AjustadaManualmente { get; private set; }

    public bool EhOcorrencia => RecorrenciaId is not null;

    /// <summary>
    /// Gera a ocorrência da receita fixa <paramref name="recorrencia"/> no <paramref name="mes"/>, com a
    /// <paramref name="data"/> da ocorrência e o mês de referência calculado pela regra da recorrência.
    /// Nasce prevista, como qualquer receita.
    /// </summary>
    public static Receita CriarOcorrencia(Recorrencia recorrencia, MesDeReferencia mes, DateOnly data)
    {
        if (recorrencia.Tipo != TipoRecorrencia.Receita)
            throw new InvalidOperationException("Só recorrência de receita gera receitas.");
        var receita = Criar(recorrencia.UsuarioId, recorrencia.Descricao, recorrencia.CategoriaId, recorrencia.Valor,
            data, StatusReceita.Prevista, recorrencia.ReferenciaDaOcorrencia(data));
        receita.RecorrenciaId = recorrencia.Id;
        receita.MesOcorrencia = mes;
        return receita;
    }

    /// <summary>
    /// Liga esta receita nova (criada com "Repetir todo mês") à <paramref name="recorrencia"/> como a ocorrência do
    /// <paramref name="mes"/>. Mantém o status e o mês de referência escolhidos; não fica ajustada manualmente.
    /// </summary>
    public void VincularComoPrimeiraOcorrencia(Recorrencia recorrencia, MesDeReferencia mes)
    {
        if (recorrencia.Tipo != TipoRecorrencia.Receita)
            throw new InvalidOperationException("Só recorrência de receita gera receitas.");
        if (!recorrencia.PertenceA(UsuarioId)) throw new ArgumentException("Recorrência de outro usuário.", nameof(recorrencia));
        if (EhOcorrencia) throw new InvalidOperationException("A receita já é ocorrência de uma recorrência.");
        RecorrenciaId = recorrencia.Id;
        MesOcorrencia = mes;
        AjustadaManualmente = false;
    }

    /// <summary>Tira o vínculo com a recorrência: a receita vira um registro normal.</summary>
    public void Desvincular()
    {
        RecorrenciaId = null;
        MesOcorrencia = null;
        AjustadaManualmente = false;
    }

    /// <summary>
    /// Cria a receita. Sem status informado, ela nasce como prevista; sem mês de referência, vale o mês da data.
    /// </summary>
    public static Receita Criar(string usuarioId, string descricao, Guid categoriaId, decimal valor, DateOnly data,
        StatusReceita status = StatusReceita.Prevista, MesDeReferencia? mesReferencia = null)
    {
        if (string.IsNullOrWhiteSpace(usuarioId))
            throw new ArgumentException("Usuário obrigatório.", nameof(usuarioId));
        var receita = new Receita { Id = Guid.NewGuid(), UsuarioId = usuarioId };
        receita.Alterar(descricao, categoriaId, valor, data, status, mesReferencia);
        return receita;
    }

    /// <summary>
    /// Substitui todos os campos. <paramref name="mesReferencia"/> nulo remove a referência.
    /// Numa ocorrência de receita fixa, mudar descrição, categoria, valor, data ou mês de referência a marca como
    /// ajustada manualmente; só mudar o status (marcar como recebida ou voltar a prevista) não marca.
    /// </summary>
    public void Alterar(string descricao, Guid categoriaId, decimal valor, DateOnly data, StatusReceita status,
        MesDeReferencia? mesReferencia = null)
    {
        if (!DescricaoValida(descricao))
            throw new ArgumentException("A descrição da receita é obrigatória.", nameof(descricao));
        if (descricao.Trim().Length > TamanhoMaximoDescricao)
            throw new ArgumentException("A descrição da receita é longa demais.", nameof(descricao));
        if (categoriaId == Guid.Empty) throw new ArgumentException("A categoria é obrigatória.", nameof(categoriaId));
        if (ValidarValor(valor) is { } erroValor) throw new ArgumentException(erroValor.ToString(), nameof(valor));
        if (!StatusValido(status)) throw new ArgumentException("Status inválido.", nameof(status));

        var mudou = Descricao != descricao.Trim() || CategoriaId != categoriaId || Valor != valor || Data != data
            || MesReferencia != mesReferencia;
        if (EhOcorrencia && mudou) AjustadaManualmente = true;

        Descricao = descricao.Trim();
        CategoriaId = categoriaId;
        Valor = valor;
        Data = data;
        Status = status;
        MesReferencia = mesReferencia;
    }

    public bool PertenceA(string usuarioId) => UsuarioId == usuarioId;

    public static bool DescricaoValida(string? descricao) => !string.IsNullOrWhiteSpace(descricao);

    /// <summary>Nulo quando o valor é aceito; senão, o motivo da recusa.</summary>
    public static ErroValor? ValidarValor(decimal valor)
    {
        if (valor <= 0) return ErroValor.NaoPositivo;
        if (decimal.Round(valor, 2) != valor) return ErroValor.MaisDeDuasCasas;
        if (valor > ValorMaximo) return ErroValor.AcimaDoMaximo;
        return null;
    }

    public static bool StatusValido(StatusReceita status) => Enum.IsDefined(status);

    /// <summary>
    /// Lê o status pelo nome ("Prevista" ou "Recebida", sem diferenciar maiúsculas).
    /// Números e nomes desconhecidos são recusados.
    /// </summary>
    public static bool TentarLerStatus(string? texto, out StatusReceita status)
    {
        status = default;
        var nome = texto?.Trim();
        if (string.IsNullOrEmpty(nome) || !char.IsLetter(nome[0])) return false;
        return Enum.TryParse(nome, ignoreCase: true, out status) && StatusValido(status);
    }
}

public enum ErroValor
{
    NaoPositivo,
    MaisDeDuasCasas,
    AcimaDoMaximo,
}
