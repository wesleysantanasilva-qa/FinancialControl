using System.Globalization;
using System.Text.RegularExpressions;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

/// <summary>
/// Estorno de compra no cartão (US10) pela interface: diálogo com a prévia, selo "Estornada", crédito nas faturas e
/// no painel do Início.
/// </summary>
/// <remarks>
/// O Cartão Estorno fecha no dia 1 e vence no dia 10. Assim:
/// - compra feita HOJE cai na fatura que vence no dia 10 do mês que vem (M1), ainda Aberta: o estorno remove tudo;
/// - compra de 70 dias atrás caiu numa fatura que já fechou (e venceu sem pagamento): o estorno vira crédito, a ser
///   usado a partir da fatura em que uma compra de hoje cairia (vence em 10 de M1).
/// Os valores são literais; só as datas são calculadas a partir de hoje (o E2E não controla o relógio da API).
/// </remarks>
public class EstornoTests : PageTest
{
    private const string Url = ContasDeTeste.Url;
    private const string Senha = "Senha@123";
    private const string Fuso = "America/Sao_Paulo";
    private const string NomeDoCartao = "Cartão Estorno";
    private const string Lazer = "0b6f4b3e-0001-4c3a-9a10-000000000007";

    private static readonly string[] NomesDosMeses = ["janeiro", "fevereiro", "março", "abril", "maio", "junho",
        "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"];

    private static readonly DateOnly Hoje = DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(Fuso)));

    private static readonly DateOnly MesAtual = new(Hoje.Year, Hoje.Month, 1);
    private static readonly DateOnly M1 = MesAtual.AddMonths(1);
    private static readonly DateOnly M2 = MesAtual.AddMonths(2);
    private static readonly DateOnly M3 = MesAtual.AddMonths(3);
    private static readonly DateOnly SetentaDiasAtras = Hoje.AddDays(-70);

    /// <summary>Vencimento da fatura em que uma compra de hoje cai: dia 10 do mês que vem.</summary>
    private static readonly string VencimentoDestino = new DateOnly(M1.Year, M1.Month, 10)
        .ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private readonly List<string> _errosNoConsole = [];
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
            new() { DataObject = new { nome = NomeDoCartao, diaFechamento = 1, diaVencimento = 10 } });
        Assert.True(cartao.Ok, await cartao.TextAsync());
        _cartaoId = (await cartao.JsonAsync())!.Value.GetProperty("id").GetString()!;

        Page.Console += (_, m) => { if (m.Type == "error") _errosNoConsole.Add($"{m.Text} ({m.Location})"); };
        Page.PageError += (_, e) => _errosNoConsole.Add(e);
    }

    // ---------------- Utilitários ----------------

    private ILocator Botao(string nome) => Page.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });
    private ILocator Dialogo => Page.GetByRole(AriaRole.Dialog, new() { Name = "Estornar compra" });
    private ILocator Card(string id) => Page.GetByTestId($"card-{id}");
    private ILocator Fatura => Page.GetByRole(AriaRole.Article, new() { Name = $"Fatura {NomeDoCartao}" });

    private ILocator Compra(string descricao) =>
        Page.GetByRole(AriaRole.List, new() { Name = "Lista de compras" }).GetByRole(AriaRole.Listitem)
            .Filter(new() { Has = Page.GetByText(descricao, new() { Exact = true }) });

    private ILocator BotaoEstornar(string descricao) => Botao($"Estornar {descricao}");

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Mes(DateOnly d) => d.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    private static string NomeDoMes(DateOnly d) => $"{NomesDosMeses[d.Month - 1]} de {d.Year}";
    private static int Distancia(DateOnly de, DateOnly ate) => (ate.Year * 12 + ate.Month) - (de.Year * 12 + de.Month);

    private void SemErrosNoConsole() => Assert.True(_errosNoConsole.Count == 0, string.Join(" | ", _errosNoConsole));

    private async Task<string> CriarCompraAsync(string descricao, decimal valor, DateOnly data)
    {
        var r = await Page.APIRequest.PostAsync($"{Url}/compras", new()
        {
            DataObject = new { descricao, categoriaId = Lazer, valor, dataCompra = Iso(data), cartaoId = _cartaoId, quantidadeParcelas = 1 },
        });
        Assert.True(r.Ok, await r.TextAsync());
        return (await r.JsonAsync())!.Value.GetProperty("id").GetString()!;
    }

    private async Task EstornarPelaApiAsync(string compraId)
    {
        var r = await Page.APIRequest.PostAsync($"{Url}/compras/{compraId}/estorno",
            new() { Headers = new Dictionary<string, string> { ["X-Fuso-Horario"] = Fuso } });
        Assert.True(r.Ok, await r.TextAsync());
    }

    private async Task<bool> EstornadaNaApiAsync(string compraId)
    {
        var r = await Page.APIRequest.GetAsync($"{Url}/compras/{compraId}");
        Assert.True(r.Ok, await r.TextAsync());
        return (await r.JsonAsync())!.Value.GetProperty("estornada").GetBoolean();
    }

    private async Task AbrirComprasAsync(string descricao)
    {
        await Botao("Compras no cartão").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Compras no cartão", Exact = true })).ToBeVisibleAsync();
        await Expect(Compra(descricao)).ToBeVisibleAsync();
    }

    /// <summary>Abre o diálogo e espera a prévia chegar.</summary>
    private async Task AbrirDialogoAsync(string descricao)
    {
        await BotaoEstornar(descricao).ClickAsync();
        await Expect(Dialogo).ToBeVisibleAsync();
        await Expect(Dialogo.GetByText("Esta ação não pode ser desfeita.")).ToBeVisibleAsync();
    }

    private async Task AbrirFaturasNoMesAsync(DateOnly mes)
    {
        await Botao("Faturas").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Faturas", Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("mes-das-faturas")).ToHaveTextAsync(NomeDoMes(MesAtual));
        for (var i = 0; i < Distancia(MesAtual, mes); i++) await Botao("Próximo mês").ClickAsync();
        await Expect(Page.GetByTestId("mes-das-faturas")).ToHaveTextAsync(NomeDoMes(mes));
    }

    private async Task AbrirInicioNoMesAsync(DateOnly mes)
    {
        await Botao("Início").ClickAsync();
        await Expect(Page.GetByTestId("mes-do-saldo")).ToHaveTextAsync(NomeDoMes(MesAtual));
        await Expect(Card("categorias")).ToHaveAttributeAsync("aria-busy", "false");
        for (var i = 0; i < Distancia(MesAtual, mes); i++) await Botao("Próximo mês").ClickAsync();
        await Expect(Page.GetByTestId("mes-do-saldo")).ToHaveTextAsync(NomeDoMes(mes));
        await Expect(Card("categorias")).ToHaveAttributeAsync("aria-busy", "false");
    }

    /// <summary>Compra antiga de R$ 120,00 estornada (crédito) e compra de hoje de R$ 200,00 no mesmo cartão.</summary>
    private async Task CreditoAbatendoCompraDeHojeAsync()
    {
        await EstornarPelaApiAsync(await CriarCompraAsync("Jaqueta", 120.00m, SetentaDiasAtras));
        await CriarCompraAsync("Bicicleta", 200.00m, Hoje);
    }

    // ---------------- Diálogo e efeitos ----------------

    [Fact]
    public async Task Compra_de_hoje_estornada_mostra_so_o_valor_removido_ganha_o_selo_e_sai_da_fatura()
    {
        await CriarCompraAsync("Ingresso", 75.00m, Hoje);
        await AbrirFaturasNoMesAsync(M1);
        await Expect(Page.GetByTestId("valor-fatura")).ToHaveTextAsync("R$ 75,00");

        await AbrirComprasAsync("Ingresso");
        await AbrirDialogoAsync("Ingresso");
        await Expect(Dialogo.GetByRole(AriaRole.Heading, new() { Name = "Estornar compra" })).ToBeVisibleAsync();
        await Expect(Dialogo).ToHaveAttributeAsync("aria-modal", "true");
        await Expect(Dialogo.GetByTestId("estorno-removido"))
            .ToHaveTextAsync("R$ 75,00 serão removidos de faturas ainda não fechadas.");
        await Expect(Dialogo.GetByTestId("estorno-credito")).ToHaveCountAsync(0);
        await Expect(Dialogo.GetByText("voltarão como crédito")).ToHaveCountAsync(0);

        await Dialogo.GetByRole(AriaRole.Button, new() { Name = "Estornar compra" }).ClickAsync();
        await Expect(Dialogo).ToHaveCountAsync(0);
        await Expect(Compra("Ingresso").GetByTestId("selo-estornada")).ToHaveTextAsync("Estornada");
        await Expect(Compra("Ingresso").GetByTestId("detalhe-estorno"))
            .ToContainTextAsync($"estornada em {Hoje.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} · sem crédito");
        await Expect(Compra("Ingresso").GetByRole(AriaRole.Button)).ToHaveCountAsync(0);
        await Expect(Page.GetByRole(AriaRole.Status)).ToHaveTextAsync("Compra \"Ingresso\" estornada.");

        // A única compra do cartão saiu da fatura: sem parcelas, a fatura deixa de existir.
        await AbrirFaturasNoMesAsync(M1);
        await Expect(Fatura).ToHaveCountAsync(0);
        await Expect(Page.GetByTestId("credito-a-utilizar")).ToHaveCountAsync(0);
        SemErrosNoConsole();
    }

    [Fact]
    public async Task Compra_de_hoje_estornada_continua_na_lista_do_mes_atual_com_o_selo()
    {
        await CriarCompraAsync("Ingresso", 75.00m, Hoje);
        await AbrirComprasAsync("Ingresso");
        var filtro = Page.GetByLabel("Mês da fatura", new() { Exact = true });
        // Antes do estorno, a compra está na fatura do mês que vem; no mês atual não há nada.
        await filtro.FillAsync(Mes(MesAtual));
        await Expect(Page.GetByText("Nenhuma compra com estes filtros.")).ToBeVisibleAsync();
        await filtro.FillAsync(Mes(M1));
        await AbrirDialogoAsync("Ingresso");
        await Dialogo.GetByRole(AriaRole.Button, new() { Name = "Estornar compra" }).ClickAsync();
        await Expect(Dialogo).ToHaveCountAsync(0);

        // Sem parcelas, a compra estornada vale pelo mês da data: sai do mês que vem e aparece no atual.
        await Expect(Page.GetByText("Nenhuma compra com estes filtros.")).ToBeVisibleAsync();
        await filtro.FillAsync(Mes(MesAtual));
        await Expect(Compra("Ingresso").GetByTestId("selo-estornada")).ToHaveTextAsync("Estornada");
        await Expect(Compra("Ingresso")).ToContainTextAsync("R$ 75,00");
        await Expect(Page.GetByRole(AriaRole.List, new() { Name = "Lista de compras" }).GetByRole(AriaRole.Listitem))
            .ToHaveCountAsync(1);
        await Botao("Ver todas").ClickAsync();
        await Expect(Compra("Ingresso").GetByTestId("selo-estornada")).ToBeVisibleAsync();
        SemErrosNoConsole();
    }

    [Fact]
    public async Task Compra_antiga_estornada_volta_como_credito_e_abate_a_fatura_da_compra_de_hoje()
    {
        await CriarCompraAsync("Jaqueta", 120.00m, SetentaDiasAtras);
        await AbrirComprasAsync("Jaqueta");
        await AbrirDialogoAsync("Jaqueta");
        await Expect(Dialogo.GetByTestId("estorno-credito"))
            .ToHaveTextAsync($"R$ 120,00 voltarão como crédito na fatura que vence em {VencimentoDestino}.");
        await Expect(Dialogo.GetByTestId("estorno-removido")).ToHaveCountAsync(0);
        await Dialogo.GetByRole(AriaRole.Button, new() { Name = "Estornar compra" }).ClickAsync();
        await Expect(Dialogo).ToHaveCountAsync(0);
        await Expect(Compra("Jaqueta").GetByTestId("selo-estornada")).ToBeVisibleAsync();
        await Expect(Compra("Jaqueta").GetByTestId("detalhe-estorno")).ToContainTextAsync("crédito gerado R$ 120,00");

        await CriarCompraAsync("Bicicleta", 200.00m, Hoje);
        await AbrirFaturasNoMesAsync(M1);
        await Expect(Fatura.GetByTestId("valor-bruto-fatura")).ToHaveTextAsync("R$ 200,00");
        await Expect(Fatura.GetByRole(AriaRole.Heading, new() { Name = "Estornos aplicados" })).ToBeVisibleAsync();
        await Expect(Fatura.GetByTestId("valor-estorno")).ToHaveTextAsync(["-R$ 120,00"]);
        await Expect(Fatura.GetByRole(AriaRole.List, new() { Name = $"Estornos aplicados na fatura {NomeDoCartao}" }))
            .ToContainTextAsync("Jaqueta");
        await Expect(Fatura.GetByTestId("valor-a-pagar-fatura")).ToHaveTextAsync("R$ 80,00");
        await Expect(Fatura.GetByTestId("valor-fatura")).ToHaveTextAsync("R$ 80,00");
        await Expect(Page.GetByTestId("credito-a-utilizar")).ToHaveCountAsync(0);

        // Painel: categorias e fixo × variável no bruto, com os estornos à parte.
        await AbrirInicioNoMesAsync(M1);
        await Expect(Page.GetByTestId("categorias-estornos")).ToHaveTextAsync("Estornos aplicados: -R$ 120,00");
        await Expect(Page.GetByTestId("categorias-total")).ToHaveTextAsync("Total: R$ 200,00");
        await Expect(Page.GetByTestId("fixo-variavel-nota")).ToHaveTextAsync("antes dos estornos");
        SemErrosNoConsole();
    }

    [Fact]
    public async Task Credito_sem_fatura_para_abater_aparece_como_credito_a_utilizar()
    {
        await EstornarPelaApiAsync(await CriarCompraAsync("Jaqueta", 120.00m, SetentaDiasAtras));
        await AbrirFaturasNoMesAsync(M1);
        await Expect(Page.GetByTestId("credito-a-utilizar"))
            .ToHaveTextAsync("Crédito de estorno a utilizar nas próximas faturas: R$ 120,00");
        await Expect(Fatura).ToHaveCountAsync(0);
        SemErrosNoConsole();
    }

    [Fact]
    public async Task Mes_sem_estorno_nao_mostra_estornos_no_painel()
    {
        await CriarCompraAsync("Ingresso", 75.00m, Hoje);
        await AbrirInicioNoMesAsync(M1);
        await Expect(Page.GetByTestId("categoria-item")).ToHaveCountAsync(1);
        await Expect(Page.GetByTestId("categorias-estornos")).ToHaveCountAsync(0);
        await Expect(Page.GetByTestId("categorias-total")).ToHaveCountAsync(0);
        await Expect(Page.GetByTestId("fixo-variavel-nota")).ToHaveCountAsync(0);
        SemErrosNoConsole();
    }

    // ---------------- Teclado, cancelar e falhas ----------------

    [Fact]
    public async Task Esc_fecha_o_dialogo_e_o_foco_volta_ao_botao_Estornar()
    {
        var id = await CriarCompraAsync("Ingresso", 75.00m, Hoje);
        await AbrirComprasAsync("Ingresso");
        await BotaoEstornar("Ingresso").FocusAsync();
        await Page.Keyboard.PressAsync("Enter");
        await Expect(Dialogo).ToBeVisibleAsync();
        // O foco entra no diálogo.
        await Expect(Dialogo.GetByRole(AriaRole.Button, new() { Name = "Cancelar" })).ToBeFocusedAsync();
        await Expect(Dialogo.GetByTestId("estorno-removido")).ToBeVisibleAsync();

        await Page.Keyboard.PressAsync("Escape");
        await Expect(Dialogo).ToHaveCountAsync(0);
        await Expect(BotaoEstornar("Ingresso")).ToBeFocusedAsync();
        Assert.False(await EstornadaNaApiAsync(id));
        SemErrosNoConsole();
    }

    [Fact]
    public async Task Cancelar_fecha_o_dialogo_sem_estornar()
    {
        var id = await CriarCompraAsync("Ingresso", 75.00m, Hoje);
        await AbrirComprasAsync("Ingresso");
        await AbrirDialogoAsync("Ingresso");
        await Dialogo.GetByRole(AriaRole.Button, new() { Name = "Cancelar" }).ClickAsync();
        await Expect(Dialogo).ToHaveCountAsync(0);
        await Expect(BotaoEstornar("Ingresso")).ToBeFocusedAsync();
        await Expect(Compra("Ingresso").GetByTestId("selo-estornada")).ToHaveCountAsync(0);
        await Expect(Botao("Editar Ingresso")).ToBeVisibleAsync();
        Assert.False(await EstornadaNaApiAsync(id));
        SemErrosNoConsole();
    }

    /// <summary>O console não é conferido: o próprio navegador registra a resposta 500.</summary>
    [Fact]
    public async Task Erro_do_servidor_ao_estornar_aparece_no_dialogo_e_nada_muda()
    {
        var id = await CriarCompraAsync("Ingresso", 75.00m, Hoje);
        await Page.RouteAsync(new Regex(@"/compras/[^/]+/estorno$"), r => r.Request.Method == "POST"
            ? r.FulfillAsync(new() { Status = 500, ContentType = "application/problem+json", Body = "{\"status\":500}" })
            : r.FallbackAsync());
        await AbrirComprasAsync("Ingresso");
        await AbrirDialogoAsync("Ingresso");
        await Dialogo.GetByRole(AriaRole.Button, new() { Name = "Estornar compra" }).ClickAsync();
        await Expect(Dialogo.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Não foi possível estornar a compra.");
        await Expect(Dialogo).ToBeVisibleAsync();
        Assert.False(await EstornadaNaApiAsync(id));
    }

    [Fact]
    public async Task Conflito_ao_estornar_mostra_a_mensagem_da_API_no_dialogo()
    {
        var id = await CriarCompraAsync("Ingresso", 75.00m, Hoje);
        await AbrirComprasAsync("Ingresso");
        await AbrirDialogoAsync("Ingresso");
        // Estornada por fora (outra aba) depois de a prévia abrir.
        await EstornarPelaApiAsync(id);
        await Dialogo.GetByRole(AriaRole.Button, new() { Name = "Estornar compra" }).ClickAsync();
        await Expect(Dialogo.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Compra já estornada.");
    }

    [Fact]
    public async Task Falha_da_previa_mostra_aviso_no_dialogo_e_nao_deixa_confirmar()
    {
        await CriarCompraAsync("Ingresso", 75.00m, Hoje);
        await Page.RouteAsync(new Regex(@"/estorno/previa$"),
            r => r.FulfillAsync(new() { Status = 500, ContentType = "application/problem+json", Body = "{\"status\":500}" }));
        await AbrirComprasAsync("Ingresso");
        await BotaoEstornar("Ingresso").ClickAsync();
        await Expect(Dialogo.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Não foi possível carregar a prévia do estorno.");
        await Expect(Dialogo.GetByRole(AriaRole.Button, new() { Name = "Estornar compra" })).ToBeDisabledAsync();
        await Dialogo.GetByRole(AriaRole.Button, new() { Name = "Cancelar" }).ClickAsync();
        await Expect(Dialogo).ToHaveCountAsync(0);
    }

    // ---------------- Respostas antigas ----------------

    [Fact]
    public async Task Painel_trocar_o_mes_duas_vezes_rapido_mostra_os_estornos_do_ultimo_mes()
    {
        await CreditoAbatendoCompraDeHojeAsync();
        await AbrirInicioNoMesAsync(M3);
        await Expect(Page.GetByTestId("categorias-estornos")).ToHaveCountAsync(0);

        var m2 = await RotaSegurada.SegurarAsync(Page, new Regex($@"/planejamento\?mes={Mes(M2)}$"));
        await Botao("Mês anterior").ClickAsync();
        await m2.Chegou;
        await Botao("Mês anterior").ClickAsync();
        await Expect(Page.GetByTestId("categorias-estornos")).ToHaveTextAsync("Estornos aplicados: -R$ 120,00");

        await m2.LiberarAsync();
        await Expect(Page.GetByTestId("mes-do-saldo")).ToHaveTextAsync(NomeDoMes(M1));
        await Expect(Page.GetByTestId("categorias-estornos")).ToHaveTextAsync("Estornos aplicados: -R$ 120,00");
        await Expect(Page.GetByTestId("categorias-total")).ToHaveTextAsync("Total: R$ 200,00");
        await Expect(Card("categorias")).ToHaveAttributeAsync("aria-busy", "false");
        SemErrosNoConsole();
    }

    [Fact]
    public async Task Faturas_trocar_o_mes_duas_vezes_rapido_mostra_a_fatura_do_ultimo_mes()
    {
        await CreditoAbatendoCompraDeHojeAsync();
        await AbrirFaturasNoMesAsync(M3);
        await Expect(Fatura).ToHaveCountAsync(0);

        var m2 = await RotaSegurada.SegurarAsync(Page, new Regex($@"/faturas\?mes={Mes(M2)}$"));
        await Botao("Mês anterior").ClickAsync();
        await m2.Chegou;
        await Botao("Mês anterior").ClickAsync();
        await Expect(Fatura.GetByTestId("valor-a-pagar-fatura")).ToHaveTextAsync("R$ 80,00");

        await m2.LiberarAsync();
        await Expect(Page.GetByTestId("mes-das-faturas")).ToHaveTextAsync(NomeDoMes(M1));
        await Expect(Fatura.GetByTestId("valor-estorno")).ToHaveTextAsync(["-R$ 120,00"]);
        await Expect(Fatura.GetByTestId("valor-a-pagar-fatura")).ToHaveTextAsync("R$ 80,00");
        SemErrosNoConsole();
    }

    // ---------------- Acessibilidade e capturas ----------------

    /// <summary>
    /// axe-core no diálogo, no detalhe da fatura com estorno e nos cards do painel com estorno, nos temas claro e
    /// escuro, em desktop e celular (390x844). A navegação é feita na tela larga; cada tela é então conferida nos
    /// quatro formatos. Com a variável de ambiente FC_CAPTURAS (uma pasta FORA do repositório), salva as capturas.
    /// </summary>
    [Fact]
    public async Task Dialogo_fatura_e_painel_com_estorno_passam_no_axe_em_tema_claro_e_escuro_no_desktop_e_no_celular()
    {
        await CreditoAbatendoCompraDeHojeAsync();
        await CriarCompraAsync("Fone de ouvido", 30.00m, Hoje);
        var violacoes = new List<string>();

        await Page.SetViewportSizeAsync(1280, 900);
        await AbrirFaturasNoMesAsync(M1);
        await Expect(Fatura.GetByTestId("valor-estorno")).ToHaveTextAsync(["-R$ 120,00"]);
        await ConferirAsync("fatura", Fatura, violacoes);

        await Page.SetViewportSizeAsync(1280, 900);
        await AbrirInicioNoMesAsync(M1);
        await Expect(Page.GetByTestId("categorias-estornos")).ToBeVisibleAsync();
        await ConferirAsync("painel", Page.Locator(".painel"), violacoes);

        await Page.SetViewportSizeAsync(1280, 900);
        await AbrirComprasAsync("Fone de ouvido");
        await AbrirDialogoAsync("Fone de ouvido");
        await Expect(Dialogo.GetByTestId("estorno-removido")).ToBeVisibleAsync();
        await ConferirAsync("dialogo", Dialogo, violacoes);

        Assert.True(violacoes.Count == 0, string.Join(Environment.NewLine, violacoes));
        SemErrosNoConsole();
    }

    private async Task ConferirAsync(string tela, ILocator alvo, List<string> violacoes)
    {
        var capturas = Environment.GetEnvironmentVariable("FC_CAPTURAS");
        foreach (var (formato, largura, altura) in new[] { ("desktop", 1280, 900), ("celular", 390, 844) })
        {
            await Page.SetViewportSizeAsync(largura, altura);
            foreach (var tema in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await Page.EmulateMediaAsync(new() { ColorScheme = tema });
                await Expect(alvo).ToBeVisibleAsync();
                // Os botões têm transição de cor (0,15s): espera terminar para o axe não medir uma cor intermediária.
                await Page.Mouse.MoveAsync(0, 0);
                await Page.EvaluateAsync("() => Promise.all(document.getAnimations().map(a => a.finished))");
                var resultado = await alvo.RunAxe();
                violacoes.AddRange(resultado.Violations.Select(v =>
                    $"[{tela}/{formato}/{tema}] {v.Id}: {v.Help} -> {string.Join(", ", v.Nodes.Select(n => n.Target?.ToString()))}"));

                if (!string.IsNullOrWhiteSpace(capturas))
                {
                    Directory.CreateDirectory(capturas);
                    await Page.ScreenshotAsync(new()
                    {
                        Path = Path.Combine(capturas, $"estorno-{tela}-{formato}-{(tema == ColorScheme.Dark ? "escuro" : "claro")}.png"),
                        FullPage = tela != "dialogo",
                    });
                }
            }
        }
    }
}
