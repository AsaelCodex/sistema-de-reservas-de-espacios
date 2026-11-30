using System.Text.Json;
using SistemaDeReservas.Core.Audit;

namespace SistemaDeReservas.Business.Auditoria;

internal static class EventoAuditoria
{
    public static RegistroAuditoria Crear<TEntidad>(
        Guid actorId, Guid entidadId, string accion, DateTime fechaUtc, object anterior, object nuevo) =>
        new()
        {
            Id = Guid.NewGuid(),
            UsuarioId = actorId,
            Accion = accion,
            TipoEntidad = typeof(TEntidad).Name,
            EntidadId = entidadId,
            FechaUtc = fechaUtc,
            ValorAnterior = JsonSerializer.Serialize(anterior),
            ValorNuevo = JsonSerializer.Serialize(nuevo)
        };
}
