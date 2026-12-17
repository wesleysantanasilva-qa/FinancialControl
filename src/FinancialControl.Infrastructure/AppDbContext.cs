using FinancialControl.Domain.Categorias;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FinancialControl.Infrastructure;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<Categoria> Categorias => Set<Categoria>();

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
    }
}
