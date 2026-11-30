using Microsoft.EntityFrameworkCore;
using SistemaDeReservas.Business.Reportes;
using SistemaDeReservas.Business.Reservas;
using SistemaDeReservas.Core.Reports;
using SistemaDeReservas.Core.Reservations;
using SistemaDeReservas.Core.Users;
using SistemaDeReservas.Infrastructure.Repositories;

namespace SistemaDeReservas.Tests.Persistencia;

/// <summary>
/// A3-H02 (RF-REP-02, RF-REP-03 y D-REP-06): el reporte de horas reservadas
/// debe sumar la duración real de cada reserva. La consulta SQL usaba
/// <c>DATEDIFF(second, ...)</c>, que cuenta cruces de segundo y no segundos
/// transcurridos; con horas fraccionarias aceptadas por la API el total se
/// infla. La prueba usa SQL Server LocalDB, porque el repositorio de prueba en
/// memoria resta <see cref="TimeSpan"/> exactos y oculta la diferencia.
/// </summary>
[Collection(ColeccionPersistencia.NombreColeccionPersistencia)]
public class A3H02ReporteDuracionPersistenciaTests : BasePruebaPersistencia
{
    [LocalDbFact]
    [Trait("Categoria", "Persistencia")]
    [Trait("Requerimiento", "RF-REP-02")]
    [Trait("Requerimiento", "RF-REP-03")]
    [Trait("Requerimiento", "D-REP-06")]
    public async Task A3H02_Reporte_NoDebeInflarHorasPorSegundosIncompletos()
    {
        // Arrange: una reserva exacta de 1 h y otra de 17.9 s (10:00:00.200 a
        // 10:00:18.100). La duración real total es 1.004972... h, que se
        // proyecta como 1.00 con dos decimales.
        var admin = await CrearUsuarioAsync(Rol.Administrador);
        var fecha = new DateTime(2026, 3, 15);
        var inicioFraccionario = new TimeSpan(0, 10, 0, 0, 200);
        var finFraccionario = new TimeSpan(0, 10, 0, 18, 100);
        var creacion = await CrearReservaAsync(
            admin.Id, Rol.Administrador, "SALON A", fecha, inicioFraccionario, finFraccionario);
        Assert.Equal(EstadoCreacionReserva.Creada, creacion.Estado);
        var idFraccionaria = creacion.Reserva!.Id;

        await using (var escritura = NuevoContexto())
        {
            var repositorio = new ReservaRepository(escritura);
            await repositorio.GuardarAsync(NuevaReserva(
                admin.Id,
                fecha,
                new TimeSpan(0, 8, 0, 0, 0),
                new TimeSpan(0, 9, 0, 0, 0)));
            var fraccionaria = await escritura.Reservas.SingleAsync(r => r.Id == idFraccionaria);
            fraccionaria.Estado = EstadoReserva.Confirmada;
            await escritura.SaveChangesAsync();
        }

        await using var lectura = NuevoContexto();
        var persistida = await lectura.Reservas.AsNoTracking()
            .SingleAsync(r => r.Id == idFraccionaria);
        Assert.Equal(inicioFraccionario, persistida.HoraInicio);
        Assert.Equal(finFraccionario, persistida.HoraFin);
        var servicio = new ReservasPorEspacioService(new ReservaRepository(lectura));

        // Act
        var resultado = await servicio.ConsultarAsync(
            new ActorReporte(admin.Id, Rol.Administrador),
            "2026-03-01",
            "2026-03-31");

        // Assert
        Assert.Equal(EstadoReporteReservasPorEspacio.Generado, resultado.Estado);
        Assert.Equal(2, resultado.Reporte!.TotalReservas);

        var grupo = Assert.Single(resultado.Reporte.Grupos);
        Assert.Equal("SALON A", grupo.Espacio);
        Assert.Equal(1.00m, grupo.HorasTotales);
        Assert.Equal(0.50m, grupo.DuracionPromedioHoras);
        Assert.Equal(1.00m, resultado.Reporte.TotalHoras);
    }

    [LocalDbFact]
    [Trait("Categoria", "Persistencia")]
    [Trait("Requerimiento", "RF-REP-02")]
    [Trait("Requerimiento", "D-REP-06")]
    public async Task A3H02_Reporte_RedondeaElPuntoMedioDelTotalEntreEspacios()
    {
        var admin = await CrearUsuarioAsync(Rol.Administrador);
        var fecha = new DateTime(2026, 3, 15);
        await using (var escritura = NuevoContexto())
        {
            var repositorio = new ReservaRepository(escritura);
            var duraciones = new[] { 3L, 3L, TimeSpan.FromSeconds(18).Ticks - 6 };
            for (var indice = 0; indice < duraciones.Length; indice++)
            {
                var reserva = NuevaReserva(admin.Id, fecha, TimeSpan.Zero,
                    TimeSpan.FromTicks(duraciones[indice]));
                reserva.Espacio = $"SALON {indice}";
                await repositorio.GuardarAsync(reserva);
            }
        }

        await using var lectura = NuevoContexto();
        var servicio = new ReservasPorEspacioService(new ReservaRepository(lectura));
        var resultado = await servicio.ConsultarAsync(
            new ActorReporte(admin.Id, Rol.Administrador), "2026-03-15", "2026-03-15");

        Assert.Equal(EstadoReporteReservasPorEspacio.Generado, resultado.Estado);
        Assert.Equal(3, resultado.Reporte!.TotalReservas);
        Assert.Equal(0.01m, resultado.Reporte.TotalHoras);
    }

    [LocalDbFact]
    [Trait("Categoria", "Persistencia")]
    [Trait("Requerimiento", "RF-REP-02")]
    [Trait("Requerimiento", "D-REP-06")]
    public async Task A3H02_Repositorio_SumaDuracionesDeCasiUnDiaYDeUnTick()
    {
        var admin = await CrearUsuarioAsync(Rol.Administrador);
        var fecha = new DateTime(2026, 3, 15);
        var inicioLargo = TimeSpan.FromTicks(3);
        var finLargo = TimeSpan.FromDays(1) - TimeSpan.FromTicks(12);
        var finCorto = TimeSpan.FromMilliseconds(1);
        var inicioCorto = finCorto - TimeSpan.FromTicks(1);
        await using (var escritura = NuevoContexto())
        {
            var repositorio = new ReservaRepository(escritura);
            await repositorio.GuardarAsync(NuevaReserva(admin.Id, fecha, inicioLargo, finLargo));
            await repositorio.GuardarAsync(
                NuevaReserva(admin.Id, fecha.AddDays(1), inicioCorto, finCorto));
        }

        await using var lectura = NuevoContexto();
        var grupos = await new ReservaRepository(lectura)
            .AgruparPorEspacioAsync(fecha, fecha.AddDays(1), admin.Id);
        var grupo = Assert.Single(grupos);
        var ticks = (finLargo - inicioLargo).Ticks + (finCorto - inicioCorto).Ticks;
        var horas = ticks / (decimal)TimeSpan.TicksPerHour;
        Assert.Equal(2, grupo.CantidadReservas);
        Assert.Equal(horas, grupo.HorasTotales);
        Assert.Equal(horas / 2, grupo.DuracionPromedioHoras);
    }

    private static Reserva NuevaReserva(
        Guid usuarioId,
        DateTime fecha,
        TimeSpan horaInicio,
        TimeSpan horaFin) => new()
    {
        Id = Guid.NewGuid(),
        UsuarioId = usuarioId,
        Espacio = "SALON A",
        Fecha = fecha.Date,
        HoraInicio = horaInicio,
        HoraFin = horaFin,
        Estado = EstadoReserva.Confirmada,
        CreadaEn = DateTime.UtcNow
    };
}
