using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using SistemaDeReservas.API.Controllers;
using SistemaDeReservas.Business.Notificaciones;
using SistemaDeReservas.Core.Notifications;
using SistemaDeReservas.Tests.Fakes;

namespace SistemaDeReservas.Tests.Auditoria;

/// <summary>
/// A3-H01 (RD-08 y RF-NOT-11): el último error de un correo debe ser un
/// mensaje comprensible en la consulta administrativa. El repositorio falso
/// permite comprobar qué se entrega a la cola y qué proyecta el controlador.
/// </summary>
public class A3H01ErrorCorreoExpuestoTests
{
    private const string RutaFicticia =
        @"C:\Usuarios\ficticio\AppData\Local\Temp\correo-salida\20260101.eml";

    [Fact]
    [Trait("Requerimiento", "RD-08")]
    [Trait("Requerimiento", "RF-NOT-11")]
    public async Task A3H01_Procesador_NoDebePersistirRutaInternaEnUltimoError()
    {
        // Arrange: un envío falla con una excepción de archivo que incluye una
        // ruta absoluta ficticia (el modo .eml es el respaldo documentado).
        var cola = new FakeColaCorreosRepository();
        var correo = NuevoCorreoPendiente();
        await cola.EncolarAsync(correo);

        var envio = new EnvioQueFalla(
            new IOException($"No se pudo escribir el archivo '{RutaFicticia}'."));
        var procesador = new ProcesadorColaCorreos(cola, envio);

        // Act
        await procesador.ProcesarAsync();

        // Assert
        Assert.Equal(1, correo.Intentos);
        Assert.Equal(EstadoCorreo.Pendiente, correo.Estado);
        Assert.NotNull(correo.UltimoError);
        Assert.False(
            correo.UltimoError!.Contains("correo-salida", StringComparison.OrdinalIgnoreCase),
            $"A3-H01: UltimoError expone la ruta interna: {correo.UltimoError}");
        Assert.False(
            correo.UltimoError!.Contains(@"C:\Usuarios", StringComparison.OrdinalIgnoreCase),
            $"A3-H01: UltimoError expone una ruta absoluta: {correo.UltimoError}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Requerimiento", "RD-08")]
    [Trait("Requerimiento", "RF-NOT-11")]
    public async Task A3H01_Api_NoDebeExponerRutaInternaEnUltimoError(bool consultarDetalle)
    {
        // Arrange: la cola ya contiene el error crudo tal como lo persistiría
        // el procesador. Se comprueba la proyección de ambas acciones.
        var cola = new FakeColaCorreosRepository();
        var correo = NuevoCorreoPendiente();
        correo.Estado = EstadoCorreo.Fallido;
        correo.Intentos = ProcesadorColaCorreos.LimiteIntentos;
        correo.UltimoError =
            $"No se pudo escribir el archivo '{RutaFicticia}'.";
        await cola.EncolarAsync(correo);

        var controlador = new CorreosController(new ListadoCorreosService(cola));

        // Act
        var resultado = consultarDetalle
            ? await controlador.GetPorId(correo.Id, CancellationToken.None)
            : await controlador.Get(CancellationToken.None);

        // Assert
        var ok = Assert.IsType<OkObjectResult>(resultado);
        var json = JsonSerializer.SerializeToElement(ok.Value);
        var fila = consultarDetalle ? json : Assert.Single(json.EnumerateArray());
        var error = fila.GetProperty("ultimoError").GetString();
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.DoesNotContain(RutaFicticia, error, StringComparison.OrdinalIgnoreCase);
    }

    private static CorreoEnCola NuevoCorreoPendiente() => new()
    {
        Id = Guid.NewGuid(),
        Destinatario = "ana@example.invalid",
        Asunto = "Aviso de prueba",
        Cuerpo = "Contenido ficticio de la prueba.",
        Estado = EstadoCorreo.Pendiente,
        Intentos = 0,
        FechaCreacion = DateTime.UtcNow
    };

    private sealed class EnvioQueFalla : IEnvioCorreo
    {
        private readonly Exception _error;

        public EnvioQueFalla(Exception error)
        {
            _error = error;
        }

        public Task EnviarAsync(
            CorreoEnCola correo,
            CancellationToken cancellationToken = default)
        {
            throw _error;
        }
    }
}
