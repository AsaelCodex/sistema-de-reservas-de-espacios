using System.Globalization;
using SistemaDeReservas.Core.Notifications;
using SistemaDeReservas.Core.Reservations;

namespace SistemaDeReservas.Business.Notificaciones;

public partial class NotificacionesEventoService
{
    /// <summary>
    /// RF-NOT-03 y D-NOT-06: la confirmación válida de una reserva notifica al
    /// propietario con el espacio, la fecha y el horario persistidos.
    /// </summary>
    public async Task<IReadOnlyList<EntregaNotificacion>> ParaReservaConfirmadaAsync(
        Reserva reserva,
        DateTime confirmadaEn,
        CancellationToken cancellationToken = default)
    {
        var propietario = await _usuarios.ObtenerPorIdAsync(
            reserva.UsuarioId, cancellationToken);
        var inicio = reserva.HoraInicio.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        var fin = reserva.HoraFin.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        var mensaje =
            $"Tu reserva del espacio {reserva.Espacio} para el " +
            $"{reserva.Fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} " +
            $"de {inicio} a {fin} fue confirmada.";

        return new[]
        {
            CrearEntrega(
                propietario,
                reserva.UsuarioId,
                TipoNotificacion.ReservaConfirmada,
                mensaje,
                "Reserva confirmada",
                mensaje,
                confirmadaEn)
        };
    }
}
