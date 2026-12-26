using FinancialControl.Application.Recorrencias;
using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Recorrencias;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Tests;

/// <summary>
/// "Repetir todo mês" nos formulários, sem banco: as regras de data por tipo (<see cref="RegrasDeRepeticao"/>) e o
/// vínculo do registro como primeira ocorrência. Datas esperadas escritas à mão (hoje = 15/01/2027).
/// </summary>
public class RegrasDeRepeticaoTests
{
    private const string Usuario = "usuario-1";
    private static readonly DateOnly Hoje = new(2027, 1, 15);
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");

    private static DateOnly D(int ano, int mes, int dia) => new(ano, mes, dia);
    private static MesDeReferencia M(string mes) => MesDeReferencia.Ler(mes);

    private static DadosRepeticao Repetir(string? regra = null, DateOnly? ate = null) => new(true, regra, ate);

    private static ErroRepeticao? Erro(TipoRecorrencia tipo, DadosRepeticao dados, DateOnly data,
        MesDeReferencia? referencia = null, int parcelas = 1, DateOnly? hoje = null) =>
        RegrasDeRepeticao.Validar(tipo, dados, data, hoje ?? Hoje, referencia, parcelas).Falha?.Erro;

    // ---- Regra do dia ----

    [Fact]
    public void Sem_regra_vale_dia_fixo_e_mesmo_mes()
    {
        var (regras, falha) = RegrasDeRepeticao.Validar(TipoRecorrencia.Despesa, Repetir(), D(2027, 2, 10), Hoje);

        Assert.Null(falha);
        Assert.Equal(new RegrasDeRepeticao.Regras(RegraDoDia.DiaFixo, ReferenciaDaReceita.MesmoMes), regras);
    }

    [Theory]
    [InlineData("UltimoDiaUtil")]
    [InlineData("ultimodiautil")]
    public void Ultimo_dia_util_com_a_data_certa_e_aceito(string regra)
    {
        var (regras, falha) = RegrasDeRepeticao.Validar(TipoRecorrencia.Receita, Repetir(regra), D(2027, 1, 29), Hoje);

        Assert.Null(falha);
        Assert.Equal(RegraDoDia.UltimoDiaUtil, regras!.Regra);
    }

    [Theory]
    [InlineData(2027, 1, 28, 2027, 1, 29)]  // quinta; o último útil é sexta 29
    [InlineData(2027, 1, 31, 2027, 1, 29)]  // domingo
    [InlineData(2027, 2, 28, 2027, 2, 26)]  // domingo
    [InlineData(2027, 7, 31, 2027, 7, 30)]  // sábado
    [InlineData(2027, 3, 30, 2027, 3, 31)]  // terça; 31/03 é quarta
    public void Ultimo_dia_util_com_outra_data_e_recusado_com_a_data_correta(int a, int m, int d, int ca, int cm, int cd)
    {
        var (_, falha) = RegrasDeRepeticao.Validar(TipoRecorrencia.Despesa, Repetir("UltimoDiaUtil"), D(a, m, d), Hoje);

        Assert.Equal(new FalhaRepeticao(ErroRepeticao.DataNaoEhUltimoDiaUtil, D(ca, cm, cd)), falha);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("Semanal")]
    public void Regra_desconhecida_e_recusada(string regra) =>
        Assert.Equal(ErroRepeticao.RegraDoDiaInvalida, Erro(TipoRecorrencia.Receita, Repetir(regra), D(2027, 1, 29)));

    [Fact]
    public void Regra_ou_repetir_ate_sem_repetir_e_recusado()
    {
        Assert.Equal(ErroRepeticao.CamposSemRepetir,
            Erro(TipoRecorrencia.Receita, new DadosRepeticao(null, "DiaFixo", null), D(2027, 1, 29)));
        Assert.Equal(ErroRepeticao.CamposSemRepetir,
            Erro(TipoRecorrencia.Despesa, new DadosRepeticao(false, null, D(2027, 6, 30)), D(2027, 1, 29)));
    }

    [Fact]
    public void Sem_nenhum_campo_nao_ha_repeticao()
    {
        Assert.False(DadosRepeticao.Nenhuma.TemAlgumCampo);
        Assert.False(new DadosRepeticao(false, null, null).TemAlgumCampo);
        Assert.True(new DadosRepeticao(true, null, null).TemAlgumCampo);
    }

    // ---- Datas por tipo ----

    [Theory]
    [InlineData(2027, 1, 1)]   // 1º dia do mês atual
    [InlineData(2027, 1, 5)]   // já passou, mas no mês atual
    [InlineData(2027, 2, 10)]  // mês futuro
    [InlineData(2030, 6, 10)]  // além da janela
    public void Receita_e_despesa_aceitam_mes_atual_ou_futuro(int a, int m, int d)
    {
        Assert.Null(Erro(TipoRecorrencia.Receita, Repetir(), D(a, m, d)));
        Assert.Null(Erro(TipoRecorrencia.Despesa, Repetir(), D(a, m, d)));
    }

    [Fact]
    public void Receita_e_despesa_em_mes_anterior_ao_atual_sao_recusadas()
    {
        Assert.Equal(ErroRepeticao.DataAnteriorAoMesAtual, Erro(TipoRecorrencia.Receita, Repetir(), D(2026, 12, 31)));
        Assert.Equal(ErroRepeticao.DataAnteriorAoMesAtual, Erro(TipoRecorrencia.Despesa, Repetir(), D(2026, 12, 31)));
    }

    [Theory]
    [InlineData(2027, 1, 1)]
    [InlineData(2027, 1, 15)]
    public void Compra_no_mes_atual_e_aceita(int a, int m, int d) =>
        Assert.Null(Erro(TipoRecorrencia.CompraCartao, Repetir(), D(a, m, d)));

    [Theory]
    [InlineData(2026, 12, 31)]
    [InlineData(2027, 2, 1)]
    public void Compra_fora_do_mes_atual_e_recusada(int a, int m, int d) =>
        Assert.Equal(ErroRepeticao.DataForaDoMesAtual, Erro(TipoRecorrencia.CompraCartao, Repetir(), D(a, m, d)));

    [Fact]
    public void Compra_so_repete_no_dia_fixo_e_a_vista()
    {
        Assert.Equal(ErroRepeticao.SoDiaFixoNaCompra,
            Erro(TipoRecorrencia.CompraCartao, Repetir("UltimoDiaUtil"), D(2027, 1, 15)));
        Assert.Null(Erro(TipoRecorrencia.CompraCartao, Repetir("DiaFixo"), D(2027, 1, 15)));
        Assert.Equal(ErroRepeticao.SoAVista, Erro(TipoRecorrencia.CompraCartao, Repetir(), D(2027, 1, 15), parcelas: 2));
    }

    // ---- Mês de referência (só receita) ----

    [Theory]
    [InlineData("2027-01", ReferenciaDaReceita.MesmoMes)]
    [InlineData("2027-02", ReferenciaDaReceita.MesSeguinte)]
    public void Mes_de_referencia_igual_ou_seguinte_define_a_regra(string mes, ReferenciaDaReceita esperada)
    {
        var (regras, _) = RegrasDeRepeticao.Validar(TipoRecorrencia.Receita, Repetir(), D(2027, 1, 29), Hoje, M(mes));

        Assert.Equal(esperada, regras!.Referencia);
    }

    [Fact]
    public void Mes_seguinte_de_dezembro_e_janeiro_do_ano_seguinte()
    {
        var (regras, _) = RegrasDeRepeticao.Validar(TipoRecorrencia.Receita, Repetir(), D(2027, 12, 30), Hoje, M("2028-01"));

        Assert.Equal(ReferenciaDaReceita.MesSeguinte, regras!.Referencia);
    }

    [Theory]
    [InlineData("2026-12")]
    [InlineData("2027-03")]
    [InlineData("2027-04")]
    [InlineData("2028-01")]
    public void Outro_mes_de_referencia_e_recusado(string mes) =>
        Assert.Equal(ErroRepeticao.MesDeReferenciaForaDaRegra,
            Erro(TipoRecorrencia.Receita, Repetir(), D(2027, 1, 29), M(mes)));

    // ---- Repetir até ----

    [Fact]
    public void Repetir_ate_igual_ou_depois_da_data_e_aceito_e_antes_e_recusado()
    {
        Assert.Null(Erro(TipoRecorrencia.Despesa, Repetir(ate: D(2027, 2, 10)), D(2027, 2, 10)));
        Assert.Null(Erro(TipoRecorrencia.Despesa, Repetir(ate: D(2027, 6, 30)), D(2027, 2, 10)));
        Assert.Equal(ErroRepeticao.RepetirAteAntesDaData,
            Erro(TipoRecorrencia.Despesa, Repetir(ate: D(2027, 2, 9)), D(2027, 2, 10)));
        // Antes da data mas depois do início do mês (o início da recorrência) também é recusado.
        Assert.Equal(ErroRepeticao.RepetirAteAntesDaData,
            Erro(TipoRecorrencia.CompraCartao, Repetir(ate: D(2027, 1, 1)), D(2027, 1, 5)));
    }

    // ---- Vínculo como primeira ocorrência ----

    [Fact]
    public void Receita_vinculada_e_ocorrencia_do_mes_sem_ajuste_e_mantem_status_e_referencia()
    {
        var recorrencia = Recorrencia.Criar(Usuario, TipoRecorrencia.Receita, "Salário", Salario, 3000m,
            RegraDoDia.UltimoDiaUtil, null, D(2027, 1, 1), null, null, ReferenciaDaReceita.MesSeguinte);
        var receita = Receita.Criar(Usuario, "Salário", Salario, 3000m, D(2027, 1, 29), StatusReceita.Recebida, M("2027-02"));

        receita.VincularComoPrimeiraOcorrencia(recorrencia, M("2027-01"));

        Assert.Equal((recorrencia.Id, M("2027-01"), false), (receita.RecorrenciaId, receita.MesOcorrencia, receita.AjustadaManualmente));
        Assert.Equal((StatusReceita.Recebida, M("2027-02")), (receita.Status, receita.MesReferencia));
    }

    [Fact]
    public void Despesa_nao_vincula_a_recorrencia_de_outro_tipo_ou_usuario_nem_duas_vezes()
    {
        var deReceita = Recorrencia.Criar(Usuario, TipoRecorrencia.Receita, "Salário", Salario, 10m, 5, D(2027, 1, 1),
            null, null);
        var deOutro = Recorrencia.Criar("outro", TipoRecorrencia.Despesa, "Luz", Moradia, 10m, 5, D(2027, 1, 1), null, null);
        var certa = Recorrencia.Criar(Usuario, TipoRecorrencia.Despesa, "Luz", Moradia, 10m, 5, D(2027, 1, 1), null, null);
        var despesa = Despesa.Criar(Usuario, "Luz", Moradia, 10m, D(2027, 1, 5));

        Assert.Throws<InvalidOperationException>(() => despesa.VincularComoPrimeiraOcorrencia(deReceita, M("2027-01")));
        Assert.Throws<ArgumentException>(() => despesa.VincularComoPrimeiraOcorrencia(deOutro, M("2027-01")));
        despesa.VincularComoPrimeiraOcorrencia(certa, M("2027-01"));
        Assert.Throws<InvalidOperationException>(() => despesa.VincularComoPrimeiraOcorrencia(certa, M("2027-01")));
    }

    [Fact]
    public void Compra_parcelada_ou_de_outro_cartao_nao_vincula()
    {
        var cartao = Cartao.Criar(Usuario, "Nubank", 10, 17);
        var outro = Cartao.Criar(Usuario, "Inter", 10, 17);
        var recorrencia = Recorrencia.Criar(Usuario, TipoRecorrencia.CompraCartao, "Assinatura", Moradia, 100m, 5,
            D(2027, 1, 1), null, cartao.Id);
        var parcelada = Compra.Criar(Usuario, "Assinatura", Moradia, 100m, D(2027, 1, 5), cartao, Hoje,
            quantidadeParcelas: 3);
        var noOutro = Compra.Criar(Usuario, "Assinatura", Moradia, 100m, D(2027, 1, 5), outro, Hoje);
        var certa = Compra.Criar(Usuario, "Assinatura", Moradia, 100m, D(2027, 1, 5), cartao, Hoje);

        Assert.Throws<InvalidOperationException>(() => parcelada.VincularComoPrimeiraOcorrencia(recorrencia, M("2027-01")));
        Assert.Throws<ArgumentException>(() => noOutro.VincularComoPrimeiraOcorrencia(recorrencia, M("2027-01")));
        certa.VincularComoPrimeiraOcorrencia(recorrencia, M("2027-01"));
        Assert.Equal((recorrencia.Id, M("2027-01"), false), (certa.RecorrenciaId, certa.MesOcorrencia, certa.AjustadaManualmente));
    }
}
