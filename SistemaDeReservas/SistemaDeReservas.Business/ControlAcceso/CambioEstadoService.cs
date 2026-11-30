using SistemaDeReservas.Business.Auditoria;
using SistemaDeReservas.Core.Audit;
using SistemaDeReservas.Core.Users;

namespace SistemaDeReservas.Business.ControlAcceso;

public class CambioEstadoService
{
    private readonly ITransaccionOperaciones _transaccion;
    private readonly IUsuarioRepository _usuarios;
    private readonly ISesionRepository _sesiones;

    public CambioEstadoService(ITransaccionOperaciones transaccion, IUsuarioRepository usuarios, ISesionRepository sesiones)
    {
        _transaccion = transaccion;
        _usuarios = usuarios;
        _sesiones = sesiones;
    }

    public async Task<ResultadoCambioEstado> CambiarEstadoAsync(
        Guid actorId,
        Guid usuarioId,
        bool? activo,
        CancellationToken cancellationToken = default)
    {
        if (activo is null)
        {
            return ResultadoCambioEstado.DatosInvalidos();
        }

        if (usuarioId == actorId && !activo.Value)
        {
            return ResultadoCambioEstado.AutodesactivacionProhibida();
        }

        return await _transaccion.ParaUsuarioAsync(usuarioId, async () =>
        {
            var usuario = await _usuarios.ObtenerPorIdAsync(usuarioId, cancellationToken);
            if (usuario is null)
            {
                return ResultadoCambioEstado.UsuarioNoEncontrado();
            }

            var anterior = usuario.Activo;
            var nuevo = activo.Value;
            var fechaUtc = DateTime.UtcNow;
            if (anterior != nuevo)
            {
                usuario.Activo = nuevo;
                await _usuarios.ActualizarAsync(usuario, cancellationToken);
            }

            if (!activo.Value)
            {
                await _sesiones.EliminarPorUsuarioAsync(usuarioId, cancellationToken);
            }

            if (anterior != nuevo)
            {
                await _transaccion.RegistrarAsync(EventoAuditoria.Crear<Usuario>(
                    actorId, usuarioId, nuevo ? "ReactivarUsuario" : "DesactivarUsuario", fechaUtc,
                    new { Activo = anterior }, new { Activo = nuevo }), cancellationToken);
            }

            return ResultadoCambioEstado.Actualizado(usuario);
        }, cancellationToken);
    }
}
