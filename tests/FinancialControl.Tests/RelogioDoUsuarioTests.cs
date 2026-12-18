using FinancialControl.Web;

namespace FinancialControl.Tests;

/// <summary>Relógio parado num instante fixo, para testar datas sem depender do dia em que o teste roda.</summary>
public class RelogioFixo(DateTimeOffset agora) : TimeProvider
{
    public DateTimeOffset Agora { get; set; } = agora;

    public override DateTimeOffset GetUtcNow() => Agora;
}

public class RelogioDoUsuarioTests
{
    // 18/12/2026 01:30 UTC = 17/12/2026 22:30 em São Paulo (UTC-3) = 18/12/2026 10:30 em Tóquio (UTC+9).
    private static readonly DateTimeOffset PertoDaMeiaNoiteUtc = new(2026, 12, 18, 1, 30, 0, TimeSpan.Zero);

    private static RelogioDoUsuario Relogio() => new(new RelogioFixo(PertoDaMeiaNoiteUtc));

    [Fact]
    public void Hoje_usa_a_data_local_do_fuso_e_nao_a_data_utc() =>
        Assert.Equal(new DateOnly(2026, 12, 17), Relogio().HojeEm("America/Sao_Paulo"));

    [Fact]
    public void Fuso_a_leste_de_utc_ja_esta_no_dia_seguinte() =>
        Assert.Equal(new DateOnly(2026, 12, 18), Relogio().HojeEm("Asia/Tokyo"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Sem_fuso_usa_o_horario_de_brasilia(string? fuso) =>
        Assert.Equal(new DateOnly(2026, 12, 17), Relogio().HojeEm(fuso));

    [Theory]
    [InlineData("Marte/Olympus")]
    [InlineData("UTC+99")]
    public void Fuso_inexistente_retorna_nulo(string fuso) =>
        Assert.Null(Relogio().HojeEm(fuso));
}
