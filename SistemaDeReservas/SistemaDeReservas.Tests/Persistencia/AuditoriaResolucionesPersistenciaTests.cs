using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SistemaDeReservas.Business.GestionPermisos;
using SistemaDeReservas.Business.Notificaciones;
using SistemaDeReservas.Core.Notifications;
using SistemaDeReservas.Core.Permissions;
using SistemaDeReservas.Core.Users;
using SistemaDeReservas.Infrastructure.Data;
using SistemaDeReservas.Infrastructure.Repositories;

namespace SistemaDeReservas.Tests.Persistencia;

[Collection(ColeccionPersistencia.NombreColeccionPersistencia)]
[Trait("Categoria", "Persistencia")]
[Trait("Requerimiento", "RF-AUD-01")]
[Trait("Requerimiento", "RF-AUD-02")]
public sealed class AuditoriaResolucionesPersistenciaTests : BasePruebaPersistencia
{
    private const string Motivo = "No cumple los requisitos";

    [LocalDbFact]
    public async Task Aprobar_Pendiente_RegistraAplicadaConLaFechaDelPermiso()
    {
        var solicitante = await CrearUsuarioAsync();
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var solicitud = await CrearSolicitudAsync(solicitante.Id);

        var resultado = await AprobarAsync(solicitud.Id, administrador.Id);

        Assert.Equal(EstadoResolucionSolicitud.Aprobada, resultado.Estado);
        await VerificarResolucionAsync(solicitud.Id, administrador.Id, solicitante, aprobada: true);
    }

    [LocalDbFact]
    public async Task Rechazar_Pendiente_RegistraRechazadaConElMotivoPersistido()
    {
        var solicitante = await CrearUsuarioAsync();
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var solicitud = await CrearSolicitudAsync(solicitante.Id);

        var resultado = await RechazarAsync(solicitud.Id, administrador.Id, $"  {Motivo}  ");

        Assert.Equal(EstadoResolucionSolicitud.Rechazada, resultado.Estado);
        await VerificarResolucionAsync(solicitud.Id, administrador.Id, solicitante, aprobada: false);
    }

    [LocalDbFact]
    public async Task Resolver_InvalidaORepetida_NoAgregaHistorial()
    {
        var solicitante = await CrearUsuarioAsync();
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var solicitud = await CrearSolicitudAsync(solicitante.Id);

        Assert.Equal(EstadoResolucionSolicitud.MotivoAusente,
            (await RechazarAsync(solicitud.Id, administrador.Id, " ")).Estado);
        await using (var lectura = NuevoContexto())
        {
            Assert.Empty(await lectura.HistorialAuditoria.ToListAsync());
        }

        Assert.Equal(EstadoResolucionSolicitud.Aprobada,
            (await AprobarAsync(solicitud.Id, administrador.Id)).Estado);
        Assert.Equal(EstadoResolucionSolicitud.TransicionProhibida,
            (await AprobarAsync(solicitud.Id, administrador.Id)).Estado);
        Assert.Equal(EstadoResolucionSolicitud.TransicionProhibida,
            (await RechazarAsync(solicitud.Id, administrador.Id, Motivo)).Estado);

        await VerificarResolucionAsync(solicitud.Id, administrador.Id, solicitante, aprobada: true);
    }

    [LocalDbFact]
    public async Task Resolver_AprobacionYRechazoConcurrentes_SoloPersisteLaGanadora()
    {
        var solicitante = await CrearUsuarioAsync();
        var aprobador = await CrearUsuarioAsync(Rol.Administrador);
        var rechazador = await CrearUsuarioAsync(Rol.Administrador);
        var solicitud = await CrearSolicitudAsync(solicitante.Id);
        var barrera = new BarreraAntesDelBloqueo();
        await using var contextoAprobacion = NuevoContexto(barrera);
        await using var contextoRechazo = NuevoContexto(barrera);

        var resultados = await Task.WhenAll(
            Servicio(contextoAprobacion).AprobarAsync(solicitud.Id, aprobador.Id),
            Servicio(contextoRechazo).RechazarAsync(solicitud.Id, rechazador.Id, Motivo));

        Assert.Equal(2, barrera.Llegadas);
        var aprobada = resultados[0].Estado == EstadoResolucionSolicitud.Aprobada;
        Assert.Equal(
            aprobada ? EstadoResolucionSolicitud.TransicionProhibida : EstadoResolucionSolicitud.Rechazada,
            resultados[1].Estado);
        Assert.Equal(
            aprobada ? EstadoResolucionSolicitud.Aprobada : EstadoResolucionSolicitud.TransicionProhibida,
            resultados[0].Estado);
        Assert.Null(resultados[aprobada ? 1 : 0].Solicitud);
        await VerificarResolucionAsync(
            solicitud.Id, aprobada ? aprobador.Id : rechazador.Id, solicitante, aprobada);
    }

    [LocalDbFact]
    public async Task Aprobar_FallaEscrituraDelHistorial_RevierteEscriturasPrevias()
    {
        var solicitante = await CrearUsuarioAsync();
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var solicitud = await CrearSolicitudAsync(solicitante.Id);
        var interceptor = new FalloEnEscrituraInterceptor("INSERT INTO [HistorialAuditoria]");
        var opciones = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(CadenaConexion, sql => sql.MaxBatchSize(1))
            .AddInterceptors(interceptor)
            .Options;

        await using (var escritura = new AppDbContext(opciones))
        {
            var error = await Assert.ThrowsAsync<DbUpdateException>(() =>
                Servicio(escritura).AprobarAsync(solicitud.Id, administrador.Id));
            Assert.Equal(FalloEnEscrituraInterceptor.MensajeFallo, error.InnerException?.Message);
        }

        Assert.Equal(1, interceptor.FallosInducidos);
        var fallido = Assert.IsType<ComandoRegistrado>(interceptor.ComandoFallido);
        Assert.True(fallido.EnTransaccion);
        foreach (var escritura in new[]
        {
            "UPDATE [SolicitudesPermiso]",
            "INSERT INTO [PermisosOtorgados]",
            "INSERT INTO [Notificaciones]",
            "INSERT INTO [CorreosEnCola]"
        })
        {
            Assert.Contains(interceptor.Ejecutados, comando =>
                comando.EnTransaccion && comando.Orden < fallido.Orden &&
                comando.Texto.Contains(escritura, StringComparison.Ordinal));
        }

        await using var lectura = NuevoContexto();
        var persistida = await lectura.SolicitudesPermiso.SingleAsync();
        Assert.Equal(EstadoSolicitudPermiso.Pendiente, persistida.Estado);
        Assert.Null(persistida.AprobadorId);
        Assert.Null(persistida.ResueltaEn);
        Assert.Null(persistida.MotivoRechazo);
        Assert.Empty(await lectura.PermisosOtorgados.ToListAsync());
        Assert.Empty(await lectura.Notificaciones.ToListAsync());
        Assert.Empty(await lectura.CorreosEnCola.ToListAsync());
        Assert.Empty(await lectura.HistorialAuditoria.ToListAsync());
    }

    private async Task VerificarResolucionAsync(
        Guid solicitudId, Guid actorId, Usuario solicitante, bool aprobada)
    {
        await using var lectura = NuevoContexto();
        var solicitud = await lectura.SolicitudesPermiso.SingleAsync();
        var registro = await lectura.HistorialAuditoria.SingleAsync();
        var estadoFinal = aprobada ? EstadoSolicitudPermiso.Aplicada : EstadoSolicitudPermiso.Rechazada;
        var motivo = aprobada ? null : Motivo;

        Assert.Equal(solicitudId, solicitud.Id);
        Assert.Equal(estadoFinal, solicitud.Estado);
        Assert.Equal(actorId, solicitud.AprobadorId);
        Assert.Equal(motivo, solicitud.MotivoRechazo);
        Assert.NotEqual(Guid.Empty, registro.Id);
        Assert.Equal(actorId, registro.UsuarioId);
        Assert.Equal(aprobada ? "AprobarSolicitud" : "RechazarSolicitud", registro.Accion);
        Assert.Equal(nameof(SolicitudPermiso), registro.TipoEntidad);
        Assert.Equal(solicitudId, registro.EntidadId);
        Assert.Equal(solicitud.ResueltaEn, registro.FechaUtc);
        Assert.Equal(DateTimeKind.Utc, registro.FechaUtc.Kind);
        VerificarValor(registro.ValorAnterior, EstadoSolicitudPermiso.Pendiente, null, null);
        VerificarValor(registro.ValorNuevo, estadoFinal, actorId, motivo);

        var permisos = await lectura.PermisosOtorgados.ToListAsync();
        if (aprobada)
        {
            var permiso = Assert.Single(permisos);
            Assert.Equal(registro.FechaUtc, permiso.OtorgadoEn);
            Assert.Equal(solicitudId, permiso.SolicitudPermisoId);
            Assert.Equal(solicitante.Id, permiso.UsuarioId);
            Assert.Equal(solicitud.Permiso, permiso.Permiso);
        }
        else
        {
            Assert.Empty(permisos);
        }

        var notificacion = await lectura.Notificaciones.SingleAsync();
        Assert.Equal(solicitante.Id, notificacion.DestinatarioId);
        Assert.Equal(aprobada ? TipoNotificacion.SolicitudPermisoAprobada :
            TipoNotificacion.SolicitudPermisoRechazada, notificacion.Tipo);
        var correo = await lectura.CorreosEnCola.SingleAsync();
        Assert.Equal(solicitante.Correo, correo.Destinatario);
        Assert.Contains(aprobada ? "aprobada" : Motivo, correo.Cuerpo, StringComparison.OrdinalIgnoreCase);
    }

    private static void VerificarValor(
        string json, EstadoSolicitudPermiso estado, Guid? actor, string? motivo)
    {
        using var documento = JsonDocument.Parse(json);
        var valor = documento.RootElement;
        Assert.Equal(3, valor.EnumerateObject().Count());
        Assert.Equal(estado.ToString(), valor.GetProperty("Estado").GetString());
        Assert.Equal(actor?.ToString(), valor.GetProperty("AprobadorId").GetString());
        Assert.Equal(motivo, valor.GetProperty("MotivoRechazo").GetString());
    }

    private static ResolucionSolicitudService Servicio(AppDbContext contexto) =>
        new(new SolicitudPermisoRepository(contexto),
            new NotificacionesEventoService(new UsuarioRepository(contexto)));

    private sealed class BarreraAntesDelBloqueo : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _ambasLlegaron =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _llegadas;

        public int Llegadas => _llegadas;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            // Llegar al bloqueo implica que el servicio ya leyó y validó Pendiente.
            if (command.CommandText.Contains("WITH (UPDLOCK)", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref _llegadas) == 2)
                {
                    _ambasLlegaron.SetResult();
                }

                await _ambasLlegaron.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }

            return result;
        }
    }
}
