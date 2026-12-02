using SistemaDeReservas.Core.Audit;

namespace SistemaDeReservas.Tests.Fakes;

internal sealed class FakeTransaccionOperaciones : ITransaccionOperaciones
{
    public List<RegistroAuditoria> Historial { get; } = new();
    public Action? AntesDeOperacionUsuario { get; init; }

    public Task<T> ParaUsuarioAsync<T>(
        Guid usuarioId, Func<Task<T>> operacion, CancellationToken cancellationToken)
    {
        AntesDeOperacionUsuario?.Invoke();
        return operacion();
    }

    public Task<T> ParaDocumentoAsync<T>(
        Guid documentoId, Func<Task<T>> operacion, CancellationToken cancellationToken) => operacion();

    public Task RegistrarAsync(RegistroAuditoria registro, CancellationToken cancellationToken)
    {
        Historial.Add(registro);
        return Task.CompletedTask;
    }
}
