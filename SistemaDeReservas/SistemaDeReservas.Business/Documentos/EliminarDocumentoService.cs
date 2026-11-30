using SistemaDeReservas.Business.Auditoria;
using SistemaDeReservas.Core.Audit;
using SistemaDeReservas.Core.Documents;

namespace SistemaDeReservas.Business.Documentos;

/// <summary>
/// RF-DOC-04 y RD-04: eliminación lógica. La transición se centraliza en
/// <see cref="Documento.Eliminar"/>; el contenido físico y la fila se conservan.
/// Solo el propietario o un Administrador pueden eliminar.
/// </summary>
public class EliminarDocumentoService
{
    private readonly ITransaccionOperaciones _transaccion;
    private readonly IDocumentoRepository _documentos;

    public EliminarDocumentoService(ITransaccionOperaciones transaccion, IDocumentoRepository documentos)
    {
        _transaccion = transaccion;
        _documentos = documentos;
    }

    public async Task<ResultadoEliminacionDocumento> EliminarAsync(
        ActorDocumento? actor,
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (actor is null || !actor.EsValido)
        {
            return ResultadoEliminacionDocumento.ActorInvalido();
        }

        try
        {
            return await _transaccion.ParaDocumentoAsync(id, async () =>
            {
                var documento = await _documentos.ObtenerPorIdAsync(id, cancellationToken);
                if (documento is null || !documento.EstaDisponible)
                {
                    return ResultadoEliminacionDocumento.DocumentoNoEncontrado();
                }

                if (!actor.PuedeGestionar(documento))
                {
                    return ResultadoEliminacionDocumento.PermisoDenegado();
                }

                var eliminadoEn = DateTime.UtcNow;
                documento.Eliminar(eliminadoEn);
                try
                {
                    await _documentos.ActualizarAsync(documento, cancellationToken);
                    await _transaccion.RegistrarAsync(EventoAuditoria.Crear<Documento>(
                        actor.UsuarioId, documento.Id, "EliminarDocumento", eliminadoEn,
                        new { Eliminado = false },
                        new { Eliminado = true, documento.UsuarioId, documento.EliminadoEnUtc }),
                        cancellationToken);
                }
                catch
                {
                    documento.Eliminado = false;
                    documento.EliminadoEnUtc = null;
                    throw;
                }

                return ResultadoEliminacionDocumento.Eliminado();
            }, cancellationToken);
        }
        catch
        {
            return ResultadoEliminacionDocumento.ErrorPersistencia();
        }
    }
}
