using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace SistemaDeReservas.Tests.Persistencia;

[Collection(ColeccionPersistencia.NombreColeccionPersistencia)]
public sealed class LoggingSqlPersistenciaTests : BasePruebaPersistencia
{
    [LocalDbFact]
    [Trait("Requerimiento", "RD-08")]
    public async Task Recuperacion_FalloSqlReal_RegistraDiagnosticoSaneado()
    {
        var usuario = await CrearUsuarioAsync();
        await using (var db = NuevoContexto())
        {
            await db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE CorreosEnCola
                    ADD CONSTRAINT [MARCADOR_FICTICIO_LOG C:\prueba\no-publicar] CHECK (Intentos < 0);
                """);
        }

        var captura = new Captura(usuario.Correo);
        using var host = CrearHost(captura);
        using var cliente = host.CreateClient();
        using var respuesta = await cliente.PostAsJsonAsync(
            "/api/recuperacion-contrasena", new { correo = usuario.Correo });

        Assert.Equal(HttpStatusCode.InternalServerError, respuesta.StatusCode);
        Assert.DoesNotContain("MARCADOR_FICTICIO_LOG", await respuesta.Content.ReadAsStringAsync());
        Assert.False(captura.HayDetalles, "El proveedor recibió SQL, una excepción o un marcador ficticio.");
        Assert.Contains(captura.Eventos, evento => evento.Nombre == "MigracionesAplicadas");
        Assert.Contains(captura.Eventos, evento =>
            evento.Nombre == "FalloComandoSql" &&
            evento.Categoria.EndsWith(".DiagnosticoSql", StringComparison.Ordinal) &&
            evento.Operacion && evento.Correlacion && evento.CodigoSql == 547);
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RD-08")]
    public async Task Arranque_MigracionFalla_DetieneHostConDiagnosticoSaneado()
    {
        await using (var db = NuevoContexto())
        {
            await db.Database.ExecuteSqlRawAsync("""
                DELETE FROM __EFMigrationsHistory
                WHERE MigrationId = (SELECT MIN(MigrationId) FROM __EFMigrationsHistory);
                """);
        }

        var captura = new Captura("already an object named");
        var fallo = Assert.Throws<InvalidOperationException>(() => CrearHost(captura));
        Assert.Equal("No fue posible aplicar las migraciones.", fallo.Message);
        Assert.Null(fallo.InnerException);
        Assert.False(captura.HayDetalles);
        Assert.Contains(captura.Eventos, evento =>
            evento.Nombre == "FalloMigraciones" && evento.Correlacion && evento.CodigoSql == 2714);
    }

    private WebApplicationFactory<Program> CrearHost(Captura captura)
    {
        var variables = new Dictionary<string, string>
        {
            ["DB_CONNECTION_STRING"] = CadenaConexion,
            ["App__PublicBaseUrl"] = "http://localhost",
            ["InicializacionBaseDatos__Habilitada"] = "true",
            ["InicializacionBaseDatos__IntentosMaximos"] = "1",
            ["AdministradorInicial__Habilitado"] = "false"
        };
        var anteriores = variables.Keys.ToDictionary(nombre => nombre, Environment.GetEnvironmentVariable);
        var host = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureLogging(logging => logging.ClearProviders().AddProvider(captura));
            builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
        });
        try
        {
            foreach (var (nombre, valor) in variables)
                Environment.SetEnvironmentVariable(nombre, valor);
            _ = host.Server;
            return host;
        }
        catch
        {
            host.Dispose();
            throw;
        }
        finally
        {
            foreach (var (nombre, valor) in anteriores)
                Environment.SetEnvironmentVariable(nombre, valor);
        }
    }

    private sealed record Evento(string Nombre, string Categoria, bool Operacion,
        bool Correlacion, int? CodigoSql);

    private sealed class Captura(string datoFicticio) : ILoggerProvider
    {
        private int _detalles;
        public bool HayDetalles => Volatile.Read(ref _detalles) != 0;
        public ConcurrentQueue<Evento> Eventos { get; } = new();
        public ILogger CreateLogger(string categoryName) => new Registro(this, categoryName);
        public void Dispose() { }

        private sealed class Registro(Captura captura, string categoria) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
                Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var mensaje = formatter(state, exception);
                if (exception is not null || mensaje.Contains("MARCADOR_FICTICIO_LOG") ||
                    mensaje.Contains(@"C:\prueba\no-publicar") || mensaje.Contains("INSERT INTO") ||
                    mensaje.Contains("CREATE TABLE") || mensaje.Contains(captura.DatoFicticio))
                {
                    Interlocked.Exchange(ref captura._detalles, 1);
                }
                if (eventId.Name is { } nombre && state is IEnumerable<KeyValuePair<string, object?>> campos)
                {
                    var datos = campos.ToDictionary(campo => campo.Key, campo => campo.Value);
                    captura.Eventos.Enqueue(new Evento(nombre, categoria,
                        datos.ContainsKey("Operacion"),
                        datos.GetValueOrDefault("Correlacion") is string { Length: > 0 },
                        datos.GetValueOrDefault("CodigoSql") as int?));
                }
            }
        }

        private string DatoFicticio { get; } = datoFicticio;
    }
}
