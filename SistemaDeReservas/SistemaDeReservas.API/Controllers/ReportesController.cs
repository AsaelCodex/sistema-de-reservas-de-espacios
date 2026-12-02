using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using SistemaDeReservas.API.Autorizacion;
using SistemaDeReservas.Business.ControlAcceso;
using SistemaDeReservas.Business.Reportes;
using SistemaDeReservas.Core.Reports;

namespace SistemaDeReservas.API.Controllers;

/// <summary>
/// RF-REP-01, RF-REP-03 a RF-REP-05: endpoints de reportes con agregación.
/// La identidad y el rol se obtienen exclusivamente de la sesión validada por
/// <see cref="SesionService"/> antes de consultar al negocio.
/// </summary>
[ApiController]
[Route("api/reportes")]
public partial class ReportesController : ControllerBase
{
    private readonly SesionService _sesion;
    private readonly SolicitudesPorEstadoService _solicitudesPorEstado;
    public ReportesController(
        SesionService sesion,
        SolicitudesPorEstadoService solicitudesPorEstado)
    {
        _sesion = sesion;
        _solicitudesPorEstado = solicitudesPorEstado;
    }

    [HttpGet("solicitudes-por-estado")]
    [RequiereRol(NivelOperacion.Autenticado)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetSolicitudesPorEstado(
        [FromQuery] string? desde,
        [FromQuery] string? hasta,
        [FromHeader(Name = "Authorization")] string? authorization,
        CancellationToken cancellationToken)
    {
        var consulta = await _sesion.ConsultarUsuarioAsync(authorization, cancellationToken);
        if (consulta.Estado == EstadoConsulta.Rechazado || consulta.Usuario is null)
        {
            return StatusCode(
                StatusCodes.Status401Unauthorized,
                new { mensaje = consulta.Mensaje });
        }

        var actor = new ActorReporte(consulta.Usuario.Id, consulta.Usuario.Rol);
        var resultado = await _solicitudesPorEstado.ConsultarAsync(
            actor,
            desde,
            hasta,
            cancellationToken);

        return resultado.Estado switch
        {
            EstadoReporteSolicitudesPorEstado.Generado =>
                Ok(ProyectarSolicitudes(resultado.Reporte!)),
            EstadoReporteSolicitudesPorEstado.DatosInvalidos =>
                BadRequest(new { mensaje = resultado.Mensaje }),
            EstadoReporteSolicitudesPorEstado.ActorInvalido =>
                StatusCode(StatusCodes.Status403Forbidden, new { mensaje = resultado.Mensaje }),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { mensaje = "No fue posible generar el reporte." })
        };
    }

    private static object ProyectarSolicitudes(ReporteSolicitudesPorEstado reporte) => new
    {
        desde = FormatearFecha(reporte.Desde),
        hasta = FormatearFecha(reporte.Hasta),
        grupos = reporte.Grupos.Select(grupo => new
        {
            estado = grupo.Estado.ToString(),
            cantidad = grupo.Cantidad
        }),
        total = reporte.Total
    };

    private static string FormatearFecha(DateOnly fecha) =>
        fecha.ToString(RangoFechasReporte.FormatoFecha, CultureInfo.InvariantCulture);
}
