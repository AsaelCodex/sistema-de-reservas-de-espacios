using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using SistemaDeReservas.Core.Notifications;
using SistemaDeReservas.Core.Users;
using SistemaDeReservas.Tests.Fakes;

namespace SistemaDeReservas.Tests.API;

/// <summary>
/// RF-CA-15, RF-CA-16, RF-CA-17 y RD-06: pruebas HTTP reales de los alias
/// públicos usados por el frontend React. Comprueban el enrutamiento, el
/// acceso sin sesión, la conservación de las rutas existentes y que el enlace
/// del correo se construye con el origen configurado.
/// </summary>
[Collection(ColeccionHttpNotificaciones.NombreColeccion)]
public sealed class ActivacionHttpTests : IAsyncLifetime
{
    private const string OrigenConfigurado = "http://localhost:5173";

    private readonly FakeUsuarioRepository _usuarios = new();
    private readonly FakeTokenActivacionRepository _tokens = new();
    private readonly FakeColaCorreosRepository _cola = new();
    private readonly Dictionary<string, string?> _variablesPrevias = new();

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _cliente = null!;

    public Task InitializeAsync()
    {
        EstablecerVariable("DB_CONNECTION_STRING",
            "Server=(localdb)\\MSSQLLocalDB;Database=Reservas_Http_No_Usada;" +
            "Trusted_Connection=True;TrustServerCertificate=True");
        EstablecerVariable("App__PublicBaseUrl", OrigenConfigurado);
        EstablecerVariable("InicializacionBaseDatos__Habilitada", "false");

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IUsuarioRepository>();
                    services.AddSingleton<IUsuarioRepository>(_usuarios);
                    services.RemoveAll<ITokenActivacionRepository>();
                    services.AddSingleton<ITokenActivacionRepository>(_tokens);
                    services.RemoveAll<IColaCorreosRepository>();
                    services.AddSingleton<IColaCorreosRepository>(_cola);
                    services.RemoveAll<IHostedService>();
                });
            });

        _cliente = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        return Task.CompletedTask;
    }

    [Theory]
    [Trait("Categoria", "HTTP")]
    [Trait("Requerimiento", "RF-CA-16")]
    [InlineData("/api/activaciones")]
    [InlineData("/activar")]
    public async Task Get_WithoutSession_ActivatesAccountThroughBothRoutes(string ruta)
    {
        var (usuario, token) = await RegistrarPendienteAsync();

        var respuesta = await _cliente.GetAsync($"{ruta}?token={token.Token}");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.True(usuario.Activo);
        Assert.NotNull(token.UsadoEn);
    }

    [Theory]
    [Trait("Categoria", "HTTP")]
    [Trait("Requerimiento", "RF-CA-17")]
    [InlineData("/api/activaciones/reenviar")]
    [InlineData("/activar/reenviar")]
    public async Task Post_WithoutSession_ResendWorksThroughBothRoutes(string ruta)
    {
        var (usuario, anterior) = await RegistrarPendienteAsync();

        var respuesta = await _cliente.PostAsJsonAsync(
            ruta, new { correo = usuario.Correo });

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var nuevo = Assert.Single(_tokens.Tokens);
        Assert.NotEqual(anterior.Token, nuevo.Token);
        Assert.Equal(2, _cola.Correos.Count);
        Assert.False(usuario.Activo);
    }

    [Fact]
    [Trait("Categoria", "HTTP")]
    [Trait("Requerimiento", "RF-CA-15")]
    public async Task RegisterAndResend_BuildLinksWithConfiguredPublicBaseUrl()
    {
        var (usuario, token) = await RegistrarPendienteAsync();

        Assert.Contains(
            $"{OrigenConfigurado}/activar?token={token.Token}",
            _cola.Correos[0].Cuerpo);
        Assert.DoesNotContain("http://localhost:5137", _cola.Correos[0].Cuerpo);

        var respuesta = await _cliente.PostAsJsonAsync(
            "/api/activaciones/reenviar", new { correo = usuario.Correo });

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var nuevo = Assert.Single(_tokens.Tokens);
        var cuerpoReenvio = _cola.Correos[^1].Cuerpo;
        Assert.Contains(
            $"{OrigenConfigurado}/activar?token={nuevo.Token}", cuerpoReenvio);
        Assert.DoesNotContain("http://localhost:5137", cuerpoReenvio);
    }

    [Fact]
    [Trait("Categoria", "HTTP")]
    [Trait("Requerimiento", "RF-CA-16")]
    public async Task Get_AliasWithInvalidToken_ReturnsBadRequestWithoutActivating()
    {
        var (usuario, _) = await RegistrarPendienteAsync();

        var respuesta = await _cliente.GetAsync(
            "/api/activaciones?token=TOKEN_INEXISTENTE");

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.False(usuario.Activo);
    }

    public async Task DisposeAsync()
    {
        _cliente.Dispose();
        await _factory.DisposeAsync();

        foreach (var variable in _variablesPrevias)
        {
            Environment.SetEnvironmentVariable(variable.Key, variable.Value);
        }
    }

    private void EstablecerVariable(string nombre, string valor)
    {
        _variablesPrevias[nombre] = Environment.GetEnvironmentVariable(nombre);
        Environment.SetEnvironmentVariable(nombre, valor);
    }

    private async Task<(Usuario Usuario, TokenActivacion Token)> RegistrarPendienteAsync()
    {
        var respuesta = await _cliente.PostAsJsonAsync("/api/usuarios", new
        {
            nombre = "Ana Pérez",
            correo = "ana@itla.edu.do",
            contraseña = "Secreta123!"
        });

        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        var usuario = Assert.Single(_usuarios.Usuarios);
        var token = Assert.Single(_tokens.Tokens);
        return (usuario, token);
    }
}
