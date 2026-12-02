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
    private readonly TimeProvider _reloj;

    public RestablecerContrasenaService(
        ITransaccionOperaciones transaccion,
        IUsuarioRepository usuarios,
        ICodigoRecuperacionRepository codigos,
        IColaCorreosRepository colaCorreos,
        ISesionRepository sesiones,
        TimeProvider? reloj = null)
    {
        _transaccion = transaccion;
        _usuarios = usuarios;
        _codigos = codigos;
        _colaCorreos = colaCorreos;
        _sesiones = sesiones;
        _reloj = reloj ?? TimeProvider.System;
    }

    public async Task<ResultadoRestablecimiento> RestablecerAsync(
        Guid actorId,
        Guid usuarioId,
        CancellationToken cancellationToken = default)
    {
        var usuarioBloqueado = await _transaccion.ParaUsuarioAsync(usuarioId, async () =>
        {
            var usuario = await _usuarios.ObtenerPorIdAsync(usuarioId, cancellationToken);
            if (usuario is null)
            {
                return null;
            }

            var fechaSeguridadUtc = _reloj.GetUtcNow().UtcDateTime;
            var anterior = usuario.RestablecimientoForzadoPendiente ? "Bloqueada" : "Vigente";
            usuario.RestablecimientoForzadoPendiente = true;
            await _usuarios.ActualizarAsync(usuario, cancellationToken);
            await _sesiones.EliminarPorUsuarioAsync(usuarioId, cancellationToken);
            await _codigos.EliminarPorUsuarioAsync(usuarioId, cancellationToken);
            await _transaccion.RegistrarAsync(EventoAuditoria.Crear<Usuario>(
                actorId, usuarioId, "ForzarRestablecimiento", fechaSeguridadUtc,
                new { Origen = "Administrador", Credencial = anterior },
                new { Origen = "Administrador", Credencial = "Bloqueada" }), cancellationToken);

            return usuario;
        }, cancellationToken);

        if (usuarioBloqueado is null)
        {
            return ResultadoRestablecimiento.UsuarioNoEncontrado();
        }

        // RF-CA-13: la protección ya se confirmó. El código y su correo se
        // guardan juntos y se revierten juntos si la escritura de la cola falla.
        try
        {
            var encolado = await _transaccion.ParaUsuarioAsync(usuarioId, async () =>
            {
                var usuario = await _usuarios.ObtenerPorIdAsync(usuarioId, cancellationToken);
                if (usuario is null || !usuario.RestablecimientoForzadoPendiente ||
                    await _codigos.ObtenerPorUsuarioAsync(usuarioId, cancellationToken) is not null)
                {
                    // El usuario pudo iniciar o completar la recuperación entre ambas operaciones.
                    return false;
                }

                var fechaEmisionUtc = _reloj.GetUtcNow().UtcDateTime;
                await RecuperacionContrasena.EmitirAsync(
                    usuario, _codigos, _colaCorreos, fechaEmisionUtc, cancellationToken);
                return true;
            }, cancellationToken);

            return encolado
                ? ResultadoRestablecimiento.CodigoEnviado(usuarioBloqueado)
                : ResultadoRestablecimiento.SinEnvioAutomatico(usuarioBloqueado);
        }
        catch (ErrorEncoladoCorreoException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ResultadoRestablecimiento.FalloEncolado(usuarioBloqueado);
        }
    }
}
