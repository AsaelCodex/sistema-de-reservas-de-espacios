namespace SistemaDeReservas.Core.Permissions;

public sealed class SolicitudPendienteExistenteException : Exception
{
    public SolicitudPendienteExistenteException()
        : base("Ya existe una solicitud pendiente para este permiso.")
    {
    }
}
