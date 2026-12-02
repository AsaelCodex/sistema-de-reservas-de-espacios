using Microsoft.EntityFrameworkCore;
using SistemaDeReservas.Core.Reservations;

namespace SistemaDeReservas.Infrastructure.Data;

public partial class AppDbContext
{
    public DbSet<Reserva> Reservas { get; set; }
    public DbSet<Espacio> Espacios { get; set; }
    public DbSet<TipoEspacio> TiposEspacio { get; set; }
    public DbSet<Ubicacion> Ubicaciones { get; set; }

    partial void ConfigurarReservas(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Reserva>(reserva =>
        {
            reserva.Property(r => r.Espacio).HasMaxLength(200);
            reserva.HasOne(r => r.EspacioCatalogo)
                .WithMany()
                .HasForeignKey(r => r.EspacioId)
                .OnDelete(DeleteBehavior.Restrict);
            reserva.HasOne(r => r.Usuario)
                .WithMany()
                .HasForeignKey(r => r.UsuarioId);
            // RF-REP-02, RF-REP-04, RF-REP-05 y RF-NEG-08: índices para el
            // reporte de reservas por espacio filtrado por fecha de calendario,
            // estados elegibles y, para Estándar, por propietario.
            reserva.HasIndex(r => new { r.Fecha, r.Estado, r.Espacio });
            reserva.HasIndex(r => new { r.UsuarioId, r.Fecha, r.Estado, r.Espacio });
        });
        modelBuilder.Entity<Espacio>(espacio =>
        {
            espacio.Property(e => e.Nombre).HasMaxLength(200);
            espacio.HasIndex(e => e.Nombre).IsUnique();
            espacio.HasOne(e => e.TipoEspacio).WithMany()
                .HasForeignKey(e => e.TipoEspacioId).OnDelete(DeleteBehavior.Restrict);
            espacio.HasOne(e => e.Ubicacion).WithMany()
                .HasForeignKey(e => e.UbicacionId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<TipoEspacio>(tipo =>
        {
            tipo.Property(t => t.Nombre).HasMaxLength(200);
            tipo.HasIndex(t => t.Nombre).IsUnique();
            tipo.HasData(new TipoEspacio { Id = TipoEspacio.SinEspecificarId, Nombre = "Sin especificar" });
        });
        modelBuilder.Entity<Ubicacion>(ubicacion =>
        {
            ubicacion.Property(u => u.Nombre).HasMaxLength(200);
            ubicacion.HasIndex(u => u.Nombre).IsUnique();
            ubicacion.HasData(new Ubicacion { Id = Ubicacion.SinEspecificarId, Nombre = "Sin especificar" });
        });
    }
}
