using SistemaDeReservas.Business.Reportes;
using SistemaDeReservas.Core.Audit;
using SistemaDeReservas.Core.Documents;
using SistemaDeReservas.Core.Permissions;
using SistemaDeReservas.Core.Users;

namespace SistemaDeReservas.Business.Auditoria;

public sealed class ConsultaHistorialAuditoriaService(IConsultaHistorialAuditoria historial)
{
    private static readonly string[] TiposEntidad =
        [nameof(Documento), nameof(SolicitudPermiso), nameof(Usuario)];

    public async Task<(IReadOnlyList<RegistroAuditoria> Registros, string? Error)> ConsultarAsync(
        string? usuarioId, string? entidad, string? desde, string? hasta,
        CancellationToken cancellationToken = default)
    {
        Guid? actor = null;
        if (usuarioId is not null)
        {
            if (!Guid.TryParseExact(usuarioId, "D", out var id) || id == Guid.Empty)
            {
                return ([], "El parámetro usuarioId debe ser un GUID válido y distinto de cero.");
            }

            actor = id;
        }

        var tipo = TiposEntidad.FirstOrDefault(t => string.Equals(t, entidad, StringComparison.OrdinalIgnoreCase));
        if (entidad is not null && tipo is null)
        {
            return ([], "El parámetro entidad debe ser Documento, SolicitudPermiso o Usuario.");
        }

        if (!RangoFechasReporte.IntentarCrear(desde ?? "0001-01-01", hasta ?? "9999-12-31",
                out var rango, out var error))
        {
            return ([], error);
        }

        var (inicio, fin) = rango!.ObtenerLimitesInstantesUtc();
        var registros = await historial.ConsultarAsync(actor, tipo, desde is null ? null : inicio, fin, cancellationToken);
        return (registros, null);
    }
}
