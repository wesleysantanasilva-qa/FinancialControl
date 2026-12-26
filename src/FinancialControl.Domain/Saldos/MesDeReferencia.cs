using System.Globalization;

namespace FinancialControl.Domain.Saldos;

/// <summary>Um mês do calendário (ano e mês), como "2026-12".</summary>
public readonly record struct MesDeReferencia
{
    public int Ano { get; }
    public int Mes { get; }

    public MesDeReferencia(int ano, int mes)
    {
        if (ano is < 1 or > 9999) throw new ArgumentOutOfRangeException(nameof(ano), "Ano inválido.");
        if (mes is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(mes), "Mês inválido.");
        (Ano, Mes) = (ano, mes);
    }

    public static MesDeReferencia De(DateOnly data) => new(data.Year, data.Month);

    public DateOnly PrimeiroDia => new(Ano, Mes, 1);

    public bool Contem(DateOnly data) => data.Year == Ano && data.Month == Mes;

    /// <summary>O mês somado de <paramref name="quantidade"/> meses (negativo volta), virando o ano quando preciso.</summary>
    public MesDeReferencia SomarMeses(int quantidade) => De(PrimeiroDia.AddMonths(quantidade));

    /// <summary>
    /// Lê o formato AAAA-MM: exatamente 4 dígitos, hífen e 2 dígitos, com mês de 01 a 12.
    /// Espaços nas pontas são ignorados; qualquer outra variação é recusada.
    /// </summary>
    public static bool TentarLer(string? texto, out MesDeReferencia mes)
    {
        mes = default;
        var t = texto?.Trim();
        if (t is not { Length: 7 } || t[4] != '-') return false;
        for (var i = 0; i < 7; i++)
            if (i != 4 && !char.IsAsciiDigit(t[i])) return false;

        var ano = int.Parse(t.AsSpan(0, 4), CultureInfo.InvariantCulture);
        var numero = int.Parse(t.AsSpan(5, 2), CultureInfo.InvariantCulture);
        if (ano < 1 || numero is < 1 or > 12) return false;

        mes = new MesDeReferencia(ano, numero);
        return true;
    }

    /// <summary>Lê o formato AAAA-MM ou lança <see cref="FormatException"/>. Para textos já validados (ex.: banco).</summary>
    public static MesDeReferencia Ler(string texto) =>
        TentarLer(texto, out var mes) ? mes : throw new FormatException($"Mês inválido: '{texto}'.");

    public override string ToString() => $"{Ano:D4}-{Mes:D2}";
}
