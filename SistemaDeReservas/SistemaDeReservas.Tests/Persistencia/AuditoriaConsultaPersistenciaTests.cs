using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using SistemaDeReservas.Business.GestionPermisos;
using SistemaDeReservas.Core.Audit;
using SistemaDeReservas.Core.Users;
using SistemaDeReservas.Infrastructure.Repositories;
using SistemaDeReservas.Tests.API;

namespace SistemaDeReservas.Tests.Persistencia;

// El host de pruebas lee la configuración de entorno al arrancar.
[Collection(ColeccionHttpNotificaciones.NombreColeccion)]
[Trait("Categoria", "Persistencia")]
[Trait("Requerimiento", "RF-AUD-07")]
public sealed class AuditoriaConsultaPersistenciaTests : BasePruebaPersistencia
{
    private const string Ruta = "/api/auditoria";

    [LocalDbFact]
    [Trait("Requerimiento", "RD-06")]
    public async Task Consultar_SesionAusenteInvalidaODeEstandar_RechazaHttpDirecto()
    {
        var estandar = await CrearUsuarioAsync();
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var sesionEstandar = await AbrirSesionAsync(estandar.Id);
        var sesionVencida = await AbrirSesionAsync(administrador.Id, DateTime.UtcNow.AddDays(-1));
        await using var factory = CrearHost();
        using var cliente = factory.CreateClient();

        using var ausente = await cliente.GetAsync(Ruta);
        Assert.Equal(HttpStatusCode.Unauthorized, ausente.StatusCode);
        Autorizar(cliente, Guid.NewGuid().ToString("N"));
        using var inexistente = await cliente.GetAsync(Ruta);
        Assert.Equal(HttpStatusCode.Unauthorized, inexistente.StatusCode);
        Autorizar(cliente, sesionVencida);
        using var vencida = await cliente.GetAsync(Ruta);
        Assert.Equal(HttpStatusCode.Unauthorized, vencida.StatusCode);
        Autorizar(cliente, sesionEstandar);
        using var prohibida = await cliente.GetAsync(Ruta);
        Assert.Equal(HttpStatusCode.Forbidden, prohibida.StatusCode);
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RD-11")]
    public async Task Consultar_FiltrosIndependientesYCombinados_AplicaLimitesUtcYOrdenEstable()
    {
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var otroActor = await CrearUsuarioAsync();
        var sesion = await AbrirSesionAsync(administrador.Id);
        var inicio = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        var siguiente = inicio.AddMonths(1);
        await using (var escritura = NuevoContexto())
        {
            escritura.HistorialAuditoria.AddRange(
                Semilla(1, administrador.Id, "Usuario", inicio),
                Semilla(2, administrador.Id, "Documento", siguiente.AddTicks(-1)),
                Semilla(3, otroActor.Id, "Documento", siguiente.AddTicks(-1)),
                Semilla(4, administrador.Id, "Documento", siguiente),
                Semilla(5, otroActor.Id, "SolicitudPermiso", inicio.AddTicks(-1)));
            await escritura.SaveChangesAsync();
        }

        await using var factory = CrearHost();
        using var cliente = factory.CreateClient();
        Autorizar(cliente, sesion);

        await VerificarIdsAsync(cliente, "", 4, 2, 3, 1, 5);
        await VerificarIdsAsync(cliente, $"?usuarioId={administrador.Id}", 4, 2, 1);
        await VerificarIdsAsync(cliente, "?entidad=documento", 4, 2, 3);
        await VerificarIdsAsync(cliente, "?desde=2026-03-01", 4, 2, 3, 1);
        await VerificarIdsAsync(cliente, "?hasta=2026-03-31", 2, 3, 1, 5);
        await VerificarIdsAsync(cliente, "?desde=2026-03-01&hasta=2026-03-31", 2, 3, 1);
        await VerificarIdsAsync(cliente, "?desde=2026-03-31&hasta=2026-03-31", 2, 3);
        await VerificarIdsAsync(cliente, "?hasta=9999-12-31", 4, 2, 3, 1, 5);
        await VerificarIdsAsync(cliente,
            $"?usuarioId={administrador.Id}&entidad=Documento&desde=2026-03-01&hasta=2026-03-31", 2);
        await VerificarIdsAsync(cliente, $"?usuarioId={Guid.NewGuid()}");
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RD-07")]
    public async Task Consultar_FiltrosInvalidos_DevuelveHttp400()
    {
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var sesion = await AbrirSesionAsync(administrador.Id);
        await using var factory = CrearHost();
        using var cliente = factory.CreateClient();
        Autorizar(cliente, sesion);

        foreach (var query in new[]
        {
            "usuarioId=otro", $"usuarioId={Guid.Empty}", "usuarioId=",
            "entidad=Reserva", "entidad=", "desde=", "hasta=",
            "desde=2026-02-30", "hasta=2026-03-31T00:00:00Z",
            "desde=2026-04-01&hasta=2026-03-31"
        })
        {
            using var respuesta = await cliente.GetAsync($"{Ruta}?{query}");
            Assert.True(respuesta.StatusCode == HttpStatusCode.BadRequest,
                $"El filtro {query} respondió {(int)respuesta.StatusCode}.");
        }
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RF-AUD-01")]
    [Trait("Requerimiento", "RF-AUD-06")]
    public async Task Historial_InsertaYConsulta_RechazaEdicionYBorradoYConservaLosCampos()
    {
        var usuario = await CrearUsuarioAsync();
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var sesion = await AbrirSesionAsync(administrador.Id);
        var solicitud = await CrearSolicitudAsync(usuario.Id);
        Assert.Equal(EstadoResolucionSolicitud.Aprobada,
            (await AprobarAsync(solicitud.Id, administrador.Id)).Estado);

        await using var factory = CrearHost();
        using var cliente = factory.CreateClient();
        Autorizar(cliente, sesion);
        using var antes = JsonDocument.Parse(await cliente.GetStringAsync(Ruta));
        var registro = Assert.Single(antes.RootElement.EnumerateArray());
        var id = registro.GetProperty("id").GetGuid();
        Assert.NotEqual(Guid.Empty, id);
        Assert.Equal(administrador.Id, registro.GetProperty("usuarioId").GetGuid());
        Assert.Equal("AprobarSolicitud", registro.GetProperty("accion").GetString());
        Assert.Equal("SolicitudPermiso", registro.GetProperty("tipoEntidad").GetString());
        Assert.Equal(solicitud.Id, registro.GetProperty("entidadId").GetGuid());
        Assert.Equal(DateTimeKind.Utc, registro.GetProperty("fechaUtc").GetDateTime().Kind);
        Assert.Contains("Pendiente", registro.GetProperty("valorAnterior").GetString());
        Assert.Contains("Aplicada", registro.GetProperty("valorNuevo").GetString());

        foreach (var metodo in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
        {
            using var peticion = new HttpRequestMessage(metodo, Ruta);
            using var respuesta = await cliente.SendAsync(peticion);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, respuesta.StatusCode);
        }

        await using (var escritura = NuevoContexto())
        {
            var fila = await escritura.HistorialAuditoria.SingleAsync();
            escritura.Entry(fila).Property(r => r.Accion).CurrentValue = "OtraAccion";
            Assert.Throws<InvalidOperationException>(() => escritura.SaveChanges());
        }
        await using (var escritura = NuevoContexto())
        {
            escritura.HistorialAuditoria.Remove(await escritura.HistorialAuditoria.SingleAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => escritura.SaveChangesAsync());
        }

        using var despues = JsonDocument.Parse(await cliente.GetStringAsync(Ruta));
        Assert.True(JsonElement.DeepEquals(antes.RootElement, despues.RootElement));
        await using var lectura = NuevoContexto();
        var persistido = await lectura.HistorialAuditoria.SingleAsync();
        Assert.True(JsonElement.DeepEquals(registro,
            JsonSerializer.SerializeToElement(persistido, JsonSerializerOptions.Web)));
    }

    private static async Task VerificarIdsAsync(HttpClient cliente, string query, params int[] esperados)
    {
        var registros = await cliente.GetFromJsonAsync<RegistroAuditoria[]>(Ruta + query);
        Assert.NotNull(registros);
        Assert.Equal(esperados.Select(IdSemilla), registros.Select(r => r.Id));
    }

    private WebApplicationFactory<Program> CrearHost()
    {
        var variables = new Dictionary<string, string>
        {
            ["DB_CONNECTION_STRING"] = CadenaConexion,
            ["App__PublicBaseUrl"] = "http://localhost",
            ["InicializacionBaseDatos__Habilitada"] = "false"
        };
        var anteriores = variables.Keys.ToDictionary(nombre => nombre, Environment.GetEnvironmentVariable);
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>()));
        try
        {
            foreach (var (nombre, valor) in variables)
            {
                Environment.SetEnvironmentVariable(nombre, valor);
            }

            _ = factory.Server;
            return factory;
        }
        finally
        {
            foreach (var (nombre, valor) in anteriores)
            {
                Environment.SetEnvironmentVariable(nombre, valor);
            }
        }
    }

    private async Task<string> AbrirSesionAsync(Guid usuarioId, DateTime? vencimiento = null)
    {
        var ahora = DateTime.UtcNow;
        var sesion = new Sesion
        {
            Id = Guid.NewGuid(), UsuarioId = usuarioId, Token = Guid.NewGuid().ToString("N"),
            EmitidaEn = ahora, VencimientoEn = vencimiento ?? ahora.AddHours(1)
        };
        await using var contexto = NuevoContexto();
        await new SesionRepository(contexto).GuardarAsync(sesion);
        return sesion.Token;
    }

    private static void Autorizar(HttpClient cliente, string token) =>
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    private static Guid IdSemilla(int numero) => Guid.Parse($"00000000-0000-0000-0000-{numero:D12}");

    private static RegistroAuditoria Semilla(int numero, Guid actor, string tipo, DateTime fecha) =>
        new()
        {
            Id = IdSemilla(numero), UsuarioId = actor, Accion = "Prueba", TipoEntidad = tipo,
            EntidadId = Guid.NewGuid(), FechaUtc = fecha, ValorAnterior = "{}", ValorNuevo = "{}"
        };
}
