using SistemaDeReservas.Core.Users;

namespace SistemaDeReservas.Business.ControlAcceso;

public enum EstadoRestablecimiento
{
    CodigoEnviado,
    UsuarioNoEncontrado,
    CodigoNoEncolado
}

public sealed record ResultadoRestablecimiento(
    EstadoRestablecimiento Estado,
    string Mensaje,
    Usuario? Usuario)
{
    public static ResultadoRestablecimiento CodigoEnviado(Usuario usuario) =>
        new(
            EstadoRestablecimiento.CodigoEnviado,
            "Se encoló un correo con el código de restablecimiento.",
            usuario);

    public static ResultadoRestablecimiento FalloEncolado(Usuario usuario) =>
        new(EstadoRestablecimiento.CodigoNoEncolado,
            "El restablecimiento se aplicó, pero no se pudo encolar el correo. El usuario puede solicitar la recuperación de su contraseña.",
            usuario);

    public static ResultadoRestablecimiento SinEnvioAutomatico(Usuario usuario) =>
        new(EstadoRestablecimiento.CodigoNoEncolado,
            "El restablecimiento se aplicó. El usuario puede continuar con la recuperación de su contraseña.",
            usuario);

    public static ResultadoRestablecimiento UsuarioNoEncontrado() =>
        new(EstadoRestablecimiento.UsuarioNoEncontrado, "El usuario indicado no existe.", null);
}
