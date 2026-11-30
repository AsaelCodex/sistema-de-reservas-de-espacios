using Microsoft.EntityFrameworkCore;
using SistemaDeReservas.Core.Audit;
using SistemaDeReservas.Core.Documents;
using SistemaDeReservas.Core.Users;
using SistemaDeReservas.Infrastructure.Data;

namespace SistemaDeReservas.Infrastructure.Repositories;

public sealed class TransaccionOperaciones(AppDbContext contexto) : ITransaccionOperaciones
{
    public Task<T> ParaUsuarioAsync<T>(
        Guid usuarioId, Func<Task<T>> operacion, CancellationToken cancellationToken) =>
        EjecutarAsync<Usuario, T>(
            $"SELECT [Id] AS [Value] FROM [Usuarios] WITH (UPDLOCK) WHERE [Id] = {usuarioId}",
            operacion, cancellationToken);

    public Task<T> ParaDocumentoAsync<T>(
        Guid documentoId, Func<Task<T>> operacion, CancellationToken cancellationToken) =>
        EjecutarAsync<Documento, T>(
            $"SELECT [Id] AS [Value] FROM [Documentos] WITH (UPDLOCK) WHERE [Id] = {documentoId}",
            operacion, cancellationToken);

    public async Task RegistrarAsync(RegistroAuditoria registro, CancellationToken cancellationToken)
    {
        contexto.HistorialAuditoria.Add(registro);
        await contexto.SaveChangesAsync(cancellationToken);
    }

    private async Task<T> EjecutarAsync<TEntity, T>(
        FormattableString consulta, Func<Task<T>> operacion, CancellationToken cancellationToken)
        where TEntity : class
    {
        try
        {
            await using var transaccion = await contexto.Database.BeginTransactionAsync(cancellationToken);
            // El bloqueo se mantiene hasta confirmar. Si el filtro de sesión o una
            // búsqueda anterior cargó la fila, hay que descartar su copia anterior.
            var id = await contexto.Database.SqlQuery<Guid>(consulta).SingleOrDefaultAsync(cancellationToken);
            if (id != Guid.Empty)
            {
                var entidad = contexto.Set<TEntity>().Local.FindEntry(id);
                if (entidad is not null)
                {
                    await entidad.ReloadAsync(cancellationToken);
                }
            }

            var resultado = await operacion();
            await transaccion.CommitAsync(cancellationToken);
            return resultado;
        }
        catch
        {
            contexto.ChangeTracker.Clear();
            throw;
        }
    }
}
