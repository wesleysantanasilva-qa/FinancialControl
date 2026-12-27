using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Categorias;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Faturas;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Recorrencias;
using FinancialControl.Domain.Saldos;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using FinancialControl.Infrastructure.Usuarios;

namespace FinancialControl.Infrastructure;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<Categoria> Categorias => Set<Categoria>();
    public DbSet<Receita> Receitas => Set<Receita>();
    public DbSet<Despesa> Despesas => Set<Despesa>();
    public DbSet<Cartao> Cartoes => Set<Cartao>();
    public DbSet<Compra> Compras => Set<Compra>();
    public DbSet<PagamentoFatura> PagamentosFatura => Set<PagamentoFatura>();
    public DbSet<Recorrencia> Recorrencias => Set<Recorrencia>();
    public DbSet<CreditoEstorno> CreditosEstorno => Set<CreditoEstorno>();

    /// <summary>Mês AAAA-MM gravado como texto (receitas, compras e ocorrências de recorrência).</summary>
    private static ValueConverter<MesDeReferencia, string> MesComoTexto() =>
        new(m => m.ToString(), s => MesDeReferencia.Ler(s));

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Papéis Admin e Usuario, com IDs fixos.
        builder.Entity<IdentityRole>().HasData(PapeisPadrao.Todos);

        builder.Entity<Categoria>(b =>
        {
            b.ToTable("Categorias");
            b.HasKey(c => c.Id);
            b.Property(c => c.Id).ValueGeneratedNever();
            b.Property(c => c.Nome).HasMaxLength(100).IsRequired();
            b.Property(c => c.NomeNormalizado).HasMaxLength(100).IsRequired();
            b.Property(c => c.Tipo).IsRequired();
            b.HasOne<IdentityUser>().WithMany().HasForeignKey(c => c.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(c => new { c.UsuarioId, c.Tipo, c.NomeNormalizado }).IsUnique();

            b.HasData(CategoriasPadrao.Todas.Select(c =>
                new { c.Id, c.UsuarioId, c.Nome, c.NomeNormalizado, c.Tipo, c.Padrao }));
        });

        builder.Entity<Receita>(b =>
        {
            b.ToTable("Receitas");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.Property(r => r.UsuarioId).IsRequired();
            b.Property(r => r.Descricao).HasMaxLength(Receita.TamanhoMaximoDescricao).IsRequired();
            b.Property(r => r.Valor).HasPrecision(14, 2);
            b.Property(r => r.Status).IsRequired();
            // Gravado como texto AAAA-MM; nulo quando a receita vale pelo mês da data.
            b.Property(r => r.MesReferencia)
                .HasConversion(new ValueConverter<MesDeReferencia, string>(m => m.ToString(), s => MesDeReferencia.Ler(s)))
                .HasMaxLength(7)
                .IsRequired(false);
            b.Ignore(r => r.MesEfetivo);
            b.HasOne<IdentityUser>().WithMany().HasForeignKey(r => r.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            // A regra "categoria em uso não pode ser excluída" fica no serviço; a FK só garante a integridade.
            b.HasOne<Categoria>().WithMany().HasForeignKey(r => r.CategoriaId).OnDelete(DeleteBehavior.NoAction);
            b.HasIndex(r => new { r.UsuarioId, r.Data });
            b.HasIndex(r => new { r.UsuarioId, r.MesReferencia });
            // Ocorrência de receita fixa: no máximo uma por mês da ocorrência (não confundir com o mês de
            // referência). Excluir a recorrência anula o vínculo (histórico fica).
            b.Property(r => r.MesOcorrencia).HasConversion(MesComoTexto()).HasMaxLength(7).IsRequired(false);
            b.Property(r => r.AjustadaManualmente).IsRequired();
            b.Ignore(r => r.EhOcorrencia);
            b.HasOne<Recorrencia>().WithMany().HasForeignKey(r => r.RecorrenciaId).OnDelete(DeleteBehavior.SetNull);
            b.HasIndex(r => new { r.RecorrenciaId, r.MesOcorrencia }).IsUnique();
        });

        builder.Entity<Despesa>(b =>
        {
            b.ToTable("Despesas");
            b.HasKey(d => d.Id);
            b.Property(d => d.Id).ValueGeneratedNever();
            b.Property(d => d.UsuarioId).IsRequired();
            b.Property(d => d.Descricao).HasMaxLength(Despesa.TamanhoMaximoDescricao).IsRequired();
            b.Property(d => d.Valor).HasPrecision(14, 2);
            b.Property(d => d.Status).IsRequired();
            // "Atrasada" não é gravada: é calculada na leitura com a data local do usuário.
            b.HasOne<IdentityUser>().WithMany().HasForeignKey(d => d.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            // A regra "categoria em uso não pode ser excluída" fica no serviço; a FK só garante a integridade.
            b.HasOne<Categoria>().WithMany().HasForeignKey(d => d.CategoriaId).OnDelete(DeleteBehavior.NoAction);
            b.HasIndex(d => new { d.UsuarioId, d.Vencimento });
            // Ocorrência de recorrência: no máximo uma por mês. Excluir a recorrência anula o vínculo (histórico fica).
            b.Property(d => d.MesOcorrencia).HasConversion(MesComoTexto()).HasMaxLength(7).IsRequired(false);
            b.Property(d => d.AjustadaManualmente).IsRequired();
            b.Ignore(d => d.EhOcorrencia);
            b.HasOne<Recorrencia>().WithMany().HasForeignKey(d => d.RecorrenciaId).OnDelete(DeleteBehavior.SetNull);
            b.HasIndex(d => new { d.RecorrenciaId, d.MesOcorrencia }).IsUnique();
        });

        builder.Entity<Cartao>(b =>
        {
            b.ToTable("Cartoes", t =>
            {
                t.HasCheckConstraint("CK_Cartoes_DiaFechamento", "\"DiaFechamento\" BETWEEN 1 AND 31");
                t.HasCheckConstraint("CK_Cartoes_DiaVencimento", "\"DiaVencimento\" BETWEEN 1 AND 31");
            });
            b.HasKey(c => c.Id);
            b.Property(c => c.Id).ValueGeneratedNever();
            b.Property(c => c.UsuarioId).IsRequired();
            b.Property(c => c.Nome).HasMaxLength(Cartao.TamanhoMaximoNome).IsRequired();
            b.Property(c => c.NomeNormalizado).HasMaxLength(Cartao.TamanhoMaximoNome).IsRequired();
            b.Property(c => c.DiaFechamento).IsRequired();
            b.Property(c => c.DiaVencimento).IsRequired();
            b.Property(c => c.Ativo).IsRequired();
            b.HasOne<IdentityUser>().WithMany().HasForeignKey(c => c.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            // Nome único por usuário, entre ativos e inativos; o serviço devolve 409 antes de chegar aqui.
            b.HasIndex(c => new { c.UsuarioId, c.NomeNormalizado }).IsUnique();
        });

        builder.Entity<Compra>(b =>
        {
            b.ToTable("Compras");
            b.HasKey(c => c.Id);
            b.Property(c => c.Id).ValueGeneratedNever();
            b.Property(c => c.UsuarioId).IsRequired();
            b.Property(c => c.Descricao).HasMaxLength(Compra.TamanhoMaximoDescricao).IsRequired();
            b.Property(c => c.Valor).HasPrecision(14, 2);
            b.Property(c => c.DataCompra).IsRequired();
            // Gravado como texto AAAA-MM; nulo quando o vencimento da 1ª parcela é calculado automaticamente.
            b.Property(c => c.MesFaturaAjustado)
                .HasConversion(new ValueConverter<MesDeReferencia, string>(m => m.ToString(), s => MesDeReferencia.Ler(s)))
                .HasMaxLength(7)
                .IsRequired(false);
            b.Ignore(c => c.MesFatura);
            b.Ignore(c => c.VencimentoFatura);
            b.Ignore(c => c.QuantidadeParcelas);
            b.Ignore(c => c.TemParcelaTravada);
            b.HasOne<IdentityUser>().WithMany().HasForeignKey(c => c.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            // "Categoria/cartão com compras não podem ser excluídos" fica no serviço; as FKs só garantem a integridade.
            b.HasOne<Categoria>().WithMany().HasForeignKey(c => c.CategoriaId).OnDelete(DeleteBehavior.NoAction);
            b.HasOne<Cartao>().WithMany().HasForeignKey(c => c.CartaoId).OnDelete(DeleteBehavior.NoAction);
            // Excluir a compra apaga as parcelas; tirar uma parcela da lista (regerar) também a apaga.
            b.HasMany(c => c.Parcelas).WithOne().HasForeignKey(p => p.CompraId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(c => c.Parcelas).HasField("_parcelas").UsePropertyAccessMode(PropertyAccessMode.Field);
            b.HasIndex(c => c.UsuarioId);
            // Ocorrência de recorrência: no máximo uma por mês. Excluir a recorrência anula o vínculo (histórico fica).
            b.Property(c => c.MesOcorrencia).HasConversion(MesComoTexto()).HasMaxLength(7).IsRequired(false);
            b.Property(c => c.AjustadaManualmente).IsRequired();
            b.Ignore(c => c.EhOcorrencia);
            b.HasOne<Recorrencia>().WithMany().HasForeignKey(c => c.RecorrenciaId).OnDelete(DeleteBehavior.SetNull);
            b.HasIndex(c => new { c.RecorrenciaId, c.MesOcorrencia }).IsUnique();
            // Estorno (US10): compras existentes ficam não estornadas, sem crédito e sem parcelas removidas.
            b.Property(c => c.EstornadaEm).IsRequired(false);
            b.Property(c => c.CreditoGerado).HasPrecision(14, 2).HasDefaultValue(0m);
            b.Property(c => c.ParcelasRemovidas).HasDefaultValue(0);
            b.Ignore(c => c.Estornada);
        });

        builder.Entity<Recorrencia>(b =>
        {
            b.ToTable("Recorrencias", t =>
            {
                // Dia fixo exige o dia (1 a 31); último dia útil não tem dia.
                t.HasCheckConstraint("CK_Recorrencias_DiaDoMes",
                    $"(\"RegraDoDia\" = {(int)RegraDoDia.DiaFixo} AND \"DiaDoMes\" IS NOT NULL AND \"DiaDoMes\" BETWEEN {Recorrencia.PrimeiroDia} AND {Recorrencia.UltimoDia})"
                    + $" OR (\"RegraDoDia\" = {(int)RegraDoDia.UltimoDiaUtil} AND \"DiaDoMes\" IS NULL)");
                // "Mês seguinte" só na receita fixa.
                t.HasCheckConstraint("CK_Recorrencias_ReferenciaDaReceita",
                    $"\"ReferenciaDaReceita\" = {(int)ReferenciaDaReceita.MesmoMes}"
                    + $" OR (\"ReferenciaDaReceita\" = {(int)ReferenciaDaReceita.MesSeguinte} AND \"Tipo\" = {(int)TipoRecorrencia.Receita})");
                t.HasCheckConstraint("CK_Recorrencias_Valor", "\"Valor\" >= 0.01");
                t.HasCheckConstraint("CK_Recorrencias_Fim", "\"Fim\" IS NULL OR \"Fim\" >= \"Inicio\"");
            });
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.Property(r => r.UsuarioId).IsRequired();
            b.Property(r => r.Tipo).IsRequired();
            b.Property(r => r.Descricao).HasMaxLength(Recorrencia.TamanhoMaximoDescricao).IsRequired();
            b.Property(r => r.Valor).HasPrecision(14, 2);
            b.Property(r => r.RegraDoDia).IsRequired();
            b.Property(r => r.DiaDoMes).IsRequired(false);
            b.Property(r => r.ReferenciaDaReceita).IsRequired();
            b.Property(r => r.Inicio).IsRequired();
            b.HasOne<IdentityUser>().WithMany().HasForeignKey(r => r.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            // "Categoria/cartão em uso não podem ser excluídos" fica no serviço; as FKs só garantem a integridade.
            b.HasOne<Categoria>().WithMany().HasForeignKey(r => r.CategoriaId).OnDelete(DeleteBehavior.NoAction);
            b.HasOne<Cartao>().WithMany().HasForeignKey(r => r.CartaoId).OnDelete(DeleteBehavior.NoAction);
            b.HasIndex(r => r.UsuarioId);
        });

        builder.Entity<Parcela>(b =>
        {
            b.ToTable("Parcelas", t =>
            {
                t.HasCheckConstraint("CK_Parcelas_Numero", $"\"Numero\" BETWEEN {Parcelamento.MinimoParcelas} AND {Parcelamento.MaximoParcelas}");
                t.HasCheckConstraint("CK_Parcelas_Valor", "\"Valor\" >= 0.01");
            });
            b.HasKey(p => p.Id);
            b.Property(p => p.Id).ValueGeneratedNever();
            b.Property(p => p.Numero).IsRequired();
            b.Property(p => p.Valor).HasPrecision(14, 2);
            b.Property(p => p.Vencimento).IsRequired();
            b.Property(p => p.Travada).IsRequired();
            b.Ignore(p => p.MesFatura);
            b.HasIndex(p => new { p.CompraId, p.Numero }).IsUnique();
            b.HasIndex(p => p.Vencimento);
        });

        builder.Entity<PagamentoFatura>(b =>
        {
            b.ToTable("PagamentosFatura", t =>
            {
                t.HasCheckConstraint("CK_PagamentosFatura_MesFatura", "EXTRACT(DAY FROM \"MesFatura\") = 1");
                t.HasCheckConstraint("CK_PagamentosFatura_ValorPago", "\"ValorPago\" >= 0.01");
            });
            b.HasKey(p => p.Id);
            b.Property(p => p.Id).ValueGeneratedNever();
            b.Property(p => p.UsuarioId).IsRequired();
            b.Property(p => p.MesFatura).IsRequired();
            b.Property(p => p.DataPagamento).IsRequired();
            b.Property(p => p.ValorPago).HasPrecision(14, 2);
            b.Ignore(p => p.Mes);
            b.HasOne<IdentityUser>().WithMany().HasForeignKey(p => p.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            // Cartão com compras não pode ser excluído (serviço); a FK só garante a integridade.
            b.HasOne<Cartao>().WithMany().HasForeignKey(p => p.CartaoId).OnDelete(DeleteBehavior.NoAction);
            // Uma fatura (cartão + mês) tem no máximo um pagamento.
            b.HasIndex(p => new { p.CartaoId, p.MesFatura }).IsUnique();
            b.HasIndex(p => new { p.UsuarioId, p.MesFatura });
        });

        builder.Entity<CreditoEstorno>(b =>
        {
            b.ToTable("CreditosEstorno", t => t.HasCheckConstraint("CK_CreditosEstorno_Valor", "\"Valor\" >= 0.01"));
            b.HasKey(c => c.Id);
            b.Property(c => c.Id).ValueGeneratedNever();
            b.Property(c => c.UsuarioId).IsRequired();
            b.Property(c => c.DescricaoDaCompra).HasMaxLength(Compra.TamanhoMaximoDescricao).IsRequired();
            b.Property(c => c.Valor).HasPrecision(14, 2);
            b.Property(c => c.EstornadaEm).IsRequired();
            b.Property(c => c.APartirDe).IsRequired();
            b.Ignore(c => c.MesAPartirDe);
            b.HasOne<IdentityUser>().WithMany().HasForeignKey(c => c.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            // Compra estornada não pode ser excluída (serviço); as FKs só garantem a integridade.
            b.HasOne<Compra>().WithMany().HasForeignKey(c => c.CompraId).OnDelete(DeleteBehavior.NoAction);
            b.HasOne<Cartao>().WithMany().HasForeignKey(c => c.CartaoId).OnDelete(DeleteBehavior.NoAction);
            b.HasOne<Categoria>().WithMany().HasForeignKey(c => c.CategoriaId).OnDelete(DeleteBehavior.NoAction);
            // Uma compra gera no máximo um crédito (também protege de dois estornos ao mesmo tempo).
            b.HasIndex(c => c.CompraId).IsUnique();
            b.HasIndex(c => new { c.UsuarioId, c.CartaoId });
        });
    }
}
