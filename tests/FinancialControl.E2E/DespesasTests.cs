using System.Globalization;
using Microsoft.Playwright;
using Microsoft.Playwright.Xunit;

namespace FinancialControl.E2E;

public class DespesasTests : PageTest
{
    private const string Url = "http://localhost:5173";
    private const string Senha = "Senha@123";
    private const string Fuso = "America/Sao_Paulo";

    /// <summary>Hoje no fuso do navegador (fixado em São Paulo), o mesmo que a tela envia para a API.</summary>
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(Fuso)));

    private ILocator Lista => Page.GetByRole(AriaRole.List, new() { Name = "Lista de despesas" });
    private ILocator Alerta => Page.GetByRole(AriaRole.Alert);

    private ILocator Item(string descricao) =>
        Lista.GetByRole(AriaRole.Listitem).Filter(new() { Has = Page.GetByText(descricao, new() { Exact = true }) });

    private ILocator Botao(string nome) => Page.GetByRole(AriaRole.Button, new() { Name = nome, Exact = true });

    private static string Iso(DateOnly data) => data.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Br(DateOnly data) => data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    private static string Mes(DateOnly data) => data.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>O navegador roda no fuso de São Paulo, qualquer que seja o fuso da máquina (o CI roda em UTC).</summary>
    public override BrowserNewContextOptions ContextOptions() => new() { TimezoneId = Fuso, Locale = "pt-BR" };

    /// <summary>Cadastra um usuário novo, entra e abre a tela de despesas.</summary>
    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        await EntrarComUsuarioNovoAsync();
    }

    private async Task<string> EntrarComUsuarioNovoAsync()
    {
        var email = $"{Guid.NewGuid():N}@exemplo.com";
        var cadastro = await Page.APIRequest.PostAsync($"{Url}/auth/register",
            new() { DataObject = new { email, password = Senha } });
        Assert.True(cadastro.Ok);

        await Page.GotoAsync(Url);
        await Page.GetByLabel("E-mail").FillAsync(email);
        await Page.GetByLabel("Senha").FillAsync(Senha);
        await Botao("Entrar").ClickAsync();
        await AbrirDespesasAsync();
        return email;
    }

    private async Task AbrirDespesasAsync()
    {
        await Botao("Despesas").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Despesas", Exact = true })).ToBeVisibleAsync();
        // As categorias carregam junto com a tela; espera a padrão aparecer no seletor.
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Moradia" })).ToHaveCountAsync(1);
    }

    private async Task RecarregarAsync()
    {
        await Page.ReloadAsync();
        await AbrirDespesasAsync();
    }

    private async Task AdicionarAsync(string descricao, string categoria, string valor, DateOnly? vencimento = null)
    {
        await Page.GetByLabel("Descrição").FillAsync(descricao);
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = categoria });
        await Page.GetByLabel("Valor (R$)").FillAsync(valor);
        if (vencimento is { } v) await Page.GetByLabel("Vencimento").FillAsync(Iso(v));
        await Botao("Adicionar despesa").ClickAsync();
    }

    /// <summary>Adiciona e espera aparecer na lista (mostrando todas, para não depender do mês).</summary>
    private async Task AdicionarEVerAsync(string descricao, DateOnly vencimento, string valor = "100")
    {
        await AdicionarAsync(descricao, "Moradia", valor, vencimento);
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");
        await Botao("Ver todas").ClickAsync();
        await Expect(Item(descricao)).ToBeVisibleAsync();
    }

    private async Task PagarAsync(string descricao, DateOnly? data = null)
    {
        await Page.GetByRole(AriaRole.Button, new() { Name = $"Marcar {descricao} como paga" }).ClickAsync();
        var grupo = Page.GetByRole(AriaRole.Group, new() { Name = $"Pagamento de {descricao}" });
        if (data is { } d) await grupo.GetByLabel("Data do pagamento").FillAsync(Iso(d));
        await grupo.GetByRole(AriaRole.Button, new() { Name = "Confirmar pagamento" }).ClickAsync();
    }

    // ---- Criar ----

    [Fact]
    public async Task Cria_despesa_pendente()
    {
        await AdicionarAsync("Aluguel de dezembro", "Moradia", "1500,50");

        var item = Item("Aluguel de dezembro");
        await Expect(item).ToBeVisibleAsync();
        await Expect(item).ToContainTextAsync("R$ 1.500,50");
        await Expect(item).ToContainTextAsync($"vence {Br(Hoje)}");
        await Expect(item).ToContainTextAsync("Pendente");
        await Expect(Alerta).ToHaveCountAsync(0);
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");

        await RecarregarAsync();
        await Expect(Item("Aluguel de dezembro")).ToContainTextAsync("Pendente");
    }

    [Fact]
    public async Task Seletor_mostra_so_categorias_de_despesa()
    {
        var opcoes = Page.GetByLabel("Categoria").Locator("option");

        await Expect(opcoes.Filter(new() { HasText = "Alimentação" })).ToHaveCountAsync(1);
        await Expect(opcoes.Filter(new() { HasText = "Salário" })).ToHaveCountAsync(0);
        await Expect(opcoes.Filter(new() { HasText = "Outras receitas" })).ToHaveCountAsync(0);
    }

    // ---- Valor: os dois lados das bordas ----

    [Theory]
    [InlineData("0", "O valor deve ser maior que zero.")]
    [InlineData("-0,01", "O valor deve ser maior que zero.")]
    [InlineData("10,123", "O valor deve ter no máximo 2 casas decimais.")]
    [InlineData("1000000000000", "O valor está acima do máximo permitido (R$ 999.999.999.999,99).")]
    public async Task Valor_invalido_mostra_erro_e_nao_cria_despesa(string valor, string mensagem)
    {
        await AdicionarAsync("Despesa inválida", "Moradia", valor);

        await Expect(Alerta).ToHaveTextAsync(mensagem);
        await Expect(Lista).ToHaveCountAsync(0);
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("Despesa inválida");
    }

    [Theory]
    [InlineData("0,01", "R$ 0,01")]
    [InlineData("10,12", "R$ 10,12")]
    [InlineData("999999999999,99", "R$ 999.999.999.999,99")]
    public async Task Valor_valido_no_limite_e_aceito(string valor, string exibido)
    {
        await AdicionarAsync("Despesa no limite", "Moradia", valor);

        await Expect(Item("Despesa no limite")).ToContainTextAsync(exibido);
        await Expect(Alerta).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Campos_obrigatorios_vazios_mostram_erro()
    {
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Moradia" });
        await Page.GetByLabel("Valor (R$)").FillAsync("10");
        await Botao("Adicionar despesa").ClickAsync();
        await Expect(Alerta).ToHaveTextAsync("Informe a descrição da despesa.");

        await Page.GetByLabel("Descrição").FillAsync("Sem vencimento");
        await Page.GetByLabel("Vencimento").FillAsync("");
        await Botao("Adicionar despesa").ClickAsync();
        await Expect(Alerta).ToHaveTextAsync("Informe o vencimento da despesa.");

        await Expect(Lista).ToHaveCountAsync(0);
    }

    // ---- Atrasada x pendente: ontem, hoje e amanhã ----

    [Theory]
    [InlineData(-1, "Atrasada")]
    [InlineData(0, "Pendente")]
    [InlineData(1, "Pendente")]
    public async Task Status_depende_do_vencimento_em_relacao_a_hoje(int dias, string status)
    {
        await AdicionarEVerAsync("Conta de luz", Hoje.AddDays(dias));

        var item = Item("Conta de luz");
        await Expect(item.Locator("strong")).ToHaveTextAsync(status);

        await RecarregarAsync();
        await Botao("Ver todas").ClickAsync();
        await Expect(Item("Conta de luz").Locator("strong")).ToHaveTextAsync(status);
    }

    // ---- Pagamento ----

    [Fact]
    public async Task Marca_como_paga_com_data_de_hoje_por_padrao_e_desfaz()
    {
        await AdicionarEVerAsync("Internet", Hoje.AddDays(-1));
        await Expect(Item("Internet").Locator("strong")).ToHaveTextAsync("Atrasada");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Marcar Internet como paga" }).ClickAsync();
        await Expect(Page.GetByLabel("Data do pagamento")).ToHaveValueAsync(Iso(Hoje));
        await Page.GetByRole(AriaRole.Button, new() { Name = "Confirmar pagamento" }).ClickAsync();

        var item = Item("Internet");
        await Expect(item.Locator("strong")).ToHaveTextAsync("Paga");
        await Expect(item).ToContainTextAsync($"Paga em {Br(Hoje)}");

        await RecarregarAsync();
        await Botao("Ver todas").ClickAsync();
        await Expect(Item("Internet")).ToContainTextAsync($"Paga em {Br(Hoje)}");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Desfazer pagamento de Internet" }).ClickAsync();
        await Expect(Item("Internet").Locator("strong")).ToHaveTextAsync("Atrasada");
        await Expect(Item("Internet")).Not.ToContainTextAsync("Paga em");
    }

    [Fact]
    public async Task Marca_como_paga_com_data_informada()
    {
        var dataPagamento = Hoje.AddDays(-3);
        await AdicionarEVerAsync("Academia", Hoje.AddDays(5));

        await PagarAsync("Academia", dataPagamento);

        await Expect(Item("Academia")).ToContainTextAsync($"Paga em {Br(dataPagamento)}");
    }

    [Fact]
    public async Task Pagamento_com_data_futura_mostra_erro_e_continua_pendente()
    {
        await AdicionarEVerAsync("Seguro", Hoje.AddDays(5));

        await PagarAsync("Seguro", Hoje.AddDays(1));

        await Expect(Alerta).ToHaveTextAsync("A data do pagamento não pode ser futura.");
        await Expect(Item("Seguro").Locator("strong")).ToHaveTextAsync("Pendente");
    }

    // ---- Editar e excluir ----

    [Fact]
    public async Task Edita_despesa()
    {
        await AdicionarEVerAsync("Mercado", Hoje.AddDays(2), "300");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Editar Mercado" }).ClickAsync();
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("Mercado");
        await Page.GetByLabel("Descrição").FillAsync("Mercado do mês");
        await Page.GetByLabel("Categoria").SelectOptionAsync(new SelectOptionValue { Label = "Alimentação" });
        await Page.GetByLabel("Valor (R$)").FillAsync("450,75");
        await Page.GetByLabel("Vencimento").FillAsync(Iso(Hoje.AddDays(-1)));
        await Botao("Salvar alterações").ClickAsync();

        var item = Item("Mercado do mês");
        await Expect(item).ToContainTextAsync("Alimentação");
        await Expect(item).ToContainTextAsync("R$ 450,75");
        await Expect(item.Locator("strong")).ToHaveTextAsync("Atrasada");
        await Expect(Item("Mercado")).ToHaveCountAsync(0);
        await Expect(Lista.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Exclui_despesa()
    {
        await AdicionarAsync("Streaming", "Lazer", "40");
        await Expect(Item("Streaming")).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Excluir Streaming" }).ClickAsync();

        await Expect(Item("Streaming")).ToHaveCountAsync(0);
        await Expect(Page.GetByText("Nenhuma despesa neste mês.")).ToBeVisibleAsync();

        await RecarregarAsync();
        await Expect(Page.GetByText("Nenhuma despesa neste mês.")).ToBeVisibleAsync();
    }

    // ---- Filtro pelo mês do vencimento ----

    [Fact]
    public async Task Filtra_pelo_mes_do_vencimento_nos_dois_lados_da_virada_do_mes()
    {
        var primeiroDoMes = new DateOnly(Hoje.Year, Hoje.Month, 1);
        var ultimoDoMesPassado = primeiroDoMes.AddDays(-1);
        await AdicionarAsync("Primeiro dia", "Moradia", "100", primeiroDoMes);
        await Expect(Item("Primeiro dia")).ToBeVisibleAsync();
        await AdicionarAsync("Último dia do mês passado", "Moradia", "200", ultimoDoMesPassado);
        await Expect(Page.GetByLabel("Descrição")).ToHaveValueAsync("");

        var mes = Page.GetByLabel("Mês", new() { Exact = true });
        await Expect(mes).ToHaveValueAsync(Mes(Hoje));
        await Expect(Lista.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        await Expect(Item("Primeiro dia")).ToBeVisibleAsync();

        await mes.FillAsync(Mes(ultimoDoMesPassado));
        await Expect(Item("Último dia do mês passado")).ToBeVisibleAsync();
        await Expect(Item("Primeiro dia")).ToHaveCountAsync(0);

        await Botao("Ver todas").ClickAsync();
        await Expect(Lista.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(2);
    }

    // ---- Categoria em uso ----

    [Fact]
    public async Task Categoria_de_despesa_em_uso_nao_pode_ser_excluida()
    {
        await Botao("Categorias").ClickAsync();
        await Page.GetByLabel("Nova categoria").FillAsync("Pets");
        await Page.GetByLabel("Tipo").SelectOptionAsync("Despesa");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Adicionar" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Excluir Pets" })).ToBeVisibleAsync();

        await AbrirDespesasAsync();
        await Expect(Page.GetByLabel("Categoria").Locator("option", new() { HasText = "Pets" })).ToHaveCountAsync(1);
        await AdicionarAsync("Ração", "Pets", "150");
        await Expect(Item("Ração")).ToBeVisibleAsync();

        await Botao("Categorias").ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Excluir Pets" }).ClickAsync();

        await Expect(Alerta).ToHaveTextAsync("Esta categoria está em uso e não pode ser excluída.");
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Excluir Pets" })).ToBeVisibleAsync();
    }

    // ---- Isolamento entre usuários ----

    [Fact]
    public async Task Outro_usuario_nao_ve_as_despesas()
    {
        await AdicionarAsync("Despesa da Ana", "Moradia", "500");
        await Expect(Item("Despesa da Ana")).ToBeVisibleAsync();

        await Botao("Sair").ClickAsync();
        await Expect(Botao("Entrar")).ToBeVisibleAsync();
        await EntrarComUsuarioNovoAsync();

        await Botao("Ver todas").ClickAsync();
        await Expect(Page.GetByText("Nenhuma despesa cadastrada.")).ToBeVisibleAsync();
        await Expect(Page.GetByText("Despesa da Ana")).ToHaveCountAsync(0);
    }
}
