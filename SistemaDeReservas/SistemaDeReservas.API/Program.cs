using SistemaDeReservas.Core.Audit;
using SistemaDeReservas.Business.Auditoria;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging.Abstractions;
using SistemaDeReservas.API.Autorizacion;
using SistemaDeReservas.API.Startup;
using SistemaDeReservas.API.Workers;
using SistemaDeReservas.Business.ControlAcceso;
using SistemaDeReservas.Business.Documentos;
using SistemaDeReservas.Business.GestionPermisos;
using SistemaDeReservas.Business.Notificaciones;
using SistemaDeReservas.Business.Reportes;
using SistemaDeReservas.Core.Documents;
using SistemaDeReservas.Core.Notifications;
using SistemaDeReservas.Core.Permissions;
using SistemaDeReservas.Core.Users;
using SistemaDeReservas.Infrastructure.Data;
using SistemaDeReservas.Infrastructure.Email;
using SistemaDeReservas.Infrastructure.Repositories;
using SistemaDeReservas.Infrastructure.Security;
using SistemaDeReservas.Infrastructure.Storage;

var builder = WebApplication.CreateBuilder(args);

var connectionString =
    Environment.GetEnvironmentVariable("DB_CONNECTION_STRING");

if (string.IsNullOrEmpty(connectionString))
{
    throw new InvalidOperationException(
        "DB_CONNECTION_STRING environment variable is not set");
}

var publicBaseUrl = builder.Configuration["App:PublicBaseUrl"];
if (string.IsNullOrEmpty(publicBaseUrl))
{
    throw new InvalidOperationException(
        "App:PublicBaseUrl configuration is not set");
}

// RF-DOC-01 y RF-DOC-05: límite y ruta de almacenamiento explícitos y
// configurables. En contenedor, Documentos__DirectorioAlmacenamiento apunta al
// volumen persistente.
var limiteDocumentos =
    builder.Configuration.GetValue<long?>("Documentos:TamanioMaximoBytes") ??
    SubirDocumentoService.LimitePredeterminadoBytes;
if (limiteDocumentos <= 0)
{
    throw new InvalidOperationException(
        "Documentos:TamanioMaximoBytes must be greater than zero");
}

// El cuerpo multipart incluye límites, cabeceras y nombre del archivo además
// del contenido. El límite del archivo lo aplica el servicio; el de la
// solicitud debe ser mayor para no rechazar archivos válidos cercanos al
// máximo (P4-DOC-01).
var margenSolicitudDocumentos =
    builder.Configuration.GetValue<long?>("Documentos:MargenSolicitudBytes") ??
    1024 * 1024;
if (margenSolicitudDocumentos < 0 ||
    limiteDocumentos > long.MaxValue - margenSolicitudDocumentos)
{
    throw new InvalidOperationException(
        "Documentos:MargenSolicitudBytes must be zero or greater and keep " +
        "the request limit within range");
}

var limiteSolicitudDocumentos =
    limiteDocumentos + margenSolicitudDocumentos;

var directorioDocumentos =
    builder.Configuration["Documentos:DirectorioAlmacenamiento"] ??
    "documentos-almacenados";
var rutaDocumentos = Path.GetFullPath(
    Path.Combine(builder.Environment.ContentRootPath, directorioDocumentos));
var rutaWwwRoot = Path.GetFullPath(
    Path.Combine(builder.Environment.ContentRootPath, "wwwroot"));
if (EstaDentroDe(rutaDocumentos, rutaWwwRoot))
{
    throw new InvalidOperationException(
        "Documentos:DirectorioAlmacenamiento must be outside wwwroot");
}

// RF-NOT-13 y RD-07: validar la configuración SMTP al iniciar; sin
// CorreoSmtp:Host se conserva el respaldo a archivos .eml.
var configuracionCorreo = ConfiguracionCorreoSmtp.LeerYValidar(builder.Configuration);

// Add services to the container.
builder.Services.AddSingleton<DiagnosticoSql>();
// EF registra texto de comandos y objetos Exception incluso sin datos sensibles habilitados.
builder.Services.AddDbContext<AppDbContext>((servicios, options) =>
    options.UseSqlServer(connectionString)
        .UseLoggerFactory(NullLoggerFactory.Instance)
        .AddInterceptors(servicios.GetRequiredService<DiagnosticoSql>()));
builder.Services.Configure<FormOptions>(options =>
    options.MultipartBodyLengthLimit = limiteSolicitudDocumentos);
builder.WebHost.ConfigureKestrel(options =>
    options.Limits.MaxRequestBodySize = limiteSolicitudDocumentos);
builder.Services.AddControllers(options =>
{
    options.Filters.Add(new TypeFilterAttribute(typeof(AutorizacionRolFilter)));
}).AddJsonOptions(options => options.AllowInputFormatterExceptionMessages = false);
builder.Services.AddScoped<IUsuarioRepository, UsuarioRepository>();
builder.Services.AddScoped<ITransaccionOperaciones, TransaccionOperaciones>();
builder.Services.AddScoped<IConsultaHistorialAuditoria, ConsultaHistorialAuditoria>();
builder.Services.AddScoped<ConsultaHistorialAuditoriaService>();
builder.Services.AddScoped<IPasswordHasher, Pbkdf2PasswordHasher>();
builder.Services.AddScoped<ITokenActivacionRepository, TokenActivacionRepository>();
builder.Services.AddScoped<IColaCorreosRepository, ColaCorreosRepository>();
builder.Services.AddScoped<ISesionRepository, SesionRepository>();
builder.Services.AddScoped<ICodigoRecuperacionRepository, CodigoRecuperacionRepository>();
builder.Services.AddScoped<ISolicitudPermisoRepository, SolicitudPermisoRepository>();
builder.Services.AddScoped<IPermisoOtorgadoRepository, PermisoOtorgadoRepository>();
builder.Services.AddScoped<IDocumentoRepository, DocumentoRepository>();
builder.Services.AddScoped<INotificacionRepository, NotificacionRepository>();
builder.Services.AddSingleton<IAlmacenDocumentos>(
    _ => new AlmacenArchivosDocumentos(rutaDocumentos));
builder.Services.AddSingleton<IEnvioCorreo>(sp =>
    configuracionCorreo.CrearEnvioCorreo(
        sp.GetRequiredService<ILoggerFactory>()));
builder.Services.AddScoped(sp => new RegistroUsuarioService(
    sp.GetRequiredService<IUsuarioRepository>(),
    sp.GetRequiredService<IPasswordHasher>(),
    sp.GetRequiredService<ITokenActivacionRepository>(),
    sp.GetRequiredService<IColaCorreosRepository>(),
    publicBaseUrl));
builder.Services.AddScoped(sp => new ActivacionService(
    sp.GetRequiredService<IUsuarioRepository>(),
    sp.GetRequiredService<ITokenActivacionRepository>(),
    sp.GetRequiredService<IColaCorreosRepository>(),
    publicBaseUrl));
builder.Services.AddScoped<SesionService>();
builder.Services.AddScoped<CambioRolService>();
builder.Services.AddScoped<CambioEstadoService>();
builder.Services.AddScoped<ListadoUsuariosService>();
builder.Services.AddScoped<RestablecerContrasenaService>();
builder.Services.AddScoped<RecuperacionContrasenaService>();
builder.Services.AddScoped<CambioContrasenaPropiaService>();
builder.Services.AddScoped<AdministradorInicialService>();
builder.Services.AddScoped<ListadoCorreosService>();
builder.Services.AddScoped<ListadoNotificacionesService>();
builder.Services.AddScoped<MarcarNotificacionLeidaService>();
builder.Services.AddScoped<PreferenciaNotificacionesService>();
builder.Services.AddScoped<NotificacionesEventoService>();
builder.Services.AddScoped<CrearSolicitudPermisoService>();
builder.Services.AddScoped<ListadoSolicitudesService>();
builder.Services.AddScoped<ResolucionSolicitudService>();
builder.Services.AddScoped<AutorizacionPermisosService>();
builder.Services.AddScoped<SolicitudesPorEstadoService>();
builder.Services.AddScoped<SubirDocumentoService>(sp =>
    new SubirDocumentoService(
        sp.GetRequiredService<ITransaccionOperaciones>(),
        sp.GetRequiredService<IDocumentoRepository>(),
        sp.GetRequiredService<IAlmacenDocumentos>(),
        limiteDocumentos,
        sp.GetRequiredService<ILogger<SubirDocumentoService>>()));
builder.Services.AddScoped<ListadoDocumentosService>();
builder.Services.AddScoped<DescargarDocumentoService>();
builder.Services.AddScoped<EliminarDocumentoService>();

Composicion.AgregarModuloDominio(builder);

builder.Services.AddScoped<ProcesadorColaCorreos>();
builder.Services.AddHostedService<ColaCorreosWorker>();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();

// RD-08: una excepción de infraestructura tiene la misma respuesta pública
// en cualquier entorno. El diagnóstico de la petición no incluye su excepción.
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    SuppressDiagnosticsCallback = _ => true,
    ExceptionHandler = async contexto =>
    {
        app.Logger.LogError("Falló una solicitud. Identificador: {Id}.", contexto.TraceIdentifier);
        contexto.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await contexto.Response.WriteAsJsonAsync(new { mensaje = "No fue posible completar la operación." });
    }
});

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (builder.Configuration.GetValue("App:RedirigirHttps", true))
{
    app.UseHttpsRedirection();
}

app.UseAuthorization();

app.MapControllers();

// Debe completarse antes de atender operaciones y antes de que el worker de
// correos consulte las tablas. Un fallo definitivo impide el arranque.
await app.InicializarAsync();

app.Run();

/// <summary>
/// Comprueba que <paramref name="ruta"/> esté dentro de
/// <paramref name="directorio"/> (o sea el mismo directorio).
/// </summary>
static bool EstaDentroDe(string ruta, string directorio)
{
    var relativa = Path.GetRelativePath(directorio, ruta);
    return relativa == "." ||
        (!Path.IsPathRooted(relativa) &&
         relativa != ".." &&
         !relativa.StartsWith(
             ".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
         !relativa.StartsWith(
             ".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal));
}

/// <summary>Punto de entrada expuesto a las pruebas HTTP de integración.</summary>
public partial class Program
{
}
