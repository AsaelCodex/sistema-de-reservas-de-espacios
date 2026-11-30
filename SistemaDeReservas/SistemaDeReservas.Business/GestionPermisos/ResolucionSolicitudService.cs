using System.Text.Json;
using SistemaDeReservas.Business.Notificaciones;
using SistemaDeReservas.Core.Audit;
using SistemaDeReservas.Core.Permissions;

namespace SistemaDeReservas.Business.GestionPermisos;

public class ResolucionSolicitudService
{
    private readonly ISolicitudPermisoRepository _solicitudes;
    private readonly NotificacionesEventoService _notificacionesEvento;

    public ResolucionSolicitudService(
        ISolicitudPermisoRepository solicitudes,
        NotificacionesEventoService notificacionesEvento)
    {
        _solicitudes = solicitudes;
        _notificacionesEvento = notificacionesEvento;
    }

    public async Task<ResultadoResolucionSolicitud> AprobarAsync(
        Guid solicitudId,
        Guid aprobadorId,
        CancellationToken cancellationToken = default)
    {
        var solicitud = await _solicitudes.ObtenerPorIdAsync(solicitudId, cancellationToken);
        if (solicitud is null)
        {
            return ResultadoResolucionSolicitud.SolicitudNoEncontrada();
        }

        // RF-GP-07: nadie resuelve su propia solicitud, ni aprobando…
        if (solicitud.SolicitanteId == aprobadorId)
        {
            return ResultadoResolucionSolicitud.ResolucionPropia();
        }

        // RF-GP-06: la tabla centralizada decide antes de tocar el estado.
        // Una solicitud Rechazada no avanza y una Aplicada no se aprueba otra vez.
        if (!TransicionesSolicitudPermiso.EsValida(
                solicitud.Estado, EstadoSolicitudPermiso.Aprobada) ||
            !TransicionesSolicitudPermiso.EsValida(
                EstadoSolicitudPermiso.Aprobada, EstadoSolicitudPermiso.Aplicada))
        {
            return ResultadoResolucionSolicitud.TransicionProhibida(
                solicitud.Estado, EstadoSolicitudPermiso.Aprobada);
        }

        // Aprobada se atraviesa dentro de esta misma operación (D-GP-06):
        // se registra quién aprobó y cuándo, y el sistema la aplica de inmediato.
        // RD-11: la solicitud y su permiso otorgado registran la misma hora.
        var valorAnterior = CapturarValor(solicitud);
        var resueltaEn = DateTime.UtcNow;
        solicitud.Estado = EstadoSolicitudPermiso.Aprobada;
        solicitud.AprobadorId = aprobadorId;
        solicitud.ResueltaEn = resueltaEn;
        solicitud.Estado = EstadoSolicitudPermiso.Aplicada;

        // RF-GP-05: aprobar otorga el permiso solicitado. Solicitud, permiso y
        // entrega se persisten en una sola operación atómica: si cualquiera no
        // puede almacenarse, la solicitud tampoco cambia de estado (D-NOT-09).
        var entregas = await _notificacionesEvento.ParaSolicitudAprobadaAsync(
            solicitud, cancellationToken);
        var conflicto = await _solicitudes.GuardarResolucionConNotificacionesAsync(
            solicitud,
            new PermisoOtorgado
            {
                Id = Guid.NewGuid(),
                UsuarioId = solicitud.SolicitanteId,
                Permiso = solicitud.Permiso,
                SolicitudPermisoId = solicitud.Id,
                OtorgadoEn = resueltaEn
            },
            CrearHistorial(solicitud, "AprobarSolicitud", aprobadorId, resueltaEn, valorAnterior),
            entregas,
            cancellationToken);

        return conflicto is { } estado
            ? ResultadoResolucionSolicitud.TransicionProhibida(estado, EstadoSolicitudPermiso.Aprobada)
            : ResultadoResolucionSolicitud.Aprobada(solicitud);
    }

    /// <summary>
    /// RF-GP-04: un administrador rechaza una solicitud pendiente indicando el
    /// motivo; sin motivo escrito el rechazo no se completa.
    /// </summary>
    public async Task<ResultadoResolucionSolicitud> RechazarAsync(
        Guid solicitudId,
        Guid rechazadorId,
        string? motivo,
        CancellationToken cancellationToken = default)
    {
        // RD-07: el motivo es entrada externa y se valida antes de usarse.
        if (string.IsNullOrWhiteSpace(motivo))
        {
            return ResultadoResolucionSolicitud.MotivoAusente();
        }

        var solicitud = await _solicitudes.ObtenerPorIdAsync(solicitudId, cancellationToken);
        if (solicitud is null)
        {
            return ResultadoResolucionSolicitud.SolicitudNoEncontrada();
        }

        // RF-GP-07: …ni rechazando su propia solicitud.
        if (solicitud.SolicitanteId == rechazadorId)
        {
            return ResultadoResolucionSolicitud.ResolucionPropia();
        }

        // RF-GP-06: la tabla centralizada decide antes de tocar el estado:
        // solo Pendiente → Rechazada está permitido.
        if (!TransicionesSolicitudPermiso.EsValida(
                solicitud.Estado, EstadoSolicitudPermiso.Rechazada))
        {
            return ResultadoResolucionSolicitud.TransicionProhibida(
                solicitud.Estado, EstadoSolicitudPermiso.Rechazada);
        }

        // RD-11: una sola hora por operación. AprobadorId es el resolutor del
        // esquema oficial: aquí registra al administrador que rechaza, junto a
        // la fecha de resolución y el motivo. Un rechazo no crea PermisoOtorgado.
        var valorAnterior = CapturarValor(solicitud);
        solicitud.Estado = EstadoSolicitudPermiso.Rechazada;
        solicitud.AprobadorId = rechazadorId;
        var resueltaEn = DateTime.UtcNow;
        solicitud.ResueltaEn = resueltaEn;
        solicitud.MotivoRechazo = motivo.Trim();

        // RF-NOT-02 y D-NOT-09: el rechazo y su entrega se guardan juntos; el
        // motivo que se notifica es exactamente el valor persistido.
        var entregas = await _notificacionesEvento.ParaSolicitudRechazadaAsync(
            solicitud, cancellationToken);
        var conflicto = await _solicitudes.GuardarResolucionConNotificacionesAsync(
            solicitud,
            null,
            CrearHistorial(solicitud, "RechazarSolicitud", rechazadorId, resueltaEn, valorAnterior),
            entregas,
            cancellationToken);

        return conflicto is { } estado
            ? ResultadoResolucionSolicitud.TransicionProhibida(estado, EstadoSolicitudPermiso.Rechazada)
            : ResultadoResolucionSolicitud.Rechazada(solicitud);
    }

    private static RegistroAuditoria CrearHistorial(
        SolicitudPermiso solicitud,
        string accion,
        Guid actorId,
        DateTime fechaUtc,
        string valorAnterior) =>
        new()
        {
            Id = Guid.NewGuid(),
            UsuarioId = actorId,
            Accion = accion,
            TipoEntidad = nameof(SolicitudPermiso),
            EntidadId = solicitud.Id,
            FechaUtc = fechaUtc,
            ValorAnterior = valorAnterior,
            ValorNuevo = CapturarValor(solicitud)
        };

    // RF-AUD-01: solo se serializan los campos explícitos de la resolución.
    private static string CapturarValor(SolicitudPermiso solicitud) =>
        JsonSerializer.Serialize(new
        {
            Estado = solicitud.Estado.ToString(),
            solicitud.AprobadorId,
            solicitud.MotivoRechazo
        });
}
