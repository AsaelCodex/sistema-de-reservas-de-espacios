namespace SistemaDeReservas.Core.Audit;

public interface IConsultaHistorialAuditoria
{
    Task<IReadOnlyList<RegistroAuditoria>> ConsultarAsync(
        Guid? usuarioId,
        string? tipoEntidad,
        DateTime? desdeUtcInclusive,
        DateTime? hastaUtcExclusivo,
        CancellationToken cancellationToken = default);
}
