namespace SistemaDeReservas.Core.Notifications;

public sealed class ErrorEncoladoCorreoException(Exception causa)
    : Exception("No se pudo guardar el correo en la cola.", causa);
