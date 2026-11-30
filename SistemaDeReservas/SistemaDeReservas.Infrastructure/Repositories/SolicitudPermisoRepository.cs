using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SistemaDeReservas.Core.Audit;
using SistemaDeReservas.Core.Notifications;
using SistemaDeReservas.Core.Permissions;
using SistemaDeReservas.Core.Reports;
using SistemaDeReservas.Infrastructure.Data;

namespace SistemaDeReservas.Infrastructure.Repositories;

public class SolicitudPermisoRepository : ISolicitudPermisoRepository
{
    private const string IndiceSolicitudPendiente = "IX_SolicitudesPermiso_SolicitanteId_Permiso";

    private readonly AppDbContext _context;

    public SolicitudPermisoRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task AgregarAsync(
        SolicitudPermiso solicitud,
        CancellationToken cancellationToken = default)
    {
        _context.SolicitudesPermiso.Add(solicitud);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public Task<bool> ExistePendienteAsync(
        Guid solicitanteId,
        Permiso permiso,
        CancellationToken cancellationToken = default)
    {
        return _context.SolicitudesPermiso.AnyAsync(s =>
            s.SolicitanteId == solicitanteId &&
            s.Permiso == permiso &&
            s.Estado == EstadoSolicitudPermiso.Pendiente,
            cancellationToken);
    }

    public async Task<IReadOnlyList<SolicitudPermiso>> ObtenerPendientesAsync(
        CancellationToken cancellationToken = default)
    {
        return await _context.SolicitudesPermiso
            .Where(s => s.Estado == EstadoSolicitudPermiso.Pendiente)
            .OrderBy(s => s.CreadaEn)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SolicitudPermiso>> ObtenerPorSolicitanteAsync(
        Guid solicitanteId,
        CancellationToken cancellationToken = default)
    {
        return await _context.SolicitudesPermiso
            .Where(s => s.SolicitanteId == solicitanteId)
            .OrderByDescending(s => s.CreadaEn)
            .ToListAsync(cancellationToken);
    }

    public Task<SolicitudPermiso?> ObtenerPorIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        return _context.SolicitudesPermiso
            .FirstOrDefaultAsync(solicitud => solicitud.Id == id, cancellationToken);
    }

    public async Task ActualizarAsync(
        SolicitudPermiso solicitud,
        CancellationToken cancellationToken = default)
    {
        _context.SolicitudesPermiso.Update(solicitud);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task GuardarResolucionAsync(
        SolicitudPermiso solicitud,
        PermisoOtorgado permiso,
        CancellationToken cancellationToken = default)
    {
        _context.SolicitudesPermiso.Update(solicitud);
        _context.PermisosOtorgados.Add(permiso);
        // Un solo SaveChanges: EF ejecuta todo en una transacción, así que la
        // solicitud y el permiso se persisten juntos o no persiste ninguno.
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task AgregarConNotificacionesAsync(
        SolicitudPermiso solicitud,
        IReadOnlyList<EntregaNotificacion> entregas,
        CancellationToken cancellationToken = default)
    {
        _context.SolicitudesPermiso.Add(solicitud);
        AgregarEntregas(entregas);

        // Un solo SaveChanges: la solicitud, sus notificaciones y sus correos
        // forman una unidad atómica (D-NOT-09).
        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException excepcion)
        {
            // EF revierte la escritura, pero conserva entidades Added tras el fallo.
            _context.Entry(solicitud).State = EntityState.Detached;
            foreach (var entrega in entregas)
            {
                _context.Entry(entrega.Notificacion).State = EntityState.Detached;
                if (entrega.Correo is not null)
                {
                    _context.Entry(entrega.Correo).State = EntityState.Detached;
                }
            }

            // SQL Server informa el índice en el texto del error 2601.
            if (excepcion.InnerException is SqlException sql &&
                sql.Errors.Cast<SqlError>().Any(error =>
                    error.Number == 2601 &&
                    error.Message.Contains("'dbo.SolicitudesPermiso'", StringComparison.Ordinal) &&
                    error.Message.Contains($"'{IndiceSolicitudPendiente}'", StringComparison.Ordinal)))
            {
                throw new SolicitudPendienteExistenteException();
            }

            throw;
        }
    }

    public async Task<EstadoSolicitudPermiso?> GuardarResolucionConNotificacionesAsync(
        SolicitudPermiso solicitud,
        PermisoOtorgado? permiso,
        RegistroAuditoria historial,
        IReadOnlyList<EntregaNotificacion> entregas,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaccion = await _context.Database.BeginTransactionAsync(cancellationToken);

            // UPDLOCK conserva el bloqueo hasta el fin de la transacción. Una
            // resolución que leyó Pendiente antes debe volver a comprobarlo aquí.
            var estado = await _context.Database.SqlQuery<int>(
                    $"SELECT [Estado] AS [Value] FROM [SolicitudesPermiso] WITH (UPDLOCK) WHERE [Id] = {solicitud.Id}")
                .SingleAsync(cancellationToken);

            if ((EstadoSolicitudPermiso)estado != EstadoSolicitudPermiso.Pendiente)
            {
                _context.Entry(solicitud).State = EntityState.Detached;
                return (EstadoSolicitudPermiso)estado;
            }

            _context.SolicitudesPermiso.Update(solicitud);
            if (permiso is not null)
            {
                _context.PermisosOtorgados.Add(permiso);
            }

            AgregarEntregas(entregas);
            await _context.SaveChangesAsync(cancellationToken);

            // RF-AUD-02: el historial y los efectos previos comparten el commit.
            _context.HistorialAuditoria.Add(historial);
            await _context.SaveChangesAsync(cancellationToken);
            await transaccion.CommitAsync(cancellationToken);
            return null;
        }
        catch
        {
            _context.Entry(solicitud).State = EntityState.Detached;
            _context.Entry(historial).State = EntityState.Detached;
            if (permiso is not null)
            {
                _context.Entry(permiso).State = EntityState.Detached;
            }

            foreach (var entrega in entregas)
            {
                _context.Entry(entrega.Notificacion).State = EntityState.Detached;
                if (entrega.Correo is not null)
                {
                    _context.Entry(entrega.Correo).State = EntityState.Detached;
                }
            }

            throw;
        }
    }

    /// <summary>
    /// RF-REP-01, RF-REP-03, RF-REP-04 y RF-REP-05: filtra por rango de
    /// instantes UTC <c>CreadaEn</c> y por <c>SolicitanteId</c> (cuando el
    /// actor es Estándar) antes de ejecutar <c>GROUP BY Estado</c> y
    /// <c>COUNT(*)</c> en SQL Server. No carga las solicitudes en memoria.
    /// </summary>
    public async Task<IReadOnlyList<GrupoSolicitudesPorEstado>> AgruparPorEstadoAsync(
        DateTime desdeUtcInclusive,
        DateTime? hastaUtcExclusivo,
        Guid? solicitanteId,
        CancellationToken cancellationToken = default)
    {
        var consulta = _context.SolicitudesPermiso
            .AsNoTracking()
            .Where(s => s.CreadaEn >= desdeUtcInclusive);

        if (hastaUtcExclusivo is not null)
        {
            var limiteSuperior = hastaUtcExclusivo.Value;
            consulta = consulta.Where(s => s.CreadaEn < limiteSuperior);
        }

        if (solicitanteId is not null)
        {
            var propietarioId = solicitanteId.Value;
            consulta = consulta.Where(s => s.SolicitanteId == propietarioId);
        }

        var filas = await consulta
            .GroupBy(s => s.Estado)
            .Select(grupo => new
            {
                Estado = grupo.Key,
                Cantidad = grupo.Count()
            })
            .OrderBy(fila => fila.Estado)
            .ToListAsync(cancellationToken);

        return filas
            .Select(fila => new GrupoSolicitudesPorEstado(fila.Estado, fila.Cantidad))
            .ToList();
    }

    private void AgregarEntregas(IReadOnlyList<EntregaNotificacion> entregas)
    {
        foreach (var entrega in entregas)
        {
            _context.Notificaciones.Add(entrega.Notificacion);
            if (entrega.Correo is not null)
            {
                _context.CorreosEnCola.Add(entrega.Correo);
            }
        }
    }
}
