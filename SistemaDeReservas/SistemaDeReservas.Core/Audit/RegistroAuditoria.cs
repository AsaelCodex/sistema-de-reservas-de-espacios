namespace SistemaDeReservas.Core.Audit;

public sealed class RegistroAuditoria
{
    public required Guid Id { get; init; }
    public required Guid UsuarioId { get; init; }
    public required string Accion { get; init; }
    public required string TipoEntidad { get; init; }
    public required Guid EntidadId { get; init; }
    public required DateTime FechaUtc { get; init; }
    public required string ValorAnterior { get; init; }
    public required string ValorNuevo { get; init; }
}
