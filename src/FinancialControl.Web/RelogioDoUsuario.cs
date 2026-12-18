namespace FinancialControl.Web;

/// <summary>
/// Dá a data de hoje no fuso horário do usuário, e não em UTC.
/// O front envia o fuso (IANA, ex.: "America/Sao_Paulo") no cabeçalho <see cref="Cabecalho"/>.
/// Sem o cabeçalho, usa <see cref="FusoPadrao"/>.
/// </summary>
public class RelogioDoUsuario(TimeProvider tempo)
{
    public const string Cabecalho = "X-Fuso-Horario";
    public const string FusoPadrao = "America/Sao_Paulo";

    /// <summary>Hoje no fuso informado; nulo se o fuso não existir.</summary>
    public DateOnly? HojeEm(string? fuso)
    {
        var id = string.IsNullOrWhiteSpace(fuso) ? FusoPadrao : fuso.Trim();
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zona)) return null;
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(tempo.GetUtcNow(), zona).DateTime);
    }

    public DateOnly? HojeDe(HttpContext contexto) => HojeEm(contexto.Request.Headers[Cabecalho].ToString());
}
