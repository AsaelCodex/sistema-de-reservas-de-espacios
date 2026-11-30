using SistemaDeReservas.Business.Auditoria;
using SistemaDeReservas.Core.Audit;
using SistemaDeReservas.Core.Notifications;
using SistemaDeReservas.Core.Users;

namespace SistemaDeReservas.Business.ControlAcceso;

public class RestablecerContrasenaService
{
    private readonly ITransaccionOperaciones _transaccion;
    private readonly IUsuarioRepository _usuarios;
    private readonly ICodigoRecuperacionRepository _codigos;
    private readonly IColaCorreosRepository _colaCorreos;
    private readonly ISesionRepository _sesiones;

    public RestablecerContrasenaService(
        ITransaccionOperaciones transaccion,
        IUsuarioRepository usuarios,
        ICodigoRecuperacionRepository codigos,
        IColaCorreosRepository colaCorreos,
        ISesionRepository sesiones)
    {
        _transaccion = transaccion;
        _usuarios = usuarios;
        _codigos = codigos;
        _colaCorreos = colaCorreos;
        _sesiones = sesiones;
    }

    public async Task<ResultadoRestablecimiento> RestablecerAsync(
        Guid actorId,
        Guid usuarioId,
        CancellationToken cancellationToken = default)
    {
        return await _transaccion.ParaUsuarioAsync(usuarioId, async () =>
        {
            var usuario = await _usuarios.ObtenerPorIdAsync(usuarioId, cancellationToken);
            if (usuario is null)
            {
                return ResultadoRestablecimiento.UsuarioNoEncontrado();
            }

            var anterior = usuario.RestablecimientoForzadoPendiente ? "Bloqueada" : "Vigente";
            usuario.RestablecimientoForzadoPendiente = true;
            await _usuarios.ActualizarAsync(usuario, cancellationToken);
            await _sesiones.EliminarPorUsuarioAsync(usuarioId, cancellationToken);
            var fechaUtc = await RecuperacionContrasena.EmitirAsync(
                usuario, _codigos, _colaCorreos, cancellationToken);
            await _transaccion.RegistrarAsync(EventoAuditoria.Crear<Usuario>(
                actorId, usuarioId, "ForzarRestablecimiento", fechaUtc,
                new { Origen = "Administrador", Credencial = anterior },
                new { Origen = "Administrador", Credencial = "Bloqueada" }), cancellationToken);

            return ResultadoRestablecimiento.CodigoEnviado(usuario);
        }, cancellationToken);
    }
}
