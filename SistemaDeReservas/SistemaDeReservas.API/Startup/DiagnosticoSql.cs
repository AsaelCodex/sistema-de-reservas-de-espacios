using System.Data.Common;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace SistemaDeReservas.API.Startup;

internal sealed class DiagnosticoSql(ILogger<DiagnosticoSql> logger) : DbCommandInterceptor
{
    public override void CommandFailed(DbCommand command, CommandErrorEventData eventData) =>
        RegistrarFallo(eventData);

    public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        RegistrarFallo(eventData);
        return Task.CompletedTask;
    }

    private void RegistrarFallo(CommandErrorEventData evento) =>
        logger.LogError(new EventId(4100, "FalloComandoSql"),
            "Falló la operación SQL {Operacion}. Correlación: {Correlacion}. Código SQL: {CodigoSql}.",
            evento.ExecuteMethod, Correlacion(evento.CommandId), CodigoSql(evento.Exception));

    internal static string Correlacion(Guid respaldo) =>
        Activity.Current?.TraceId.ToString() ?? respaldo.ToString();

    internal static int? CodigoSql(Exception error)
    {
        for (Exception? actual = error; actual is not null; actual = actual.InnerException)
        {
            if (actual is SqlException sql)
                return sql.Number;
        }

        return null;
    }
}
