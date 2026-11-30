using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SistemaDeReservas.Business.GestionPermisos;
using SistemaDeReservas.Business.Notificaciones;
using SistemaDeReservas.Core.Permissions;
using SistemaDeReservas.Core.Users;
using SistemaDeReservas.Infrastructure.Data;
using SistemaDeReservas.Infrastructure.Repositories;

namespace SistemaDeReservas.Tests.Persistencia;

/// <summary>
/// A3-H03 (RF-GP-01 y RF-NOT-01): dos creaciones simultáneas de la misma
/// solicitud pendiente deben resolverse como un conflicto controlado (una
/// crea, la otra recibe <c>SolicitudPendienteExistente</c>) y no como una
/// excepción de clave duplicada. La prueba fuerza que ambas consultas
/// <c>ExistePendiente</c> terminen antes de que cualquiera inserte, de modo
/// que la carrera es real y no depende del planificador.
/// </summary>
[Collection(ColeccionPersistencia.NombreColeccionPersistencia)]
public class A3H03SolicitudDuplicadaConcurrentePersistenciaTests : BasePruebaPersistencia
{
    [LocalDbFact]
    [Trait("Categoria", "Persistencia")]
    [Trait("Requerimiento", "RF-GP-01")]
    [Trait("Requerimiento", "RF-NOT-01")]
    public async Task A3H03_CreacionConcurrenteDuplicada_NoDebeLanzarExcepcion()
    {
        // Arrange: una solicitante Estándar y un Administrador activo para que
        // la creación exitosa también genere la entrega de notificación.
        var ana = await CrearUsuarioAsync(Rol.Estandar);
        var admin = await CrearUsuarioAsync(Rol.Administrador);
        Assert.True(admin.RecibirCorreosNotificacion);
        var coordinador = new CoordinadorLecturas();

        var primera = CrearSolicitudConContextoAsync(ana.Id, coordinador);
        var segunda = CrearSolicitudConContextoAsync(ana.Id, coordinador);
        var ambas = Task.WhenAll(primera, segunda);
        var error = await Record.ExceptionAsync(async () => { await ambas; });

        if (error is not null &&
            error is not DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } })
        {
            // Un timeout u otro error ajeno al índice invalida la reproducción.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
        }

        Assert.Equal(2, coordinador.LecturasSinPendiente);
        await using var verificacion = NuevoContexto();
        var solicitud = Assert.Single(await verificacion.SolicitudesPermiso.ToListAsync());
        Assert.Equal(ana.Id, solicitud.SolicitanteId);
        Assert.Equal(EstadoSolicitudPermiso.Pendiente, solicitud.Estado);
        var notificacion = Assert.Single(await verificacion.Notificaciones.ToListAsync());
        Assert.Equal(admin.Id, notificacion.DestinatarioId);
        var correo = Assert.Single(await verificacion.CorreosEnCola.ToListAsync());
        Assert.Equal(admin.Correo, correo.Destinatario);

        if (error is DbUpdateException { InnerException: SqlException sql })
        {
            var creaciones = new[] { primera, segunda }
                .Count(tarea => tarea.IsCompletedSuccessfully &&
                    tarea.Result.Estado == EstadoCreacionSolicitud.Creada);
            Assert.Equal(1, creaciones);
            Assert.Fail(
                $"Dos lecturas devolvieron false. Quedaron 1 solicitud pendiente, " +
                $"1 notificación y 1 correo. Se esperaba SolicitudPendienteExistente " +
                $"para la segunda operación, pero escapó DbUpdateException (SQL {sql.Number}).");
        }

        var resultados = await ambas;
        Assert.Single(resultados, resultado => resultado.Estado == EstadoCreacionSolicitud.Creada);
        Assert.Single(resultados, resultado =>
            resultado.Estado == EstadoCreacionSolicitud.SolicitudPendienteExistente);
    }

    [LocalDbFact]
    [Trait("Categoria", "Persistencia")]
    [Trait("Requerimiento", "RF-GP-01")]
    [Trait("Requerimiento", "RF-NOT-01")]
    public async Task A3H03_SolicitudesIndependientes_SeCreanYElDuplicadoSecuencialNoEntrega()
    {
        var ana = await CrearUsuarioAsync(Rol.Estandar);
        var bruno = await CrearUsuarioAsync(Rol.Estandar);
        await CrearUsuarioAsync(Rol.Administrador);
        var coordinador = new CoordinadorLecturas();

        var resultados = await Task.WhenAll(
            CrearSolicitudConContextoAsync(ana.Id, coordinador),
            CrearSolicitudConContextoAsync(bruno.Id, coordinador));
        Assert.Equal(2, coordinador.LecturasSinPendiente);
        Assert.All(resultados, resultado => Assert.Equal(EstadoCreacionSolicitud.Creada, resultado.Estado));

        var duplicada = await SolicitarPermisoAsync(ana.Id);
        Assert.Equal(EstadoCreacionSolicitud.SolicitudPendienteExistente, duplicada.Estado);

        await using var verificacion = NuevoContexto();
        Assert.Equal(2, await verificacion.SolicitudesPermiso.CountAsync());
        Assert.Equal(2, await verificacion.Notificaciones.CountAsync());
        Assert.Equal(2, await verificacion.CorreosEnCola.CountAsync());
    }

    [LocalDbFact]
    [Trait("Categoria", "Persistencia")]
    [Trait("Requerimiento", "RD-09")]
    public async Task A3H03_ClavePrimariaDuplicada_ConservaElErrorDePersistencia()
    {
        var ana = await CrearUsuarioAsync(Rol.Estandar);
        var bruno = await CrearUsuarioAsync(Rol.Estandar);
        var existente = await CrearSolicitudAsync(ana.Id);
        var colision = new SolicitudPermiso
        {
            Id = existente.Id,
            SolicitanteId = bruno.Id,
            Permiso = existente.Permiso,
            Estado = EstadoSolicitudPermiso.Pendiente,
            CreadaEn = DateTime.UtcNow
        };

        await using var contexto = NuevoContexto();
        var repositorio = new SolicitudPermisoRepository(contexto);
        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => repositorio.AgregarConNotificacionesAsync(colision, []));
        Assert.Equal(2627, Assert.IsType<SqlException>(error.InnerException).Number);
        Assert.False(contexto.ChangeTracker.HasChanges());
        Assert.Equal(ana.Id, (await contexto.SolicitudesPermiso.SingleAsync()).SolicitanteId);
    }

    private async Task<ResultadoCreacionSolicitud> CrearSolicitudConContextoAsync(
        Guid usuarioId,
        CoordinadorLecturas coordinador)
    {
        await using var contexto = NuevoContexto();
        var servicio = new CrearSolicitudPermisoService(
            new RepositorioConLecturaCoordinada(contexto, coordinador),
            new PermisoOtorgadoRepository(contexto),
            new NotificacionesEventoService(new UsuarioRepository(contexto)));
        var resultado = await servicio.CrearAsync(usuarioId, "CrearReserva");
        if (resultado.Estado == EstadoCreacionSolicitud.SolicitudPendienteExistente)
        {
            Assert.False(contexto.ChangeTracker.HasChanges());
            Assert.Equal(0, await contexto.SaveChangesAsync());
        }

        return resultado;
    }

    private sealed class RepositorioConLecturaCoordinada(
        AppDbContext contexto,
        CoordinadorLecturas coordinador)
        : SolicitudPermisoRepository(contexto), ISolicitudPermisoRepository
    {
        async Task<bool> ISolicitudPermisoRepository.ExistePendienteAsync(
            Guid solicitanteId,
            Permiso permiso,
            CancellationToken cancellationToken)
        {
            var existe = await base.ExistePendienteAsync(solicitanteId, permiso, cancellationToken);
            Assert.False(existe, "La comprobación SQL debía leer una base sin solicitudes pendientes.");
            await coordinador.EsperarAmbasLecturasAsync(cancellationToken);
            return existe;
        }
    }

    private sealed class CoordinadorLecturas
    {
        private readonly TaskCompletionSource _ambasLeidas =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _lecturasSinPendiente;

        public int LecturasSinPendiente => Volatile.Read(ref _lecturasSinPendiente);

        public Task EsperarAmbasLecturasAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _lecturasSinPendiente) == 2)
            {
                _ambasLeidas.SetResult();
            }

            return _ambasLeidas.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }
    }
}
