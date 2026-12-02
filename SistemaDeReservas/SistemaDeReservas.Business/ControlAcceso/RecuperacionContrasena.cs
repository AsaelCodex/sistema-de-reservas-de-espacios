using SistemaDeReservas.Core.Notifications;
using SistemaDeReservas.Core.Users;
using System.Security.Cryptography;

namespace SistemaDeReservas.Business.ControlAcceso;

public static class RecuperacionContrasena
{
    public const int VigenciaCodigoMinutos = 30;
    public const int TamanioCodigo = 6;
    public const int LimiteIntentos = 3;
    public const string AsuntoCorreo = "Recuperación de contraseña";

    public static (string Codigo, DateTime EmitidoEn, DateTime VencimientoEn) CrearCodigo()
        => CrearCodigo(DateTime.UtcNow);

    private static (string Codigo, DateTime EmitidoEn, DateTime VencimientoEn) CrearCodigo(DateTime emitidoEn)
    {
        var vencimientoEn = emitidoEn.AddMinutes(VigenciaCodigoMinutos);
        var codigo = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        return (codigo, emitidoEn, vencimientoEn);
    }

    internal static async Task<DateTime> EmitirAsync(
        Usuario usuario, ICodigoRecuperacionRepository codigos, IColaCorreosRepository cola,
        DateTime fechaUtc, CancellationToken cancellationToken)
    {
        await codigos.EliminarPorUsuarioAsync(usuario.Id, cancellationToken);
        var (codigo, emitidoEn, vencimientoEn) = CrearCodigo(fechaUtc);
        await codigos.GuardarAsync(new CodigoRecuperacion
        {
            Id = Guid.NewGuid(),
            UsuarioId = usuario.Id,
            Codigo = codigo,
            EmitidoEn = emitidoEn,
            VencimientoEn = vencimientoEn
        }, cancellationToken);
        await cola.EncolarAsync(new CorreoEnCola
        {
            Id = Guid.NewGuid(),
            Destinatario = usuario.Correo,
            Asunto = AsuntoCorreo,
            Cuerpo = ConstruirCuerpoCorreo(usuario.Nombre, codigo, vencimientoEn),
            Estado = EstadoCorreo.Pendiente,
            FechaCreacion = emitidoEn
        }, cancellationToken);
        return emitidoEn;
    }

    public static string ConstruirCuerpoCorreo(string nombre, string codigo, DateTime vencimiento)
    {
        return string.Join(Environment.NewLine,
            $"Hola {nombre},",
            string.Empty,
            "Recibimos una solicitud para recuperar tu contraseña. Usa este código:",
            string.Empty,
            codigo,
            string.Empty,
            $"El código vence el {vencimiento:u} y solo puede usarse una vez.");
    }
}
