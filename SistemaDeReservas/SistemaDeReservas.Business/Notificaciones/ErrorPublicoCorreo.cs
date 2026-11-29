namespace SistemaDeReservas.Business.Notificaciones;

public static class ErrorPublicoCorreo
{
    public const string FalloEnvio = "No se pudo enviar el correo.";

    // RD-08: los registros históricos pueden contener mensajes del transporte.
    public static string? ParaConsulta(string? errorAlmacenado) =>
        errorAlmacenado is null ? null : FalloEnvio;
}
