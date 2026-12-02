using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using SistemaDeReservas.API.Autorizacion;
using SistemaDeReservas.API.Controllers;
using SistemaDeReservas.API.Models;
using SistemaDeReservas.Business.ControlAcceso;
using SistemaDeReservas.Core.Notifications;
using SistemaDeReservas.Core.Users;
using SistemaDeReservas.Infrastructure.Security;
using SistemaDeReservas.Tests.Fakes;

namespace SistemaDeReservas.Tests.API;

public class RestablecerContrasenaTests
{
    private const string Correo = "ana@itla.edu.do";
    private const string Contraseña = "Secreta123!";
    private const string ContraseñaNueva = "NuevaClave123";

    private readonly FakeUsuarioRepository _usuarios = new();
    private readonly FakeSesionRepository _sesiones = new();
    private readonly FakeTokenActivacionRepository _tokens = new();
    private readonly FakeCodigoRecuperacionRepository _codigos = new();
    private readonly FakeColaCorreosRepository _colaCorreos = new();
    private readonly FakeTransaccionOperaciones _transaccion = new();
    private readonly Pbkdf2PasswordHasher _hasher = new();
    private readonly RegistroUsuarioService _registro;
    private readonly ActivacionService _activacion;
    private readonly SesionService _sesion;
    private readonly RecuperacionContrasenaController _recuperacion;
    private readonly AdministracionUsuariosController _controller;
    private readonly AutorizacionRolFilter _filtro;

    public RestablecerContrasenaTests()
    {
        _registro = new RegistroUsuarioService(
            _usuarios, _hasher, _tokens, _colaCorreos, "https://reservas.itla.edu.do");
        _activacion = new ActivacionService(
            _usuarios, _tokens, _colaCorreos, "https://reservas.itla.edu.do");
        _sesion = new SesionService(new FakeTransaccionOperaciones(), _usuarios, _hasher, _sesiones);
        _recuperacion = new RecuperacionContrasenaController(
            new RecuperacionContrasenaService(
                new FakeTransaccionOperaciones(),
                _usuarios, _codigos, _colaCorreos, _hasher, _sesiones));
        _controller = new AdministracionUsuariosController(
            new CambioRolService(new FakeTransaccionOperaciones(), _usuarios),
            _sesion,
            new CambioEstadoService(new FakeTransaccionOperaciones(), _usuarios, _sesiones),
            new ListadoUsuariosService(_usuarios),
            new RestablecerContrasenaService(_transaccion, _usuarios, _codigos, _colaCorreos, _sesiones));
        _filtro = new AutorizacionRolFilter(_sesion);
    }

    [Fact]
    [Trait("Requerimiento", "RF-CA-13")]
    public async Task Admin_ForcedReset_EnqueuesCodeAndBlocksOldPassword()
    {
        var usuario = await RegistrarYActivarAsync(Correo);
        var administrador = await CrearUsuarioAsync(Rol.Administrador);

        var resultado = await _controller.PutContrasena(usuario.Id,
            $"Bearer {await AbrirSesionAsync(administrador)}", CancellationToken.None);

        Assert.IsType<OkObjectResult>(resultado);

        var codigo = Assert.Single(_codigos.Codigos);
        Assert.Equal(usuario.Id, codigo.UsuarioId);
        Assert.Null(codigo.UsadoEn);

        var correo = _colaCorreos.Correos[^1];
        Assert.Equal(Correo, correo.Destinatario);
        Assert.Equal(EstadoCorreo.Pendiente, correo.Estado);
        Assert.Contains(codigo.Codigo, correo.Cuerpo);

        var login = await _sesion.IniciarAsync(Correo, Contraseña);
        Assert.Equal(EstadoSesion.CredencialesInvalidas, login.Estado);
        var registro = Assert.Single(_transaccion.Historial);
        Assert.Equal(administrador.Id, registro.UsuarioId);
        Assert.Equal(usuario.Id, registro.EntidadId);
    }

    [Fact]
    [Trait("Requerimiento", "RF-CA-13")]
    [Trait("Requerimiento", "RD-11")]
    public async Task Forzar_DemoraEntreFases_ConservaVigenciaCompletaDelCodigo()
    {
        var usuario = await RegistrarYActivarAsync(Correo);
        var inicio = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
        var reloj = new FakeTimeProvider(inicio);
        var demora = TimeSpan.FromMinutes(RecuperacionContrasena.VigenciaCodigoMinutos + 1);
        var fases = 0;
        var transaccion = new FakeTransaccionOperaciones
        {
            AntesDeOperacionUsuario = () =>
            {
                if (++fases == 2)
                    reloj.Avanzar(demora);
            }
        };
        var servicio = new RestablecerContrasenaService(
            transaccion, _usuarios, _codigos, _colaCorreos, _sesiones, reloj);

        var resultado = await servicio.RestablecerAsync(Guid.NewGuid(), usuario.Id);

        Assert.Equal(EstadoRestablecimiento.CodigoEnviado, resultado.Estado);
        var codigo = Assert.Single(_codigos.Codigos);
        Assert.Equal(inicio.UtcDateTime, Assert.Single(transaccion.Historial).FechaUtc);
        Assert.Equal(reloj.GetUtcNow().UtcDateTime, codigo.EmitidoEn);
        Assert.Equal(codigo.EmitidoEn.AddMinutes(RecuperacionContrasena.VigenciaCodigoMinutos),
            codigo.VencimientoEn);
        Assert.Equal(codigo.EmitidoEn, _colaCorreos.Correos[^1].FechaCreacion);
    }

    [Fact]
    [Trait("Requerimiento", "RF-NOT-07")]
    [Trait("Requerimiento", "RF-CA-13")]
    public async Task Admin_ForcedReset_WithPreferenceDisabled_StillEnqueuesEmail()
    {
        var usuario = await RegistrarYActivarAsync(Correo);
        await _usuarios.ActualizarPreferenciaCorreoAsync(usuario.Id, false);
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var antes = _colaCorreos.Correos.Count;

        var resultado = await _controller.PutContrasena(usuario.Id,
            $"Bearer {await AbrirSesionAsync(administrador)}", CancellationToken.None);

        Assert.IsType<OkObjectResult>(resultado);
        Assert.False(usuario.RecibirCorreosNotificacion);
        Assert.Equal(antes + 1, _colaCorreos.Correos.Count);

        var correo = _colaCorreos.Correos[^1];
        Assert.Equal(Correo, correo.Destinatario);
        Assert.Equal(RecuperacionContrasena.AsuntoCorreo, correo.Asunto);
        Assert.Equal(EstadoCorreo.Pendiente, correo.Estado);
    }

    [Fact]
    [Trait("Requerimiento", "RF-CA-13")]
    public async Task Admin_ForcedReset_WithRedemption_OldStopsWorkingAndSessionsRejected()
    {
        var usuario = await RegistrarYActivarAsync(Correo);
        var sesion = await _sesion.IniciarAsync(Correo, Contraseña);
        var tokenAntes = sesion.Sesion!.Token;
        var administrador = await CrearUsuarioAsync(Rol.Administrador);

        var resultado = await _controller.PutContrasena(usuario.Id,
            $"Bearer {await AbrirSesionAsync(administrador)}", CancellationToken.None);
        Assert.IsType<OkObjectResult>(resultado);

        var codigo = Assert.Single(_codigos.Codigos).Codigo;
        var canje = await _recuperacion.Cambiar(
            new CambiarContrasenaRequest
            {
                Correo = Correo,
                Codigo = codigo,
                ContrasenaNueva = ContraseñaNueva
            },
            CancellationToken.None);
        Assert.IsType<OkObjectResult>(canje);

        var consulta = await _sesion.ConsultarUsuarioAsync($"Bearer {tokenAntes}");
        Assert.Equal(EstadoConsulta.Rechazado, consulta.Estado);

        var loginAnterior = await _sesion.IniciarAsync(Correo, Contraseña);
        Assert.Equal(EstadoSesion.CredencialesInvalidas, loginAnterior.Estado);

        var loginNueva = await _sesion.IniciarAsync(Correo, ContraseñaNueva);
        Assert.Equal(EstadoSesion.Abierta, loginNueva.Estado);
    }

    [Fact]
    [Trait("Requerimiento", "RF-CA-13")]
    public async Task PutContrasena_WithUnknownUser_ReturnsNotFound()
    {
        var administrador = await CrearUsuarioAsync(Rol.Administrador);

        var resultado = await _controller.PutContrasena(Guid.NewGuid(),
            $"Bearer {await AbrirSesionAsync(administrador)}", CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(resultado);
        Assert.Empty(_codigos.Codigos);
    }

    [Fact]
    [Trait("Requerimiento", "RF-CA-05")]
    public async Task EstandarUser_ResetsPassword_IsRejectedByServer()
    {
        await RegistrarYActivarAsync(Correo);
        var estandar = await CrearUsuarioAsync(Rol.Estandar);
        var token = await AbrirSesionAsync(estandar);
        var contexto = Contexto($"Bearer {token}", AccionRestablecer());

        await _filtro.OnAuthorizationAsync(contexto);

        var respuesta = Assert.IsType<ObjectResult>(contexto.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, respuesta.StatusCode);
        Assert.Empty(_codigos.Codigos);
    }

    private async Task<Usuario> RegistrarYActivarAsync(string correo)
    {
        await _registro.RegistrarAsync(
            new SolicitudRegistro("Ana Pérez", correo, Contraseña));
        await _activacion.ActivarAsync(Assert.Single(_tokens.Tokens).Token);
        return (await _usuarios.ObtenerPorCorreoAsync(correo))!;
    }

    private async Task<Usuario> CrearUsuarioAsync(Rol rol)
    {
        var usuario = new Usuario
        {
            Id = Guid.NewGuid(),
            Nombre = "Usuario de prueba",
            Correo = $"usuario-{Guid.NewGuid():N}@itla.edu.do",
            ContraseñaHash = "no-verificada",
            Rol = rol,
            Activo = true
        };
        await _usuarios.AgregarAsync(usuario);
        return usuario;
    }

    private async Task<string> AbrirSesionAsync(Usuario usuario)
    {
        var sesion = new Sesion
        {
            Id = Guid.NewGuid(),
            UsuarioId = usuario.Id,
            Token = Convert.ToHexString(Guid.NewGuid().ToByteArray()) +
                Convert.ToHexString(Guid.NewGuid().ToByteArray()),
            EmitidaEn = DateTime.UtcNow,
            VencimientoEn = DateTime.UtcNow.AddHours(1)
        };
        await _sesiones.GuardarAsync(sesion);
        return sesion.Token;
    }

    private static MethodInfo AccionRestablecer() =>
        typeof(AdministracionUsuariosController)
            .GetMethod(nameof(AdministracionUsuariosController.PutContrasena))!;

    private static AuthorizationFilterContext Contexto(string? autorizacion, MethodInfo accion)
    {
        var httpContext = new DefaultHttpContext();
        if (autorizacion is not null)
        {
            httpContext.Request.Headers["Authorization"] = autorizacion;
        }

        var descriptor = new ActionContext(
            httpContext,
            new RouteData(),
            new ControllerActionDescriptor { MethodInfo = accion });

        return new AuthorizationFilterContext(descriptor, new List<IFilterMetadata>());
    }
}
