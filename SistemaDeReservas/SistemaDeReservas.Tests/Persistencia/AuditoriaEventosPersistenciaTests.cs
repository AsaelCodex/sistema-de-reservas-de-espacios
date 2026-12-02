using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SistemaDeReservas.Business.ControlAcceso;
using SistemaDeReservas.Business.Documentos;
using SistemaDeReservas.Core.Audit;
using SistemaDeReservas.Core.Documents;
using SistemaDeReservas.Core.Users;
using SistemaDeReservas.Infrastructure.Data;
using SistemaDeReservas.Infrastructure.Repositories;
using SistemaDeReservas.Infrastructure.Security;
using SistemaDeReservas.Infrastructure.Storage;
using SistemaDeReservas.Tests.Fakes;

namespace SistemaDeReservas.Tests.Persistencia;

[Collection(ColeccionPersistencia.NombreColeccionPersistencia)]
[Trait("Categoria", "Persistencia")]
[Trait("Requerimiento", "RF-AUD-01")]
public sealed class AuditoriaEventosPersistenciaTests : BasePruebaPersistencia
{
    private static readonly Pbkdf2PasswordHasher Hasher = new();
    private const string InsercionHistorial = "INSERT INTO [HistorialAuditoria]";

    [LocalDbFact]
    [Trait("Requerimiento", "RF-AUD-03")]
    [Trait("Requerimiento", "RF-DOC-06")]
    public async Task Subir_ArchivoValido_AuditaMetadatosYRechazadaNoAgregaHistorial()
    {
        var usuario = await CrearUsuarioAsync();
        var almacen = new FakeAlmacenDocumentos();
        await using (var contexto = NuevoContexto())
        {
            var servicio = Subida(contexto, almacen);
            var actor = new ActorDocumento(usuario.Id, usuario.Rol);
            Assert.Equal(EstadoSubidaDocumento.DatosInvalidos,
                (await servicio.SubirAsync(actor, "../fuera.txt", "text/plain", Contenido())).Estado);
            Assert.Equal(EstadoSubidaDocumento.Subido,
                (await servicio.SubirAsync(actor, "acta.txt", "text/plain", Contenido())).Estado);
        }

        await using var lectura = NuevoContexto();
        var documento = await lectura.Documentos.SingleAsync();
        var registro = await lectura.HistorialAuditoria.SingleAsync();
        Verificar<Documento>(registro, usuario.Id, documento.Id, "SubirDocumento",
            new { Existe = false },
            new { Existe = true, NombreOriginal = "acta.txt", Tipo = "text/plain",
                TamanoBytes = 3, UsuarioId = usuario.Id, Eliminado = false });
        Assert.Equal(documento.FechaSubidaUtc, registro.FechaUtc);
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RF-AUD-03")]
    public async Task Eliminar_AdministradorAuditaComoActor_DeniegaAjenosYNoDuplica()
    {
        var usuario = await CrearUsuarioAsync();
        var ajeno = await CrearUsuarioAsync();
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var documento = await CrearDocumentoAsync(usuario);

        await using (var escritura = NuevoContexto())
        {
            var servicio = Eliminacion(escritura);
            Assert.Equal(EstadoEliminacionDocumento.PermisoDenegado,
                (await servicio.EliminarAsync(new(ajeno.Id, ajeno.Rol), documento.Id)).Estado);
            var actor = new ActorDocumento(administrador.Id, administrador.Rol);
            Assert.Equal(EstadoEliminacionDocumento.Eliminado,
                (await servicio.EliminarAsync(actor, documento.Id)).Estado);
            Assert.Equal(EstadoEliminacionDocumento.DocumentoNoEncontrado,
                (await servicio.EliminarAsync(actor, documento.Id)).Estado);
        }

        await using var lectura = NuevoContexto();
        var fila = await lectura.Documentos.SingleAsync();
        Assert.True(fila.Eliminado);
        var registro = await lectura.HistorialAuditoria.SingleAsync();
        Verificar<Documento>(registro, administrador.Id, documento.Id, "EliminarDocumento",
            new { Eliminado = false }, new
            {
                Eliminado = true, UsuarioId = usuario.Id, EliminadoEnUtc = registro.FechaUtc
            });
        Assert.Equal(fila.EliminadoEnUtc, registro.FechaUtc);
        Assert.Equal(documento.ContenidoId, fila.ContenidoId);
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RF-AUD-04")]
    public async Task CambiarRol_DosAdministradoresConLecturasPrevias_RegistroUnicoConElValorReal()
    {
        var objetivo = await CrearUsuarioAsync();
        var primero = await CrearUsuarioAsync(Rol.Administrador);
        var segundo = await CrearUsuarioAsync(Rol.Administrador);
        var desde = DateTime.UtcNow;
        await using (var a = NuevoContexto())
        await using (var b = NuevoContexto())
        {
            Assert.Equal(Rol.Estandar, (await a.Usuarios.SingleAsync(u => u.Id == objetivo.Id)).Rol);
            Assert.Equal(Rol.Estandar, (await b.Usuarios.SingleAsync(u => u.Id == objetivo.Id)).Rol);
            var resultados = await Task.WhenAll(
                RolService(a).CambiarRolAsync(primero.Id, objetivo.Id, "Administrador"),
                RolService(b).CambiarRolAsync(segundo.Id, objetivo.Id, "Administrador"));
            Assert.All(resultados, resultado => Assert.Equal(EstadoCambioRol.Actualizado, resultado.Estado));
        }

        await using var lectura = NuevoContexto();
        var registro = await lectura.HistorialAuditoria.SingleAsync();
        Assert.Contains(registro.UsuarioId, new[] { primero.Id, segundo.Id });
        Verificar<Usuario>(registro, registro.UsuarioId, objetivo.Id, "CambiarRol",
            new { Rol = "Estandar" }, new { Rol = "Administrador" });
        Assert.InRange(registro.FechaUtc, desde, DateTime.UtcNow);
        Assert.Equal(Rol.Administrador, (await lectura.Usuarios.FindAsync(objetivo.Id))!.Rol);
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RF-CA-20")]
    public async Task CambiarEstado_DesactivaYReactiva_AuditaSoloCambiosEInvalidaSesiones()
    {
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var (usuario, clave) = await CrearUsuarioConClaveAsync();
        var desde = DateTime.UtcNow;
        await using (var contexto = NuevoContexto())
        {
            Assert.Equal(EstadoSesion.Abierta, (await Login(contexto).IniciarAsync(usuario.Correo, clave)).Estado);
            var estado = EstadoService(contexto);
            Assert.Equal(EstadoCambioEstado.AutodesactivacionProhibida,
                (await estado.CambiarEstadoAsync(administrador.Id, administrador.Id, false)).Estado);
            foreach (var activo in new[] { false, false, true, true })
            {
                Assert.Equal(EstadoCambioEstado.Actualizado,
                    (await estado.CambiarEstadoAsync(administrador.Id, usuario.Id, activo)).Estado);
            }
        }

        await using var lectura = NuevoContexto();
        var registros = await lectura.HistorialAuditoria.ToListAsync();
        Assert.Equal(2, registros.Count);
        var baja = Assert.Single(registros, r => r.Accion == "DesactivarUsuario");
        var alta = Assert.Single(registros, r => r.Accion == "ReactivarUsuario");
        Verificar<Usuario>(baja, administrador.Id, usuario.Id, "DesactivarUsuario",
            new { Activo = true }, new { Activo = false });
        Verificar<Usuario>(alta, administrador.Id, usuario.Id, "ReactivarUsuario",
            new { Activo = false }, new { Activo = true });
        Assert.InRange(baja.FechaUtc, desde, alta.FechaUtc);
        Assert.InRange(alta.FechaUtc, baja.FechaUtc, DateTime.UtcNow);
        Assert.True((await lectura.Usuarios.FindAsync(usuario.Id))!.Activo);
        Assert.Empty(await lectura.Sesiones.ToListAsync());
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RF-AUD-05")]
    public async Task Recuperar_CanjePropio_AuditaSoloConfirmacionValida()
    {
        var (usuario, clave) = await CrearUsuarioConClaveAsync();
        var nueva = GenerarClave();
        await using (var contexto = NuevoContexto())
        {
            Assert.Equal(EstadoSesion.Abierta, (await Login(contexto).IniciarAsync(usuario.Correo, clave)).Estado);
            var servicio = Recuperacion(contexto);
            await servicio.IniciarAsync(usuario.Correo);
            var codigo = await contexto.CodigosRecuperacion.SingleAsync();
            var invalido = codigo.Codigo == "000000" ? "000001" : "000000";
            Assert.Equal(EstadoCambioContrasena.CodigoInvalido,
                (await servicio.CambiarContrasenaAsync(usuario.Correo, invalido, nueva)).Estado);
            codigo.VencimientoEn = DateTime.UtcNow.AddMinutes(-1);
            await contexto.SaveChangesAsync();
            Assert.Equal(EstadoCambioContrasena.CodigoVencido,
                (await servicio.CambiarContrasenaAsync(usuario.Correo, codigo.Codigo, nueva)).Estado);
            Assert.Empty(await contexto.HistorialAuditoria.ToListAsync());
            await servicio.IniciarAsync(usuario.Correo);
            codigo = await contexto.CodigosRecuperacion.SingleAsync();
            Assert.Equal(EstadoCambioContrasena.DatosInvalidos,
                (await servicio.CambiarContrasenaAsync(usuario.Correo, codigo.Codigo, clave)).Estado);
            await VerificarCanjePendienteAsync(usuario.Id, codigo.Id, forzado: false);
            Assert.Equal(EstadoCambioContrasena.Cambiado,
                (await servicio.CambiarContrasenaAsync(usuario.Correo, codigo.Codigo, nueva)).Estado);
            Assert.Equal(EstadoCambioContrasena.CodigoYaUsado,
                (await servicio.CambiarContrasenaAsync(usuario.Correo, codigo.Codigo, nueva)).Estado);
        }

        await using var lectura = NuevoContexto();
        var registro = await lectura.HistorialAuditoria.SingleAsync();
        Verificar<Usuario>(registro, usuario.Id, usuario.Id, "RecuperarContrasena",
            new { Origen = "Usuario", Credencial = "Vigente" },
            new { Origen = "Usuario", Credencial = "Reemplazada" });
        Assert.Equal((await lectura.CodigosRecuperacion.SingleAsync()).UsadoEn, registro.FechaUtc);
        Assert.Empty(await lectura.Sesiones.ToListAsync());
        Assert.Equal(EstadoSesion.CredencialesInvalidas, (await Login(lectura).IniciarAsync(usuario.Correo, clave)).Estado);
        Assert.Equal(EstadoSesion.Abierta, (await Login(lectura).IniciarAsync(usuario.Correo, nueva)).Estado);
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RF-AUD-05")]
    [Trait("Requerimiento", "RF-CA-13")]
    public async Task Forzar_SinEntrega_BloqueaIngresoYLaRenovacionDeCodigoConservaOrigen()
    {
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var (usuario, clave) = await CrearUsuarioConClaveAsync();
        await using (var contexto = NuevoContexto())
        {
            Assert.Equal(EstadoSesion.Abierta, (await Login(contexto).IniciarAsync(usuario.Correo, clave)).Estado);
            Assert.Equal(EstadoRestablecimiento.CodigoEnviado,
                (await Forzado(contexto).RestablecerAsync(administrador.Id, usuario.Id)).Estado);
        }

        var nueva = GenerarClave();
        await using (var contexto = NuevoContexto())
        {
            var registro = await contexto.HistorialAuditoria.SingleAsync();
            Verificar<Usuario>(registro, administrador.Id, usuario.Id, "ForzarRestablecimiento",
                new { Origen = "Administrador", Credencial = "Vigente" },
                new { Origen = "Administrador", Credencial = "Bloqueada" });
            var correo = await contexto.CorreosEnCola.SingleAsync();
            Assert.Equal("Pendiente", correo.Estado.ToString());
            Assert.Null(correo.FechaEnvio);
            var codigoForzado = await contexto.CodigosRecuperacion.SingleAsync();
            Assert.Equal(codigoForzado.EmitidoEn, correo.FechaCreacion);
            Assert.Equal(codigoForzado.EmitidoEn.AddMinutes(RecuperacionContrasena.VigenciaCodigoMinutos),
                codigoForzado.VencimientoEn);
            Assert.Empty(await contexto.Sesiones.ToListAsync());
            Assert.Equal(EstadoSesion.CredencialesInvalidas, (await Login(contexto).IniciarAsync(usuario.Correo, clave)).Estado);

            var servicio = Recuperacion(contexto);
            await servicio.IniciarAsync(usuario.Correo);
            var codigo = await contexto.CodigosRecuperacion.SingleAsync();
            Assert.Equal(EstadoCambioContrasena.DatosInvalidos,
                (await servicio.CambiarContrasenaAsync(usuario.Correo, codigo.Codigo, clave)).Estado);
            await VerificarCanjePendienteAsync(usuario.Id, codigo.Id, forzado: true);
            Assert.Equal(EstadoSesion.CredencialesInvalidas,
                (await Login(contexto).IniciarAsync(usuario.Correo, clave)).Estado);
            Assert.Equal(EstadoCambioContrasena.Cambiado,
                (await servicio.CambiarContrasenaAsync(usuario.Correo, codigo.Codigo, nueva)).Estado);
        }

        await using var lectura = NuevoContexto();
        var registros = await lectura.HistorialAuditoria.ToListAsync();
        Assert.Equal(2, registros.Count);
        var finalizacion = Assert.Single(registros, r => r.Accion == "CompletarRestablecimientoForzado");
        Verificar<Usuario>(finalizacion, usuario.Id, usuario.Id, "CompletarRestablecimientoForzado",
            new { Origen = "Administrador", Credencial = "Bloqueada" },
            new { Origen = "Administrador", Credencial = "Reemplazada" });
        Assert.Equal((await lectura.CodigosRecuperacion.SingleAsync()).UsadoEn, finalizacion.FechaUtc);
        Assert.False((await lectura.Usuarios.FindAsync(usuario.Id))!.RestablecimientoForzadoPendiente);
        Assert.Equal(EstadoSesion.CredencialesInvalidas,
            (await Login(lectura).IniciarAsync(usuario.Correo, clave)).Estado);
        Assert.Equal(EstadoSesion.Abierta, (await Login(lectura).IniciarAsync(usuario.Correo, nueva)).Estado);
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RF-CA-22")]
    public async Task CambiarPropia_ConClaveActual_NoRegistraRestablecimiento()
    {
        var (usuario, clave) = await CrearUsuarioConClaveAsync();
        await using var contexto = NuevoContexto();
        var servicio = new CambioContrasenaPropiaService(new TransaccionOperaciones(contexto),
            new UsuarioRepository(contexto), Hasher, new SesionRepository(contexto));
        Assert.Equal(EstadoCambioContrasenaPropia.Cambiado,
            (await servicio.CambiarAsync(usuario.Id, clave, GenerarClave())).Estado);
        Assert.Empty(await contexto.HistorialAuditoria.ToListAsync());
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RF-DOC-06")]
    public async Task Subir_FallaAuditoria_RevierteFilaYCompensaArchivoFisico()
    {
        var usuario = await CrearUsuarioAsync();
        using var directorio = new DirectorioDocumentos();
        var interceptor = new FalloEnEscrituraInterceptor(InsercionHistorial);
        await using (var contexto = ConFallo(interceptor))
        {
            var servicio = Subida(contexto, new AlmacenArchivosDocumentos(directorio.Ruta));
            var resultado = await servicio.SubirAsync(new(usuario.Id, usuario.Rol), "acta.txt", "text/plain", Contenido());
            Assert.Equal(EstadoSubidaDocumento.ErrorPersistencia, resultado.Estado);
        }

        VerificarFallo(interceptor, "INSERT INTO [Documentos]");
        Assert.True(Directory.Exists(directorio.Ruta));
        Assert.Empty(Directory.EnumerateFiles(directorio.Ruta));
        await using var lectura = NuevoContexto();
        Assert.Empty(await lectura.Documentos.ToListAsync());
        Assert.Empty(await lectura.HistorialAuditoria.ToListAsync());
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RF-DOC-06")]
    public async Task Eliminar_FallaAuditoria_RevierteLaMarcaDeEliminacion()
    {
        var usuario = await CrearUsuarioAsync();
        var documento = await CrearDocumentoAsync(usuario);
        var interceptor = new FalloEnEscrituraInterceptor(InsercionHistorial);
        await using (var contexto = ConFallo(interceptor))
        {
            Assert.Equal(EstadoEliminacionDocumento.ErrorPersistencia,
                (await Eliminacion(contexto).EliminarAsync(new(usuario.Id, usuario.Rol), documento.Id)).Estado);
        }

        VerificarFallo(interceptor, "UPDATE [Documentos]");
        await using var lectura = NuevoContexto();
        var fila = await lectura.Documentos.SingleAsync();
        Assert.False(fila.Eliminado);
        Assert.Null(fila.EliminadoEnUtc);
        Assert.Empty(await lectura.HistorialAuditoria.ToListAsync());
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RF-AUD-04")]
    public async Task CambiarRol_FallaAuditoria_RevierteElRol()
    {
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var usuario = await CrearUsuarioAsync();
        var interceptor = new FalloEnEscrituraInterceptor(InsercionHistorial);
        await using (var contexto = ConFallo(interceptor))
        {
            await Assert.ThrowsAsync<DbUpdateException>(() =>
                RolService(contexto).CambiarRolAsync(administrador.Id, usuario.Id, "Administrador"));
        }

        VerificarFallo(interceptor, "UPDATE [Usuarios]");
        await using var lectura = NuevoContexto();
        Assert.Equal(Rol.Estandar, (await lectura.Usuarios.FindAsync(usuario.Id))!.Rol);
        Assert.Empty(await lectura.HistorialAuditoria.ToListAsync());
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RF-CA-20")]
    public async Task Desactivar_FallaAuditoria_RevierteEstadoYConservaSesion()
    {
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var (usuario, clave) = await CrearUsuarioConClaveAsync();
        var interceptor = new FalloEnEscrituraInterceptor(InsercionHistorial);
        await using (var contexto = ConFallo(interceptor))
        {
            Assert.Equal(EstadoSesion.Abierta, (await Login(contexto).IniciarAsync(usuario.Correo, clave)).Estado);
            await Assert.ThrowsAsync<DbUpdateException>(() =>
                EstadoService(contexto).CambiarEstadoAsync(administrador.Id, usuario.Id, false));
        }

        VerificarFallo(interceptor, "UPDATE [Usuarios]", "DELETE FROM [Sesiones]");
        await using var lectura = NuevoContexto();
        Assert.True((await lectura.Usuarios.FindAsync(usuario.Id))!.Activo);
        Assert.Single(await lectura.Sesiones.ToListAsync());
        Assert.Empty(await lectura.HistorialAuditoria.ToListAsync());
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RF-AUD-05")]
    public async Task Recuperar_FallaAuditoria_RevierteCredencialConsumoYSesion()
    {
        var (usuario, clave) = await CrearUsuarioConClaveAsync();
        var interceptor = new FalloEnEscrituraInterceptor(InsercionHistorial);
        var nueva = GenerarClave();
        await using (var contexto = ConFallo(interceptor))
        {
            Assert.Equal(EstadoSesion.Abierta, (await Login(contexto).IniciarAsync(usuario.Correo, clave)).Estado);
            var servicio = Recuperacion(contexto);
            await servicio.IniciarAsync(usuario.Correo);
            var codigo = await contexto.CodigosRecuperacion.SingleAsync();
            await Assert.ThrowsAsync<DbUpdateException>(() =>
                servicio.CambiarContrasenaAsync(usuario.Correo, codigo.Codigo, nueva));
        }

        VerificarFallo(interceptor, "UPDATE [Usuarios]", "UPDATE [CodigosRecuperacion]", "DELETE FROM [Sesiones]");
        await using var lectura = NuevoContexto();
        Assert.Single(await lectura.Sesiones.ToListAsync());
        Assert.Null((await lectura.CodigosRecuperacion.SingleAsync()).UsadoEn);
        Assert.Empty(await lectura.HistorialAuditoria.ToListAsync());
        var persistido = (await lectura.Usuarios.FindAsync(usuario.Id))!;
        Assert.True(Hasher.Verificar(clave, persistido.ContraseñaHash));
        Assert.False(Hasher.Verificar(nueva, persistido.ContraseñaHash));
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RF-CA-13")]
    public async Task Forzar_FallaEncolado_ConservaBloqueoRevocacionYAuditoria()
    {
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var (usuario, clave) = await CrearUsuarioConClaveAsync();
        var interceptor = new FalloEnEscrituraInterceptor("INSERT INTO [CorreosEnCola]");
        Exception? error;
        string? mensaje = null;
        await using (var contexto = ConFallo(interceptor))
        {
            Assert.Equal(EstadoSesion.Abierta, (await Login(contexto).IniciarAsync(usuario.Correo, clave)).Estado);
            error = await Record.ExceptionAsync(async () =>
            {
                mensaje = (await Forzado(contexto).RestablecerAsync(administrador.Id, usuario.Id)).Mensaje;
            });
        }

        Assert.Equal(1, interceptor.FallosInducidos);
        await using var lectura = NuevoContexto();
        Assert.True((await lectura.Usuarios.FindAsync(usuario.Id))!.RestablecimientoForzadoPendiente);
        Assert.Empty(await lectura.Sesiones.ToListAsync());
        Assert.Equal("ForzarRestablecimiento", (await lectura.HistorialAuditoria.SingleAsync()).Accion);
        Assert.Empty(await lectura.CodigosRecuperacion.ToListAsync());
        Assert.Empty(await lectura.CorreosEnCola.ToListAsync());
        Assert.Null(error);
        Assert.Contains("no se pudo encolar", mensaje!, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(EstadoRecuperacion.Iniciado, (await Recuperacion(lectura).IniciarAsync(usuario.Correo)).Estado);
        var codigo = await lectura.CodigosRecuperacion.SingleAsync();
        Assert.Equal(EstadoCambioContrasena.Cambiado,
            (await Recuperacion(lectura).CambiarContrasenaAsync(usuario.Correo, codigo.Codigo, GenerarClave())).Estado);
    }

    [LocalDbFact]
    [Trait("Requerimiento", "RF-CA-13")]
    public async Task Forzar_FallaAuditoria_RevierteBloqueoColaCodigoYSesion()
    {
        var administrador = await CrearUsuarioAsync(Rol.Administrador);
        var (usuario, clave) = await CrearUsuarioConClaveAsync();
        var interceptor = new FalloEnEscrituraInterceptor(InsercionHistorial);
        await using (var contexto = ConFallo(interceptor))
        {
            Assert.Equal(EstadoSesion.Abierta, (await Login(contexto).IniciarAsync(usuario.Correo, clave)).Estado);
            await Assert.ThrowsAsync<DbUpdateException>(() =>
                Forzado(contexto).RestablecerAsync(administrador.Id, usuario.Id));
        }

        VerificarFallo(interceptor, "UPDATE [Usuarios]", "DELETE FROM [Sesiones]");
        Assert.DoesNotContain(interceptor.Ejecutados,
            comando => comando.Texto.Contains("INSERT INTO [CodigosRecuperacion]", StringComparison.Ordinal));
        Assert.DoesNotContain(interceptor.Ejecutados,
            comando => comando.Texto.Contains("INSERT INTO [CorreosEnCola]", StringComparison.Ordinal));
        await using var lectura = NuevoContexto();
        Assert.False((await lectura.Usuarios.FindAsync(usuario.Id))!.RestablecimientoForzadoPendiente);
        Assert.Single(await lectura.Sesiones.ToListAsync());
        Assert.Empty(await lectura.CodigosRecuperacion.ToListAsync());
        Assert.Empty(await lectura.CorreosEnCola.ToListAsync());
        Assert.Empty(await lectura.HistorialAuditoria.ToListAsync());
        Assert.Equal(EstadoSesion.Abierta, (await Login(lectura).IniciarAsync(usuario.Correo, clave)).Estado);
    }

    private async Task VerificarCanjePendienteAsync(Guid usuarioId, Guid codigoId, bool forzado)
    {
        await using var lectura = NuevoContexto();
        var codigo = await lectura.CodigosRecuperacion.SingleAsync(c => c.Id == codigoId);
        Assert.Null(codigo.UsadoEn);
        Assert.Equal(0, codigo.Intentos);
        var usuario = await lectura.Usuarios.SingleAsync(u => u.Id == usuarioId);
        Assert.Equal(forzado, usuario.RestablecimientoForzadoPendiente);
        var historial = await lectura.HistorialAuditoria.ToListAsync();
        if (forzado)
        {
            Assert.Equal("ForzarRestablecimiento", Assert.Single(historial).Accion);
        }
        else
        {
            Assert.Empty(historial);
        }
    }

    private static void Verificar<TEntidad>(RegistroAuditoria registro, Guid actorId, Guid entidadId,
        string accion, object anterior, object nuevo)
    {
        Assert.NotEqual(Guid.Empty, registro.Id);
        Assert.Equal(actorId, registro.UsuarioId);
        Assert.Equal(accion, registro.Accion);
        Assert.Equal(typeof(TEntidad).Name, registro.TipoEntidad);
        Assert.Equal(entidadId, registro.EntidadId);
        Assert.Equal(DateTimeKind.Utc, registro.FechaUtc.Kind);
        // La igualdad exacta impide que se agreguen campos con secretos en las instantáneas.
        Assert.True(JsonSerializer.Serialize(anterior) == registro.ValorAnterior, "Valor anterior inesperado.");
        Assert.True(JsonSerializer.Serialize(nuevo) == registro.ValorNuevo, "Valor nuevo inesperado.");
    }

    private static void VerificarFallo(FalloEnEscrituraInterceptor interceptor, params string[] escrituras)
    {
        Assert.Equal(1, interceptor.FallosInducidos);
        var fallo = Assert.IsType<ComandoRegistrado>(interceptor.ComandoFallido);
        Assert.True(fallo.EnTransaccion);
        foreach (var escritura in escrituras)
        {
            Assert.Contains(interceptor.Ejecutados, comando => comando.EnTransaccion &&
                comando.Orden < fallo.Orden && comando.Texto.Contains(escritura, StringComparison.Ordinal));
        }
    }

    private AppDbContext ConFallo(FalloEnEscrituraInterceptor interceptor) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(CadenaConexion, sql => sql.MaxBatchSize(1))
            .AddInterceptors(interceptor).Options);

    private async Task<Documento> CrearDocumentoAsync(Usuario propietario)
    {
        await using var contexto = NuevoContexto();
        var documento = new Documento
        {
            Id = Guid.NewGuid(), NombreOriginal = "acta.txt", Tipo = "text/plain", TamanoBytes = 3,
            FechaSubidaUtc = DateTime.UtcNow, UsuarioId = propietario.Id, ContenidoId = Guid.NewGuid().ToString("N")
        };
        await new DocumentoRepository(contexto).GuardarAsync(documento);
        return documento;
    }

    private async Task<(Usuario Usuario, string Clave)> CrearUsuarioConClaveAsync()
    {
        var usuario = await CrearUsuarioAsync();
        var clave = GenerarClave();
        usuario.ContraseñaHash = Hasher.Hash(clave);
        await using var contexto = NuevoContexto();
        await new UsuarioRepository(contexto).ActualizarAsync(usuario);
        return (usuario, clave);
    }

    private static string GenerarClave() => $"aA1!{Guid.NewGuid():N}";
    private static MemoryStream Contenido() => new("abc"u8.ToArray());

    private static SubirDocumentoService Subida(AppDbContext c, IAlmacenDocumentos almacen) =>
        new(new TransaccionOperaciones(c), new DocumentoRepository(c), almacen);
    private static EliminarDocumentoService Eliminacion(AppDbContext c) =>
        new(new TransaccionOperaciones(c), new DocumentoRepository(c));
    private static CambioRolService RolService(AppDbContext c) =>
        new(new TransaccionOperaciones(c), new UsuarioRepository(c));
    private static CambioEstadoService EstadoService(AppDbContext c) =>
        new(new TransaccionOperaciones(c), new UsuarioRepository(c), new SesionRepository(c));
    private static SesionService Login(AppDbContext c) =>
        new(new TransaccionOperaciones(c), new UsuarioRepository(c), Hasher, new SesionRepository(c));
    private static RecuperacionContrasenaService Recuperacion(AppDbContext c) =>
        new(new TransaccionOperaciones(c), new UsuarioRepository(c), new CodigoRecuperacionRepository(c),
            new ColaCorreosRepository(c), Hasher, new SesionRepository(c));
    private static RestablecerContrasenaService Forzado(AppDbContext c) =>
        new(new TransaccionOperaciones(c), new UsuarioRepository(c), new CodigoRecuperacionRepository(c),
            new ColaCorreosRepository(c), new SesionRepository(c));

    private sealed class DirectorioDocumentos : IDisposable
    {
        public string Ruta { get; } = Directory.CreateTempSubdirectory("A4-02-documentos-").FullName;

        public void Dispose() => Directory.Delete(Ruta, recursive: false);
    }
}
