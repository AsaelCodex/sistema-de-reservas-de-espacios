using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SistemaDeReservas.Core.Notifications;
using SistemaDeReservas.Core.Reports;
using SistemaDeReservas.Core.Reservations;
using SistemaDeReservas.Infrastructure.Data;

namespace SistemaDeReservas.Infrastructure.Repositories;

public class ReservaRepository : IReservaRepository
{
    private const int TiempoEsperaBloqueoPredeterminadoMs = 15000;
    private readonly AppDbContext _context;
    private readonly int _tiempoEsperaBloqueoMs;

    public ReservaRepository(AppDbContext context, int tiempoEsperaBloqueoMs = TiempoEsperaBloqueoPredeterminadoMs)
    {
        if (tiempoEsperaBloqueoMs <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(tiempoEsperaBloqueoMs),
                "El tiempo de espera del bloqueo debe ser positivo.");
        }

        _context = context;
        _tiempoEsperaBloqueoMs = tiempoEsperaBloqueoMs;
    }

    public async Task GuardarAsync(Reserva reserva, CancellationToken cancellationToken = default)
    {
        await InsertarAsync(reserva, comprobarDisponibilidad: false, cancellationToken);
    }

    /// <summary>
    /// RF-NEG-02 y RD-04: la comprobación de solapamiento y la inserción se
    /// ejecutan dentro de la misma transacción y bajo un bloqueo de aplicación
    /// de SQL Server (<c>sp_getapplock</c>) por fecha. Dos creaciones
    /// concurrentes incompatibles se serializan: la segunda ve la fila de la
    /// primera y se rechaza, en lugar de guardar un duplicado. Un fallo al
    /// adquirir el bloqueo no se confunde con un conflicto de horario.
    /// </summary>
    public Task<ResultadoAgregarReserva> AgregarSiDisponibleAsync(
        Reserva reserva,
        CancellationToken cancellationToken = default) =>
        InsertarAsync(reserva, comprobarDisponibilidad: true, cancellationToken);

    private async Task<ResultadoAgregarReserva> InsertarAsync(
        Reserva reserva,
        bool comprobarDisponibilidad,
        CancellationToken cancellationToken)
    {
        await using var transaccion = await _context.Database.BeginTransactionAsync(cancellationToken);
        var espacioIdAnterior = reserva.EspacioId;
        Espacio? espacioNuevo = null;

        try
        {
            if (comprobarDisponibilidad)
            {
                var codigoBloqueo = await AdquirirBloqueoAsync(reserva, cancellationToken);
                if (codigoBloqueo < 0)
                {
                    await transaccion.RollbackAsync(cancellationToken);
                    return ResultadoAgregarReserva.BloqueoNoAdquirido;
                }

                if (await ExisteSolapamientoAsync(reserva, cancellationToken))
                {
                    await transaccion.RollbackAsync(cancellationToken);
                    return ResultadoAgregarReserva.Conflicto;
                }
            }

            // RF-NEG-01: se usa la misma expresión de SQL Server que en el backfill.
            var nombre = await _context.Database
                .SqlQuery<string>($"SELECT TRIM(UPPER({reserva.Espacio})) AS [Value]")
                .SingleAsync(cancellationToken);
            reserva.EspacioId = await BuscarEspacioIdAsync(nombre, cancellationToken);
            if (reserva.EspacioId == 0)
            {
                // Todas las altas toman el mismo bloqueo, incluso en fechas distintas.
                // El índice único aplica la equivalencia de nombres de SQL Server.
                await _context.TiposEspacio
                    .FromSql($"SELECT * FROM [TiposEspacio] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {TipoEspacio.SinEspecificarId}")
                    .AsNoTracking()
                    .SingleAsync(cancellationToken);

                reserva.EspacioId = await BuscarEspacioIdAsync(nombre, cancellationToken);
                if (reserva.EspacioId == 0)
                {
                    espacioNuevo = new Espacio
                    {
                        Nombre = nombre,
                        TipoEspacioId = TipoEspacio.SinEspecificarId,
                        UbicacionId = Ubicacion.SinEspecificarId
                    };
                    _context.Espacios.Add(espacioNuevo);
                    await _context.SaveChangesAsync(cancellationToken);
                    reserva.EspacioId = espacioNuevo.Id;
                }
            }

            _context.Reservas.Add(reserva);
            await _context.SaveChangesAsync(cancellationToken);
            await transaccion.CommitAsync(cancellationToken);
            return ResultadoAgregarReserva.Insertada;
        }
        catch
        {
            _context.Entry(reserva).State = EntityState.Detached;
            if (espacioNuevo is not null)
                _context.Entry(espacioNuevo).State = EntityState.Detached;
            reserva.EspacioCatalogo = null;
            reserva.EspacioId = espacioIdAnterior;
            try
            {
                await transaccion.RollbackAsync(CancellationToken.None);
            }
            catch
            {
                // La transacción ya pudo quedar cerrada; no ocultar el error original.
            }

            throw;
        }
    }

    private Task<int> BuscarEspacioIdAsync(string nombre, CancellationToken cancellationToken) =>
        _context.Espacios.Where(espacio => espacio.Nombre == nombre)
            .Select(espacio => espacio.Id)
            .SingleOrDefaultAsync(cancellationToken);

    private Task<bool> ExisteSolapamientoAsync(Reserva reserva, CancellationToken cancellationToken)
    {
        var fecha = reserva.Fecha.Date;
        var estadosBloqueantes = DisponibilidadReserva.EstadosBloqueantes;
        return _context.Reservas.AnyAsync(
            existente =>
                existente.Espacio.Trim().ToUpper() == reserva.Espacio &&
                existente.Fecha == fecha &&
                estadosBloqueantes.Contains(existente.Estado) &&
                reserva.HoraInicio < existente.HoraFin &&
                reserva.HoraFin > existente.HoraInicio,
            cancellationToken);
    }

    public Task<Reserva?> ObtenerPorIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return _context.Reservas
            .FirstOrDefaultAsync(reserva => reserva.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<Reserva>> ObtenerPorUsuarioAsync(
        Guid usuarioId,
        CancellationToken cancellationToken = default)
    {
        return await _context.Reservas
            .AsNoTracking()
            .Where(reserva => reserva.UsuarioId == usuarioId)
            .OrderBy(reserva => reserva.Fecha)
            .ThenBy(reserva => reserva.HoraInicio)
            .ThenBy(reserva => reserva.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Reserva>> ObtenerTodasAsync(
        CancellationToken cancellationToken = default)
    {
        return await _context.Reservas
            .AsNoTracking()
            .OrderBy(reserva => reserva.Fecha)
            .ThenBy(reserva => reserva.HoraInicio)
            .ThenBy(reserva => reserva.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task ActualizarAsync(Reserva reserva, CancellationToken cancellationToken = default)
    {
        _context.Reservas.Update(reserva);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task ActualizarConNotificacionesAsync(
        Reserva reserva,
        IReadOnlyList<EntregaNotificacion> entregas,
        CancellationToken cancellationToken = default)
    {
        _context.Reservas.Update(reserva);

        foreach (var entrega in entregas)
        {
            _context.Notificaciones.Add(entrega.Notificacion);
            if (entrega.Correo is not null)
            {
                _context.CorreosEnCola.Add(entrega.Correo);
            }
        }

        // Un solo SaveChanges: el estado de la reserva y la entrega se
        // confirman juntos o se revierten juntos (D-NOT-09).
        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// RF-REP-02, RF-REP-03, RF-REP-04, RF-REP-05 y RF-NEG-08: filtra en SQL
    /// por fecha de calendario (<c>Fecha &gt;= desde</c> y <c>Fecha &lt;= hasta</c>,
    /// nunca por <c>CreadaEn</c>), incluye solo <c>Confirmada</c> y
    /// <c>Finalizada</c>, aplica la restricción de propietario antes de agrupar
    /// cuando <paramref name="usuarioId"/> tiene valor y agrupa por espacio
    /// normalizado en SQL Server. Suma ticks de 100 ns antes de convertir a horas.
    /// </summary>
    public async Task<IReadOnlyList<GrupoReservasPorEspacio>> AgruparPorEspacioAsync(
        DateTime desdeFechaInclusive,
        DateTime hastaFechaInclusive,
        Guid? usuarioId,
        CancellationToken cancellationToken = default)
    {
        var desde = desdeFechaInclusive.Date;
        var hasta = hastaFechaInclusive.Date;

        var consulta = _context.Reservas
            .AsNoTracking()
            .Where(r =>
                r.Fecha >= desde &&
                r.Fecha <= hasta &&
                (r.Estado == EstadoReserva.Confirmada || r.Estado == EstadoReserva.Finalizada));

        if (usuarioId is not null)
        {
            var propietarioId = usuarioId.Value;
            consulta = consulta.Where(r => r.UsuarioId == propietarioId);
        }

        var filas = await consulta
            .GroupBy(r => r.Espacio.Trim().ToUpper())
            .Select(grupo => new
            {
                Espacio = grupo.Key,
                CantidadReservas = grupo.Count(),
                // RF-REP-02: DATEDIFF en milisegundos cabe en int para un día.
                // Los residuos en los extremos recuperan la precisión de time(7).
                // Promover antes de multiplicar y sumar evita desbordar int y bigint.
                TicksTotales = grupo.Sum(r => (decimal)(
                    (long)EF.Functions.DateDiffMillisecond(r.HoraInicio, r.HoraFin)
                        * TimeSpan.TicksPerMillisecond
                    + (r.HoraFin.Microseconds - r.HoraInicio.Microseconds) * 10
                    + (r.HoraFin.Nanoseconds - r.HoraInicio.Nanoseconds) / 100))
            })
            .OrderBy(fila => fila.Espacio)
            .ToListAsync(cancellationToken);

        return filas
            .Select(fila =>
            {
                var horasTotales = fila.TicksTotales / TimeSpan.TicksPerHour;
                var duracionPromedio = fila.CantidadReservas > 0
                    ? horasTotales / fila.CantidadReservas
                    : 0m;

                return new GrupoReservasPorEspacio(
                    EspacioReserva.Normalizar(fila.Espacio),
                    fila.CantidadReservas,
                    horasTotales,
                    duracionPromedio);
            })
            .ToList();
    }

    /// <summary>
    /// Toma un bloqueo exclusivo de aplicación ligado a la transacción actual.
    /// El recurso se identifica por fecha, no por espacio: la comparación de
    /// <c>sp_getapplock</c> es binaria y la intercalación de la columna puede
    /// considerar iguales nombres que la normalización no colapsa.
    /// </summary>
    private async Task<int> AdquirirBloqueoAsync(
        Reserva reserva,
        CancellationToken cancellationToken)
    {
        var codigo = new SqlParameter("@codigo", SqlDbType.Int)
        {
            Direction = ParameterDirection.Output
        };
        var recurso = new SqlParameter("@recurso", SqlDbType.NVarChar, 255)
        {
            Value = DisponibilidadReserva.RecursoBloqueo(reserva.Fecha)
        };
        var espera = new SqlParameter("@espera", SqlDbType.Int)
        {
            Value = _tiempoEsperaBloqueoMs
        };

        // ExecuteSqlRawAsync usa la conexión y la transacción actuales del
        // contexto, de modo que el bloqueo, la consulta y la inserción
        // comparten la misma sesión y la misma transacción.
        await _context.Database.ExecuteSqlRawAsync(
            "EXEC @codigo = sp_getapplock " +
            "@Resource = @recurso, @LockMode = 'Exclusive', " +
            "@LockOwner = 'Transaction', @LockTimeout = @espera;",
            new object[] { codigo, recurso, espera },
            cancellationToken);

        return Convert.ToInt32(codigo.Value);
    }
}
