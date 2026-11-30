using SistemaDeReservas.Business.Auditoria;
using SistemaDeReservas.Core.Audit;
using SistemaDeReservas.Core.Users;

namespace SistemaDeReservas.Business.ControlAcceso;

public class CambioRolService
{
    private readonly ITransaccionOperaciones _transaccion;
    private readonly IUsuarioRepository _usuarios;

    public CambioRolService(ITransaccionOperaciones transaccion, IUsuarioRepository usuarios)
    {
        _transaccion = transaccion;
        _usuarios = usuarios;
    }

    public async Task<ResultadoCambioRol> CambiarRolAsync(
        Guid actorId,
        Guid usuarioId,
        string? rol,
        CancellationToken cancellationToken = default)
    {
        var rolValor = rol?.Trim() ?? string.Empty;
        if (!EsRolValido(rolValor))
        {
            return ResultadoCambioRol.DatosInvalidos();
        }

        return await _transaccion.ParaUsuarioAsync(usuarioId, async () =>
        {
            var usuario = await _usuarios.ObtenerPorIdAsync(usuarioId, cancellationToken);
            if (usuario is null)
            {
                return ResultadoCambioRol.UsuarioNoEncontrado();
            }

            var anterior = usuario.Rol;
            var nuevo = ObtenerRol(rolValor);
            if (anterior != nuevo)
            {
                var fechaUtc = DateTime.UtcNow;
                usuario.Rol = nuevo;
                await _usuarios.ActualizarAsync(usuario, cancellationToken);
                await _transaccion.RegistrarAsync(EventoAuditoria.Crear<Usuario>(
                    actorId, usuarioId, "CambiarRol", fechaUtc,
                    new { Rol = anterior.ToString() }, new { Rol = nuevo.ToString() }), cancellationToken);
            }

            return ResultadoCambioRol.Actualizado(usuario);
        }, cancellationToken);
    }

    private static bool EsRolValido(string valor) =>
        string.Equals(valor, nameof(Rol.Administrador), StringComparison.OrdinalIgnoreCase) ||
        string.Equals(valor, nameof(Rol.Estandar), StringComparison.OrdinalIgnoreCase);

    private static Rol ObtenerRol(string valor) =>
        string.Equals(valor, nameof(Rol.Administrador), StringComparison.OrdinalIgnoreCase)
            ? Rol.Administrador
            : Rol.Estandar;
}
