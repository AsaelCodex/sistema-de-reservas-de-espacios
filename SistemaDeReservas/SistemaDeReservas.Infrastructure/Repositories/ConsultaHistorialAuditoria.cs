using Microsoft.EntityFrameworkCore;
using SistemaDeReservas.Core.Audit;
using SistemaDeReservas.Infrastructure.Data;

namespace SistemaDeReservas.Infrastructure.Repositories;

public sealed class ConsultaHistorialAuditoria(AppDbContext contexto) : IConsultaHistorialAuditoria
{
    public async Task<IReadOnlyList<RegistroAuditoria>> ConsultarAsync(
        Guid? usuarioId, string? tipoEntidad, DateTime? desdeUtcInclusive, DateTime? hastaUtcExclusivo,
        CancellationToken cancellationToken = default)
    {
        var consulta = contexto.HistorialAuditoria.AsNoTracking();
        if (usuarioId is { } actor)
        {
            consulta = consulta.Where(registro => registro.UsuarioId == actor);
        }

        if (tipoEntidad is not null)
        {
            consulta = consulta.Where(registro => registro.TipoEntidad == tipoEntidad);
        }

        if (desdeUtcInclusive is { } desde)
        {
            consulta = consulta.Where(registro => registro.FechaUtc >= desde);
        }

        if (hastaUtcExclusivo is { } hasta)
        {
            consulta = consulta.Where(registro => registro.FechaUtc < hasta);
        }

        return await consulta.OrderByDescending(registro => registro.FechaUtc)
            .ThenBy(registro => registro.Id)
            .ToListAsync(cancellationToken);
    }
}
