using FinancialControl.Domain.Categorias;
using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Receitas;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FinancialControl.Infrastructure;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<Categoria> Categorias => Set<Categoria>();
    public DbSet<Receita> Receitas => Set<Receita>();
    public DbSet<Despesa> Despesas => Set<Despesa>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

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
            b.HasOne<IdentityUser>().WithMany().HasForeignKey(r => r.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            // A regra "categoria em uso não pode ser excluída" fica no serviço; a FK só garante a integridade.
            b.HasOne<Categoria>().WithMany().HasForeignKey(r => r.CategoriaId).OnDelete(DeleteBehavior.NoAction);
            b.HasIndex(r => new { r.UsuarioId, r.Data });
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
        });
    }
}
