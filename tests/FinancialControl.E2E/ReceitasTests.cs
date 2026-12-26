using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

public class ReceitasTests : PageTest
{
    private const string Url = "http://localhost:5173";
    private const string Senha = "Senha@123";

    private ILocator Lista => Page.GetByRole(AriaRole.List, new() { Name = "Lista de receitas" });
    private ILocator Alerta => Page.GetByRole(AriaRole.Alert);

    private ILocator Item(string descricao) =>
        Lista.GetByRole(AriaRole.Listitem).Filter(new() { Has = Page.GetByText(descricao, new() { Exact = true }) });

    private static string MesAtual => DateTime.Today.ToString("yyyy-MM");

    /// <summary>Cadastra um usuário novo, entra e abre a tela de receitas.</summary>
    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        var email = $"{Guid.NewGuid():N}@exemplo.com";
        await ContasDeTeste.CriarAsync(Playwright, email, Senha);

        await Page.GotoAsync(Url);
        await Page.GetByLabel("E-mail").FillAsync(email);
        await Page.GetByLabel("Senha", new() { Exact = true }).FillAsync(Senha);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Entrar", Exact = true }).ClickAsync();
        await AbrirReceitasAsync();
    }

    private async Task AbrirReceitasAsync()
    {
        await Page.GetByRole(AriaRole.Button, new() { Name = "Receitas", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Receitas", Exact = true })).ToBeVisibleAsync();
        // As categorias carregam junto com a tela; espera a padrão aparecer no seletor.
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Salário" })).ToHaveCountAsync(1);
    }

    private async Task PreencherAsync(string descricao, string categoria, string valor, string? data = null,
        string? status = null)
    {
        await Page.GetByLabel("Descrição").FillAsync(descricao);
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = categoria });
        await Page.GetByLabel("Valor (R$)").FillAsync(valor);
        if (data is not null) await Page.GetByLabel("Data").FillAsync(data);
        if (status is not null) await Page.GetByLabel("Status").SelectOptionAsync(status);
    }

    private async Task AdicionarAsync(string descricao, string categoria, string valor, string? data = null,
        string? status = null)
    {
        await PreencherAsync(descricao, categoria, valor, data, status);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Adicionar receita" }).ClickAsync();
    }

    [Fact]
    public async Task Cria_receita()
    {
        await AdicionarAsync("Salário de dezembro", "Salário", "5000,50");

        var item = Item("Salário de dezembro");
        await Expect(item).ToBeVisibleAsync();
        await Expect(item).ToContainTextAsync("R$ 5.000,50");
        await Expect(item).ToContainTextAsync("Prevista");
        await Expect(Alerta).ToHaveCountAsync(0);
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");

        await Page.ReloadAsync();
        await AbrirReceitasAsync();
        await Expect(Item("Salário de dezembro")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Edita_receita()
    {
        await AdicionarAsync("Freela", "Outras receitas", "300");
        await Expect(Item("Freela")).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Editar Freela" }).ClickAsync();
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("Freela");
        await Page.GetByLabel("Descrição").FillAsync("Freela do site");
        await Page.GetByLabel("Valor (R$)").FillAsync("450,75");
        await Page.GetByLabel("Status").SelectOptionAsync("Recebida");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Salvar alterações" }).ClickAsync();

        var item = Item("Freela do site");
        await Expect(item).ToContainTextAsync("R$ 450,75");
        await Expect(item).ToContainTextAsync("Recebida");
        await Expect(Item("Freela")).ToHaveCountAsync(0);
        await Expect(Lista.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);

        await Page.ReloadAsync();
        await AbrirReceitasAsync();
        await Expect(Item("Freela do site")).ToContainTextAsync("Recebida");
    }

    [Fact]
    public async Task Exclui_receita()
    {
        await AdicionarAsync("Aluguel recebido", "Outras receitas", "1200");
        await Expect(Item("Aluguel recebido")).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Excluir Aluguel recebido" }).ClickAsync();

        await Expect(Item("Aluguel recebido")).ToHaveCountAsync(0);
        await Expect(Page.GetByText("Nenhuma receita neste mês.")).ToBeVisibleAsync();

        await Page.ReloadAsync();
        await AbrirReceitasAsync();
        await Expect(Page.GetByText("Nenhuma receita neste mês.")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData("0", "O valor deve ser maior que zero.")]
    [InlineData("-10", "O valor deve ser maior que zero.")]
    [InlineData("10,123", "O valor deve ter no máximo 2 casas decimais.")]
    public async Task Valor_invalido_mostra_erro_e_nao_cria_receita(string valor, string mensagem)
    {
        await AdicionarAsync("Receita inválida", "Salário", valor);

        await Expect(Alerta).ToHaveTextAsync(mensagem);
        await Expect(Lista).ToHaveCountAsync(0);
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("Receita inválida");
    }

    [Fact]
    public async Task Filtra_receitas_por_mes()
    {
        var mesPassado = DateTime.Today.AddMonths(-1);
        await AdicionarAsync("Deste mês", "Salário", "100");
        await Expect(Item("Deste mês")).ToBeVisibleAsync();
        await AdicionarAsync("Do mês passado", "Salário", "200", mesPassado.ToString("yyyy-MM-15"));

        await Expect(Page.GetByLabel("Mês", new() { Exact = true })).ToHaveValueAsync(MesAtual);
        await Expect(Item("Deste mês")).ToBeVisibleAsync();
        await Expect(Item("Do mês passado")).ToHaveCountAsync(0);

        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync(mesPassado.ToString("yyyy-MM"));
        await Expect(Item("Do mês passado")).ToBeVisibleAsync();
        await Expect(Item("Deste mês")).ToHaveCountAsync(0);

        await Page.GetByRole(AriaRole.Button, new() { Name = "Ver todas" }).ClickAsync();
        await Expect(Lista.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(2);
    }

    /// <summary>A lista do mês atual (/receitas?mes=AAAA-MM do mês atual), a da carga inicial da tela.</summary>
    private static bool ListaDoMesAtual(string url)
    {
        var uri = new Uri(url);
        return uri.AbsolutePath == "/receitas" && uri.Query == $"?mes={MesAtual}";
    }

    [Fact]
    public async Task Resposta_atrasada_da_lista_do_mes_atual_nao_sobrescreve_a_lista_de_outro_mes()
    {
        var mesPassado = DateTime.Today.AddMonths(-1);
        foreach (var (descricao, data) in new[]
                 { ("Deste mês", DateTime.Today.ToString("yyyy-MM-dd")), ("Do mês passado", mesPassado.ToString("yyyy-MM-15")) })
        {
            var receita = await Page.APIRequest.PostAsync($"{Url}/receitas", new()
            {
                DataObject = new { descricao, categoriaId = "0b6f4b3e-0001-4c3a-9a10-000000000001", valor = 100.00m, data },
            });
            Assert.True(receita.Ok, await receita.TextAsync());
        }
        // A carga do mês atual só responde 1,5 s depois: chega depois da busca do mês passado.
        await Page.RouteAsync(ListaDoMesAtual, async rota =>
        {
            await Task.Delay(1500);
            await rota.ContinueAsync();
        });
        var cargaDoMesAtual = Page.WaitForResponseAsync(r => ListaDoMesAtual(r.Url));

        // Reabre a tela (carga do mês atual, atrasada) e troca logo para o mês passado.
        await Page.GetByRole(AriaRole.Button, new() { Name = "Início", Exact = true }).ClickAsync();
        await AbrirReceitasAsync();
        await Page.GetByLabel("Mês", new() { Exact = true }).FillAsync(mesPassado.ToString("yyyy-MM"));
        await Expect(Item("Do mês passado")).ToBeVisibleAsync();
        await cargaDoMesAtual;
        await Page.WaitForTimeoutAsync(300); // tempo para a tela aplicar (ou descartar) a resposta antiga

        // A resposta antiga chegou, mas a lista continua sendo a do mês passado.
        await Expect(Item("Do mês passado")).ToBeVisibleAsync();
        await Expect(Item("Deste mês")).ToHaveCountAsync(0);
    }

    // ---- Mês de referência ----

    private ILocator MesDeReferencia => Page.GetByLabel("Mês de referência");
    private ILocator FiltroMes => Page.GetByLabel("Mês", new() { Exact = true });

    /// <summary>
    /// Clica no botão de salvar e espera a tela recarregar a lista. Assim o filtro de mês só muda depois
    /// que a recarga do mês anterior terminou e não há resposta antiga sobrescrevendo a lista.
    /// </summary>
    private async Task SalvarAsync(string botao)
    {
        await Page.RunAndWaitForResponseAsync(
            () => Page.GetByRole(AriaRole.Button, new() { Name = botao }).ClickAsync(),
            r => r.Request.Method == "GET" && new Uri(r.Url).AbsolutePath == "/receitas");
        await Expect(Alerta).ToHaveCountAsync(0);
        await Expect(MesDeReferencia).ToHaveValueAsync("");
    }

    [Fact]
    public async Task Campo_mes_de_referencia_vem_vazio_e_sem_ele_a_lista_mostra_o_mes_da_data()
    {
        await Expect(MesDeReferencia).ToHaveValueAsync("");

        await PreencherAsync("Salário de janeiro", "Salário", "5000", "2027-01-31", "Recebida");
        await SalvarAsync("Adicionar receita");
        await FiltroMes.FillAsync("2027-01");

        var item = Item("Salário de janeiro");
        await Expect(item).ToContainTextAsync("31/01/2027");
        await Expect(item).ToContainTextAsync("Referência: 01/2027");
        await Expect(MesDeReferencia).ToHaveValueAsync("");
        await FiltroMes.FillAsync("2027-02");
        await Expect(Item("Salário de janeiro")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Receita_de_31_01_com_referencia_2027_02_aparece_em_fevereiro_e_nao_em_janeiro()
    {
        await PreencherAsync("Salário de fevereiro", "Salário", "5000", "2027-01-31", "Recebida");
        await MesDeReferencia.FillAsync("2027-02");
        await SalvarAsync("Adicionar receita");

        await FiltroMes.FillAsync("2027-02");
        var item = Item("Salário de fevereiro");
        await Expect(item).ToContainTextAsync("31/01/2027");
        await Expect(item).ToContainTextAsync("Referência: 02/2027");

        await FiltroMes.FillAsync("2027-01");
        await Expect(Item("Salário de fevereiro")).ToHaveCountAsync(0);
        await Expect(Page.GetByText("Nenhuma receita neste mês.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Editar_mostra_o_mes_de_referencia_e_limpar_o_campo_volta_ao_mes_da_data()
    {
        await PreencherAsync("Salário de janeiro", "Salário", "4200", "2026-12-31");
        await MesDeReferencia.FillAsync("2027-01");
        await SalvarAsync("Adicionar receita");
        await FiltroMes.FillAsync("2027-01");
        await Expect(Item("Salário de janeiro")).ToContainTextAsync("Referência: 01/2027");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Editar Salário de janeiro" }).ClickAsync();
        await Expect(MesDeReferencia).ToHaveValueAsync("2027-01");
        await MesDeReferencia.FillAsync("");
        await SalvarAsync("Salvar alterações");

        await Expect(Item("Salário de janeiro")).ToHaveCountAsync(0);
        await FiltroMes.FillAsync("2026-12");
        await Expect(Item("Salário de janeiro")).ToContainTextAsync("Referência: 12/2026");
    }

    [Fact]
    public async Task Categoria_em_uso_nao_pode_ser_excluida()
    {
        await Page.GetByRole(AriaRole.Button, new() { Name = "Categorias", Exact = true }).ClickAsync();
        await Page.GetByLabel("Nova categoria").FillAsync("Freelas");
        await Page.GetByLabel("Tipo").SelectOptionAsync("Receita");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Adicionar" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Excluir Freelas" })).ToBeVisibleAsync();

        await AbrirReceitasAsync();
        await AdicionarAsync("Site da padaria", "Freelas", "800");
        await Expect(Item("Site da padaria")).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Categorias", Exact = true }).ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Excluir Freelas" }).ClickAsync();

        await Expect(Alerta).ToHaveTextAsync("Esta categoria está em uso e não pode ser excluída.");
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Excluir Freelas" })).ToBeVisibleAsync();
    }
}
