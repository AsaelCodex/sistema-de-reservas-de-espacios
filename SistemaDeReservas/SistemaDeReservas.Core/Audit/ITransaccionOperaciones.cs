namespace SistemaDeReservas.Core.Audit;

public interface ITransaccionOperaciones
{
    Task<T> ParaUsuarioAsync<T>(Guid usuarioId, Func<Task<T>> operacion, CancellationToken cancellationToken);
    Task<T> ParaDocumentoAsync<T>(Guid documentoId, Func<Task<T>> operacion, CancellationToken cancellationToken);
    Task RegistrarAsync(RegistroAuditoria registro, CancellationToken cancellationToken);
}
