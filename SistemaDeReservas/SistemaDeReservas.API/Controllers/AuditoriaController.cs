using Microsoft.AspNetCore.Mvc;
using SistemaDeReservas.API.Autorizacion;
using SistemaDeReservas.API.Models;
using SistemaDeReservas.Business.Auditoria;

namespace SistemaDeReservas.API.Controllers;

[ApiController]
[Route("api/auditoria")]
public sealed class AuditoriaController(ConsultaHistorialAuditoriaService historial) : ControllerBase
{
    [HttpGet]
    [RequiereRol(NivelOperacion.Administrador)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Get([FromQuery] FiltrosAuditoriaRequest filtros, CancellationToken cancellationToken)
    {
        var (registros, error) = await historial.ConsultarAsync(
            filtros.UsuarioId, filtros.Entidad, filtros.Desde, filtros.Hasta, cancellationToken);
        return error is null ? Ok(registros) : BadRequest(new { mensaje = error });
    }
}
