using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

/// <summary>
/// Botão desabilitado continua legível nos dois temas. O axe-core ignora elementos desabilitados, então o contraste
/// é calculado aqui: cor do texto contra a cor de fundo efetiva (a do próprio botão ou do primeiro ancestral com fundo),
/// pela fórmula de luminância relativa da WCAG, exigindo pelo menos 3:1. Cobre os três botões que o sistema desabilita:
/// "Pagar fatura" (primário), "Estornar compra" (perigo, enquanto a prévia carrega) e "Ajustar valor" (comum).
/// Com a variável de ambiente FC_CAPTURAS (uma pasta FORA do repositório), salva uma captura de cada caso.
/// </summary>
public class BotoesDesabilitadosTests : PageTest
{
    private const string Url = ContasDeTeste.Url;
    private const string Senha = "Senha@123";
    private const string Fuso = "America/Sao_Paulo";
    private const string Lazer = "0b6f4b3e-0001-4c3a-9a10-000000000007";
    private const double ContrasteMinimo = 3.0;

    private static readonly DateOnly Hoje = DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(Fuso)));

    /// <summary>Contraste (texto × fundo efetivo) do elemento; também devolve as cores e a opacidade, para a mensagem.</summary>
    private const string CalcularContraste = """
        (el) => {
          const rgba = (c) => {
            const m = c.match(/rgba?\(([^)]+)\)/);
            if (!m) return null;
            const p = m[1].split(/[ ,/]+/).filter(Boolean).map(Number);
            return { r: p[0], g: p[1], b: p[2], a: p.length > 3 ? p[3] : 1 };
          };
          const sobre = (c, f) => ({
            r: c.r * c.a + f.r * (1 - c.a), g: c.g * c.a + f.g * (1 - c.a), b: c.b * c.a + f.b * (1 - c.a), a: 1,
          });
          const camadas = [];
          for (let n = el; n; n = n.parentElement) {
            const c = rgba(getComputedStyle(n).backgroundColor);
            if (c && c.a > 0) { camadas.push(c); if (c.a >= 1) break; }
          }
          let fundo = { r: 255, g: 255, b: 255, a: 1 };
          for (let i = camadas.length - 1; i >= 0; i--) fundo = sobre(camadas[i], fundo);
          const texto = sobre(rgba(getComputedStyle(el).color), fundo);
          const lum = (c) => {
            const canal = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); };
            return 0.2126 * canal(c.r) + 0.7152 * canal(c.g) + 0.0722 * canal(c.b);
          };
          const [a, b] = [lum(texto), lum(fundo)].sort((x, y) => y - x);
          let opacidade = 1;
          for (let n = el; n; n = n.parentElement) opacidade *= Number(getComputedStyle(n).opacity);
          const cor = (c) => `rgb(${Math.round(c.r)}, ${Math.round(c.g)}, ${Math.round(c.b)})`;
          return JSON.stringify({ contraste: (a + 0.05) / (b + 0.05), texto: cor(texto), fundo: cor(fundo), opacidade });
        }
        """;

    private record Medida(double Contraste, string Texto, string Fundo, double Opacidade);

    private string _cartaoId = "";

    public override BrowserNewContextOptions ContextOptions() => new() { TimezoneId = Fuso, Locale = "pt-BR" };

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        var email = ContasDeTeste.NovoEmail();
        await ContasDeTeste.CriarAsync(Playwright, email, Senha);
        await Page.GotoAsync(Url);
        await Page.GetByLabel("E-mail").FillAsync(email);
        await Page.GetByLabel("Senha", new() { Exact = true }).FillAsync(Senha);
        await Botao("Entrar").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Saldo do mês" })).ToBeVisibleAsync();

        var cartao = await Page.APIRequest.PostAsync($"{Url}/cartoes",
            new() { DataObject = new { nome = "Cartão Desabilitado", diaFechamento = 1, diaVencimento = 10 } });
        Assert.True(cartao.Ok, await cartao.TextAsync());
        _cartaoId = (await cartao.JsonAsync())!.Value.GetProperty("id").GetString()!;
        // Fone 30,00 à vista (fatura aberta: "Pagar fatura" desabilitado) e Sofá 300,00 em 3x (a última parcela
        // não pode ser ajustada: "Ajustar valor" desabilitado).
        await CriarCompraAsync("Fone", 30.00m, 1);
        await CriarCompraAsync("Sofá", 300.00m, 3);
    }

    private ILocator Botao(string nome) => Page.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });

    private async Task CriarCompraAsync(string descricao, decimal valor, int parcelas)
    {
        var r = await Page.APIRequest.PostAsync($"{Url}/compras", new()
        {
            DataObject = new
            {
                descricao, categoriaId = Lazer, valor, cartaoId = _cartaoId, quantidadeParcelas = parcelas,
                dataCompra = Hoje.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            },
        });
        Assert.True(r.Ok, await r.TextAsync());
    }

    /// <summary>Mede o botão (que precisa estar desabilitado) no tema claro e no escuro e acumula as falhas.</summary>
    private async Task ConferirAsync(string caso, ILocator botao, List<string> falhas)
    {
        var capturas = Environment.GetEnvironmentVariable("FC_CAPTURAS");
        foreach (var tema in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            await Page.EmulateMediaAsync(new() { ColorScheme = tema });
            await Expect(botao).ToBeDisabledAsync();
            // Os botões têm transição de cor: espera terminar para não medir uma cor intermediária.
            await Page.Mouse.MoveAsync(0, 0);
            await Page.EvaluateAsync("() => Promise.all(document.getAnimations().map(a => a.finished))");

            var m = System.Text.Json.JsonSerializer.Deserialize<Medida>(await botao.EvaluateAsync<string>(CalcularContraste),
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
            var nomeTema = tema == ColorScheme.Dark ? "escuro" : "claro";
            if (m.Contraste < ContrasteMinimo || m.Opacidade < 1)
                falhas.Add($"[{caso}/{nomeTema}] contraste {m.Contraste:0.00}:1 (texto {m.Texto}, fundo {m.Fundo}, opacidade {m.Opacidade})");

            if (!string.IsNullOrWhiteSpace(capturas))
            {
                Directory.CreateDirectory(capturas);
                await botao.ScrollIntoViewIfNeededAsync();
                await Page.ScreenshotAsync(new() { Path = Path.Combine(capturas, $"desabilitado-{caso}-{nomeTema}.png") });
            }
        }
    }

    [Fact]
    public async Task Botoes_desabilitados_tem_texto_legivel_com_contraste_de_pelo_menos_3_para_1_nos_dois_temas()
    {
        var falhas = new List<string>();

        // "Pagar fatura": fatura ainda aberta.
        await Botao("Faturas").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Faturas", Exact = true })).ToBeVisibleAsync();
        await Botao("Próximo mês").ClickAsync();
        var pagar = Page.GetByRole(AriaRole.Article, new() { Name = "Fatura Cartão Desabilitado" })
            .GetByRole(AriaRole.Button, new() { Name = "Pagar fatura" });
        await ConferirAsync("pagar-fatura", pagar, falhas);

        // "Ajustar valor": última parcela do Sofá.
        await Botao("Compras no cartão").ClickAsync();
        await Botao("Ver parcelas de Sofá").ClickAsync();
        await ConferirAsync("ajustar-valor", Botao("Ajustar valor da parcela 3 de Sofá"), falhas);

        // "Estornar compra": desabilitado enquanto a prévia não chega (segurada até o fim da medida).
        var previa = await RotaSegurada.SegurarAsync(Page, new Regex(@"/estorno/previa$"));
        await Botao("Estornar Fone").ClickAsync();
        await previa.Chegou;
        var dialogo = Page.GetByRole(AriaRole.Dialog, new() { Name = "Estornar compra" });
        await Expect(dialogo.GetByText("Calculando o estorno…")).ToBeVisibleAsync();
        await ConferirAsync("estornar-compra", dialogo.GetByRole(AriaRole.Button, new() { Name = "Estornar compra" }), falhas);
        await previa.LiberarAsync();
        await Expect(dialogo.GetByRole(AriaRole.Button, new() { Name = "Estornar compra" })).ToBeEnabledAsync();

        Assert.True(falhas.Count == 0, string.Join(Environment.NewLine, falhas));
    }
}
