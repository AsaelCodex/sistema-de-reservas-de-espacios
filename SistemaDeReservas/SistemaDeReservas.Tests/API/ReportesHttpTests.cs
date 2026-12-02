using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using SistemaDeReservas.Core.Permissions;
using SistemaDeReservas.Core.Reservations;
using SistemaDeReservas.Core.Users;
using SistemaDeReservas.Core.Weather;
using SistemaDeReservas.Tests.Fakes;
using SistemaDeReservas.Tests.Reportes;

namespace SistemaDeReservas.Tests.API;

/// <summary>
/// RF-REP-01 a RF-REP-05, RF-NEG-08 y RD-06: pruebas HTTP reales con
/// <see cref="WebApplicationFactory{TEntryPoint}"/> y <see cref="TestServer"/>.
/// </summary>
[Collection(ColeccionHttpNotificaciones.NombreColeccion)]
public sealed class ReportesHttpTests : IAsyncLifetime
{
    private readonly FakeUsuarioRepository _usuarios = new();
    private readonly FakeSesionRepository _sesiones = new();
    private readonly FakePermisoOtorgadoRepository _permisosOtorgados = new();
    private readonly FakeSolicitudPermisoRepository _solicitudes;
    private readonly FakeReservaRepository _reservas = new();
    private readonly FakeProveedorClima _clima = new();
    private readonly Dictionary<string, string?> _variablesPrevias = new();

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _cliente = null!;
    private Usuario _admin = null!;
    private Usuario _ana = null!;
    private Usuario _bruno = null!;
    private string _tokenAdmin = null!;
    private string _tokenAna = null!;
    private string _tokenBruno = null!;

    public ReportesHttpTests()
    {
        _solicitudes = new FakeSolicitudPermisoRepository(_permisosOtorgados);
    }

    public async Task InitializeAsync()
    {
        EstablecerVariable(
            "DB_CONNECTION_STRING",
            "Server=(localdb)\\MSSQLLocalDB;Database=Reservas_Http_Reportes_No_Usada;" +
            "Trusted_Connection=True;TrustServerCertificate=True");
        EstablecerVariable("App__PublicBaseUrl", "http://localhost");
        EstablecerVariable("InicializacionBaseDatos__Habilitada", "false");

        _admin = await CrearUsuarioAsync("Admin", Rol.Administrador);
        _ana = await CrearUsuarioAsync("Ana", Rol.Estandar);
        _bruno = await CrearUsuarioAsync("Bruno", Rol.Estandar);
        _tokenAdmin = await AbrirSesionAsync(_admin);
        _tokenAna = await AbrirSesionAsync(_ana);
        _tokenBruno = await AbrirSesionAsync(_bruno);

        foreach (var solicitud in DatosPruebaReportes.CrearSolicitudesS1AS7(_ana.Id, _bruno.Id))
        {
            await _solicitudes.AgregarAsync(solicitud);
        }

        foreach (var reserva in DatosPruebaReportes.CrearReservasR1AR8(_ana.Id, _bruno.Id))
        {
            await _reservas.GuardarAsync(reserva);
        }

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IUsuarioRepository>();
                    services.AddSingleton<IUsuarioRepository>(_usuarios);
                    services.RemoveAll<ISesionRepository>();
                    services.AddSingleton<ISesionRepository>(_sesiones);
                    services.RemoveAll<ISolicitudPermisoRepository>();
                    services.AddSingleton<ISolicitudPermisoRepository>(_solicitudes);
                    services.RemoveAll<IReservaRepository>();
                    services.AddSingleton<IReservaRepository>(_reservas);
                    services.RemoveAll<IProveedorClima>();
                    services.AddSingleton<IProveedorClima>(_clima);
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(new FakeTimeProvider(
                        new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero)));
                    services.RemoveAll<IHostedService>();
                });
            });

        _cliente = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    [Fact]
    [Trait("Requerimiento", "P4-03")]
    [Trait("Requerimiento", "RD-06")]
    public async Task Clima_ProveedorSimulado_VerificaAutorizacionContratoYValores()
    {
        var ruta = await PrepararEvaluacionAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await _cliente.GetAsync(ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(ruta, _tokenBruno)).StatusCode);
        Assert.Equal(0, _clima.Llamadas);

        using var respuesta = await GetAsync(ruta, _tokenAna);
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync());
        var datos = json.RootElement;
        Assert.Equal(ruta.Split('/')[3], datos.GetProperty("reservaId").GetString());
        Assert.Equal("2026-04-02", datos.GetProperty("fecha").GetString());
        Assert.Equal("10:30:00", datos.GetProperty("horaInicio").GetString());
        Assert.Equal("12:00:00", datos.GetProperty("horaFin").GetString());
        Assert.Equal("America/Santo_Domingo", datos.GetProperty("zonaHoraria").GetString());
        Assert.Equal(75, datos.GetProperty("probabilidadMaximaLluvia").GetInt32());
        Assert.Equal(60, datos.GetProperty("umbralProbabilidadLluvia").GetInt32());
        Assert.True(datos.GetProperty("advertenciaLluvia").GetBoolean());
        Assert.Equal(new[] { 30, 75 }, datos.GetProperty("horasEvaluadas").EnumerateArray()
            .Select(hora => hora.GetProperty("probabilidadLluvia").GetInt32()));
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(ruta, _tokenAdmin)).StatusCode);
        Assert.Equal(2, _clima.Llamadas);
    }

    [Fact]
    [Trait("Requerimiento", "RD-08")]
    public async Task Clima_ExcepcionDelProveedor_NoExponeDetalles()
    {
        var ruta = await PrepararEvaluacionAsync();
        _clima.Excepcion = new InvalidOperationException(@"Detalle interno C:\prueba\archivo y SELECT privado");
        using var respuesta = await GetAsync(ruta, _tokenAna);
        Assert.Equal(HttpStatusCode.InternalServerError, respuesta.StatusCode);
        using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync());
        var propiedad = Assert.Single(json.RootElement.EnumerateObject());
        Assert.Equal("mensaje", propiedad.Name);
        Assert.Equal("No fue posible completar la operación.", propiedad.Value.GetString());
    }

    [Theory]
    [Trait("Requerimiento", "RD-07")]
    [InlineData("""{"fecha":"2026-04-02","horaInicio":"11:00:00","horaFin":"12:00:00"}""")]
    [InlineData("""{"espacio":"A","fecha":"2026-04-02","horaFin":"12:00:00"}""")]
    [InlineData("""{"espacio":"A","fecha":"2026-04-02","horaInicio":"11:00:00"}""")]
    [InlineData("""{"espacio":"A","horaInicio":"11:00:00","horaFin":"12:00:00"}""")]
    [InlineData("""{"espacio":"A","fecha":"2026-04-02","horaInicio":17,"horaFin":"12:00:00"}""")]
    [InlineData("""{"espacio":"A","fecha":"2026-02-30","horaInicio":"11:00:00","horaFin":"12:00:00"}""")]
    [InlineData("""{"espacio":"A","fecha":"2026-04-02","horaInicio":"11:00:00","horaFin":"10:00:00"}""")]
    [InlineData("""{"espacio":"A","fecha":"2026-04-02","horaInicio":"23:00:00","horaFin":"1.00:00:00"}""")]
    public async Task Reserva_EntradaInvalida_RechazaSinInsertar(string datos)
    {
        var cantidad = _reservas.Reservas.Count;
        using var respuesta = await CrearReservaAsync(datos);
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Equal(cantidad, _reservas.Reservas.Count);
        using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync());
        var campos = json.RootElement.EnumerateObject().Select(propiedad => propiedad.Name).ToArray();
        Assert.Equal(new[] { "mensaje" }, campos);
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("mensaje").GetString()));
    }

    [Theory]
    [Trait("Requerimiento", "RD-07")]
    [InlineData("POST", "/api/usuarios", "{}", HttpStatusCode.BadRequest)]
    [InlineData("POST", "/api/sesiones", """{"correo":25}""", HttpStatusCode.BadRequest)]
    [InlineData("GET", "/activar", null, HttpStatusCode.BadRequest)]
    [InlineData("POST", "/activar/reenviar", """{"correo":"invalido"}""", HttpStatusCode.BadRequest)]
    [InlineData("POST", "/api/recuperacion-contrasena", "{}", HttpStatusCode.BadRequest)]
    [InlineData("POST", "/api/recuperacion-contrasena/cambio", """{"correo":"qa@example.invalid","codigo":"1234567","contrasenaNueva":"valor"}""", HttpStatusCode.BadRequest)]
    [InlineData("PUT", "/api/usuarios/yo/contrasena", "{}", HttpStatusCode.BadRequest)]
    [InlineData("POST", "/api/solicitudes-permisos", """{"permiso":"desconocido"}""", HttpStatusCode.BadRequest)]
    [InlineData("PUT", "/api/usuarios/00000000-0000-0000-0000-000000000001/estado", "{}", HttpStatusCode.BadRequest)]
    [InlineData("PUT", "/api/usuarios/00000000-0000-0000-0000-000000000001/rol", """{"rol":"desconocido"}""", HttpStatusCode.BadRequest)]
    [InlineData("PUT", "/api/solicitudes-permisos/00000000-0000-0000-0000-000000000001/rechazar", "{}", HttpStatusCode.BadRequest)]
    [InlineData("GET", "/api/notificaciones?leida=sin-valor", null, HttpStatusCode.BadRequest)]
    [InlineData("PUT", "/api/usuarios/yo/notificaciones-correo", "{}", HttpStatusCode.BadRequest)]
    [InlineData("GET", "/api/reportes/solicitudes-por-estado?desde=2026-01-01", null, HttpStatusCode.BadRequest)]
    [InlineData("GET", "/api/auditoria?entidad=invalida", null, HttpStatusCode.BadRequest)]
    [InlineData("GET", "/api/correos/no-es-guid", null, HttpStatusCode.NotFound)]
    [InlineData("GET", "/api/documentos/no-es-guid/contenido", null, HttpStatusCode.NotFound)]
    public async Task EntradasPublicas_Invalidas_ProducenRechazoControlado(
        string metodo, string ruta, string? cuerpo, HttpStatusCode esperado)
    {
        using var peticion = new HttpRequestMessage(new HttpMethod(metodo), ruta);
        peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _tokenAdmin);
        if (cuerpo is not null)
        {
            peticion.Content = new StringContent(cuerpo, Encoding.UTF8, "application/json");
        }

        using var respuesta = await _cliente.SendAsync(peticion);
        Assert.Equal(esperado, respuesta.StatusCode);
        var contenido = await respuesta.Content.ReadAsStringAsync();
        Assert.DoesNotContain("stack trace", contenido, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Microsoft.EntityFrameworkCore", contenido, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Requerimiento", "RD-11")]
    public async Task Reserva_FechaConDesfase_ConservaFechaCivilYHoras()
    {
        using var respuesta = await CrearReservaAsync(
            """{"espacio":"A","fecha":"2026-04-02T23:30:00-12:00","horaInicio":"00:00:00","horaFin":"01:00:00"}""");
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync());
        Assert.Equal("2026-04-02T00:00:00", json.RootElement.GetProperty("fecha").GetString());
        Assert.Equal("00:00:00", json.RootElement.GetProperty("horaInicio").GetString());
        Assert.Equal("01:00:00", json.RootElement.GetProperty("horaFin").GetString());
        Assert.Equal(DateTimeKind.Utc, json.RootElement.GetProperty("creadaEn").GetDateTime().Kind);
    }

    private async Task<HttpResponseMessage> CrearReservaAsync(string datos)
    {
        using var peticion = new HttpRequestMessage(HttpMethod.Post, "/api/reservas");
        peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _tokenAdmin);
        peticion.Content = new StringContent(datos, Encoding.UTF8, "application/json");
        return await _cliente.SendAsync(peticion);
    }

    private async Task<string> PrepararEvaluacionAsync()
    {
        var fecha = new DateTime(2026, 4, 2);
        var reserva = new Reserva
        {
            Id = Guid.NewGuid(),
            UsuarioId = _ana.Id,
            Espacio = "EXTERIOR",
            Fecha = fecha,
            HoraInicio = TimeSpan.FromMinutes(630),
            HoraFin = TimeSpan.FromHours(12),
            Estado = EstadoReserva.Confirmada
        };
        await _reservas.GuardarAsync(reserva);
        _clima.Resultado = ResultadoPronosticoClima.Exito(new PronosticoClima(
            "America/Santo_Domingo",
            [new(fecha.AddHours(10), 30), new(fecha.AddHours(11), 75)]));
        return $"/api/reservas/{reserva.Id}/evaluacion-climatica";
    }

    [Fact]
    [Trait("Categoria", "HTTP")]
    [Trait("Requerimiento", "RF-REP-01")]
    [Trait("Requerimiento", "RF-REP-03")]
    [Trait("Requerimiento", "RF-REP-04")]
    [Trait("Requerimiento", "RF-REP-05")]
    public async Task SolicitudesPorEstado_HttpReal_MarzoAbrilMayoYRoles()
    {
        var marzoAdmin = await GetAsync(
            "/api/reportes/solicitudes-por-estado?desde=2026-03-01&hasta=2026-03-31",
            _tokenAdmin);
        var abrilAdmin = await GetAsync(
            "/api/reportes/solicitudes-por-estado?desde=2026-04-01&hasta=2026-04-30",
            _tokenAdmin);
        var mayoAdmin = await GetAsync(
            "/api/reportes/solicitudes-por-estado?desde=2026-05-01&hasta=2026-05-31",
            _tokenAdmin);
        var marzoAna = await GetAsync(
            "/api/reportes/solicitudes-por-estado?desde=2026-03-01&hasta=2026-03-31",
            _tokenAna);
        var marzoBruno = await GetAsync(
            "/api/reportes/solicitudes-por-estado?desde=2026-03-01&hasta=2026-03-31",
            _tokenBruno);

        Assert.Equal(HttpStatusCode.OK, marzoAdmin.StatusCode);
        using var jsonMarzoAdmin = JsonDocument.Parse(await marzoAdmin.Content.ReadAsStringAsync());
        Assert.Equal(5, jsonMarzoAdmin.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(3, jsonMarzoAdmin.RootElement.GetProperty("grupos").GetArrayLength());

        Assert.Equal(HttpStatusCode.OK, abrilAdmin.StatusCode);
        using var jsonAbrilAdmin = JsonDocument.Parse(await abrilAdmin.Content.ReadAsStringAsync());
        Assert.Equal(2, jsonAbrilAdmin.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(2, jsonAbrilAdmin.RootElement.GetProperty("grupos").GetArrayLength());

        Assert.Equal(HttpStatusCode.OK, mayoAdmin.StatusCode);
        using var jsonMayoAdmin = JsonDocument.Parse(await mayoAdmin.Content.ReadAsStringAsync());
        Assert.Equal(0, jsonMayoAdmin.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(0, jsonMayoAdmin.RootElement.GetProperty("grupos").GetArrayLength());

        using var jsonMarzoAna = JsonDocument.Parse(await marzoAna.Content.ReadAsStringAsync());
        Assert.Equal(4, jsonMarzoAna.RootElement.GetProperty("total").GetInt32());

        using var jsonMarzoBruno = JsonDocument.Parse(await marzoBruno.Content.ReadAsStringAsync());
        Assert.Equal(1, jsonMarzoBruno.RootElement.GetProperty("total").GetInt32());
    }

    [Fact]
    [Trait("Categoria", "HTTP")]
    [Trait("Requerimiento", "RF-REP-02")]
    [Trait("Requerimiento", "RF-REP-03")]
    [Trait("Requerimiento", "RF-REP-04")]
    [Trait("Requerimiento", "RF-REP-05")]
    [Trait("Requerimiento", "RF-NEG-08")]
    public async Task ReservasPorEspacio_HttpReal_MarzoAbrilMayoYRoles()
    {
        var marzoAdmin = await GetAsync(
            "/api/reportes/reservas-por-espacio?desde=2026-03-01&hasta=2026-03-31",
            _tokenAdmin);
        var abrilAdmin = await GetAsync(
            "/api/reportes/reservas-por-espacio?desde=2026-04-01&hasta=2026-04-30",
            _tokenAdmin);
        var mayoAdmin = await GetAsync(
            "/api/reportes/reservas-por-espacio?desde=2026-05-01&hasta=2026-05-31",
            _tokenAdmin);
        var marzoAna = await GetAsync(
            "/api/reportes/reservas-por-espacio?desde=2026-03-01&hasta=2026-03-31",
            _tokenAna);
        var marzoBruno = await GetAsync(
            "/api/reportes/reservas-por-espacio?desde=2026-03-01&hasta=2026-03-31",
            _tokenBruno);

        Assert.Equal(HttpStatusCode.OK, marzoAdmin.StatusCode);
        using var jsonMarzoAdmin = JsonDocument.Parse(await marzoAdmin.Content.ReadAsStringAsync());
        Assert.Equal(4, jsonMarzoAdmin.RootElement.GetProperty("totalReservas").GetInt32());
        Assert.Equal(7.0m, jsonMarzoAdmin.RootElement.GetProperty("totalHoras").GetDecimal());
        Assert.Equal(2, jsonMarzoAdmin.RootElement.GetProperty("grupos").GetArrayLength());

        Assert.Equal(HttpStatusCode.OK, abrilAdmin.StatusCode);
        using var jsonAbrilAdmin = JsonDocument.Parse(await abrilAdmin.Content.ReadAsStringAsync());
        Assert.Equal(1, jsonAbrilAdmin.RootElement.GetProperty("totalReservas").GetInt32());
        Assert.Equal(2.0m, jsonAbrilAdmin.RootElement.GetProperty("totalHoras").GetDecimal());

        Assert.Equal(HttpStatusCode.OK, mayoAdmin.StatusCode);
        using var jsonMayoAdmin = JsonDocument.Parse(await mayoAdmin.Content.ReadAsStringAsync());
        Assert.Equal(0, jsonMayoAdmin.RootElement.GetProperty("totalReservas").GetInt32());
        Assert.Equal(0m, jsonMayoAdmin.RootElement.GetProperty("totalHoras").GetDecimal());
        Assert.Equal(0, jsonMayoAdmin.RootElement.GetProperty("grupos").GetArrayLength());

        using var jsonMarzoAna = JsonDocument.Parse(await marzoAna.Content.ReadAsStringAsync());
        Assert.Equal(2, jsonMarzoAna.RootElement.GetProperty("totalReservas").GetInt32());
        Assert.Equal(3.5m, jsonMarzoAna.RootElement.GetProperty("totalHoras").GetDecimal());
        Assert.Equal(
            "SALÓN A",
            Assert.Single(jsonMarzoAna.RootElement.GetProperty("grupos").EnumerateArray())
                .GetProperty("espacio").GetString());

        using var jsonMarzoBruno = JsonDocument.Parse(await marzoBruno.Content.ReadAsStringAsync());
        Assert.Equal(2, jsonMarzoBruno.RootElement.GetProperty("totalReservas").GetInt32());
        Assert.Equal(3.5m, jsonMarzoBruno.RootElement.GetProperty("totalHoras").GetDecimal());
        Assert.Equal(
            "CANCHA 1",
            Assert.Single(jsonMarzoBruno.RootElement.GetProperty("grupos").EnumerateArray())
                .GetProperty("espacio").GetString());
    }

    [Fact]
    [Trait("Categoria", "HTTP")]
    [Trait("Requerimiento", "RF-REP-04")]
    [Trait("Requerimiento", "RD-06")]
    public async Task Reportes_ParametrosDeClienteUsuarioIdOTodos_NoAmplianAlcanceDeEstandar()
    {
        // N-03: un Estándar que intenta inyectar usuarioId=bruno o todos=true
        // sigue recibiendo exclusivamente sus propios totales.
        var core = await GetAsync(
            $"/api/reportes/solicitudes-por-estado?desde=2026-03-01&hasta=2026-03-31&usuarioId={_bruno.Id}&todos=true",
            _tokenAna);
        var negocio = await GetAsync(
            $"/api/reportes/reservas-por-espacio?desde=2026-03-01&hasta=2026-03-31&usuarioId={_bruno.Id}&solicitanteId={_bruno.Id}&todos=true",
            _tokenAna);

        Assert.Equal(HttpStatusCode.OK, core.StatusCode);
        using var jsonCore = JsonDocument.Parse(await core.Content.ReadAsStringAsync());
        Assert.Equal(4, jsonCore.RootElement.GetProperty("total").GetInt32());

        Assert.Equal(HttpStatusCode.OK, negocio.StatusCode);
        using var jsonNegocio = JsonDocument.Parse(await negocio.Content.ReadAsStringAsync());
        Assert.Equal(2, jsonNegocio.RootElement.GetProperty("totalReservas").GetInt32());
        Assert.Equal(3.5m, jsonNegocio.RootElement.GetProperty("totalHoras").GetDecimal());
    }

    [Fact]
    [Trait("Categoria", "HTTP")]
    [Trait("Requerimiento", "RF-REP-04")]
    [Trait("Requerimiento", "RD-06")]
    public async Task Reportes_ConSesionAusenteDesconocidaVencidaOCerrada_Responden401()
    {
        var desconocida = "0123456789ABCDEF";
        var vencida = await AbrirSesionAsync(_ana, DateTime.UtcNow.AddMinutes(-1));
        var cerrada = await AbrirSesionAsync(_ana, DateTime.UtcNow.AddHours(1));
        await CerrarSesionAsync(cerrada);

        var rutas = new[]
        {
            "/api/reportes/solicitudes-por-estado?desde=2026-03-01&hasta=2026-03-31",
            "/api/reportes/reservas-por-espacio?desde=2026-03-01&hasta=2026-03-31"
        };

        foreach (var ruta in rutas)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(ruta, null)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(ruta, desconocida)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(ruta, vencida)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(ruta, cerrada)).StatusCode);
        }
    }

    [Theory]
    [Trait("Categoria", "HTTP")]
    [Trait("Requerimiento", "RF-REP-05")]
    [Trait("Requerimiento", "RD-07")]
    [InlineData("")]
    [InlineData("?desde=2026-03-01")]
    [InlineData("?hasta=2026-03-31")]
    [InlineData("?desde=2026-04-01&hasta=2026-03-31")]
    [InlineData("?desde=2026-03-01T00:00:00Z&hasta=2026-03-31")]
    [InlineData("?desde=no-es-fecha&hasta=2026-03-31")]
    public async Task Reportes_ConQueryDeFechasInvalida_Responden400(string query)
    {
        var core = await GetAsync($"/api/reportes/solicitudes-por-estado{query}", _tokenAna);
        var negocio = await GetAsync($"/api/reportes/reservas-por-espacio{query}", _tokenAna);

        Assert.Equal(HttpStatusCode.BadRequest, core.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, negocio.StatusCode);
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

    private async Task<Usuario> CrearUsuarioAsync(string nombre, Rol rol)
    {
        var usuario = new Usuario
        {
            Id = Guid.NewGuid(),
            Nombre = nombre,
            Correo = $"http-rep-{Guid.NewGuid():N}@itla.edu.do",
            ContraseñaHash = "no-verificada",
            Rol = rol,
            Activo = true
        };
        await _usuarios.AgregarAsync(usuario);
        return usuario;
    }

    private async Task<string> AbrirSesionAsync(
        Usuario usuario,
        DateTime? vencimiento = null)
    {
        var sesion = new Sesion
        {
            Id = Guid.NewGuid(),
            UsuarioId = usuario.Id,
            Token = Convert.ToHexString(Guid.NewGuid().ToByteArray()) +
                Convert.ToHexString(Guid.NewGuid().ToByteArray()),
            EmitidaEn = DateTime.UtcNow,
            VencimientoEn = vencimiento ?? DateTime.UtcNow.AddHours(1)
        };
        await _sesiones.GuardarAsync(sesion);
        return sesion.Token;
    }

    private async Task CerrarSesionAsync(string token)
    {
        var sesion = await _sesiones.ObtenerPorTokenAsync(token);
        Assert.NotNull(sesion);
        await _sesiones.EliminarAsync(sesion);
    }

    private Task<HttpResponseMessage> GetAsync(string ruta, string? token)
    {
        var solicitud = new HttpRequestMessage(HttpMethod.Get, ruta);
        if (token is not null)
        {
            solicitud.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return _cliente.SendAsync(solicitud);
    }
}
