using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SistemaDeReservas.Business.ControlAcceso;
using SistemaDeReservas.Infrastructure.Data;

namespace SistemaDeReservas.API.Startup;

/// <summary>
/// Inicialización de arranque: aplica las migraciones existentes y, si está
/// habilitado, crea el primer administrador. Se ejecuta antes de que Kestrel
/// empiece a atender y antes de que el worker de correos consulte tablas.
/// </summary>
public static class InicializadorArranque
{
    public static async Task InicializarAsync(this WebApplication app)
    {
        if (!app.Configuration.GetValue("InicializacionBaseDatos:Habilitada", true))
        {
            app.Logger.LogWarning(
                "Inicialización de base de datos deshabilitada por configuración.");
            return;
        }

        await using var alcance = app.Services.CreateAsyncScope();
        var servicios = alcance.ServiceProvider;

        await AplicarMigracionesAsync(app, servicios);
        await CrearAdministradorInicialAsync(app, servicios);
    }

    private static async Task AplicarMigracionesAsync(
        WebApplication app,
        IServiceProvider servicios)
    {
        var intentosMaximos = Math.Max(
            1,
            app.Configuration.GetValue("InicializacionBaseDatos:IntentosMaximos", 12));
        var db = servicios.GetRequiredService<AppDbContext>();
        var correlacion = DiagnosticoSql.Correlacion(Guid.NewGuid());

        for (var intento = 1; ; intento++)
        {
            try
            {
                app.Logger.LogInformation(
                    "Aplicando migraciones de base de datos (intento {Intento}/{Total}).",
                    intento,
                    intentosMaximos);

                await db.Database.MigrateAsync();

                app.Logger.LogInformation(new EventId(4101, "MigracionesAplicadas"),
                    "Migraciones de base de datos aplicadas. Correlación: {Correlacion}.", correlacion);
                return;
            }
            catch (Exception excepcion)
                when (intento < intentosMaximos && EsTransitorio(excepcion))
            {
                var espera = TimeSpan.FromSeconds(Math.Min(2 * intento, 10));
                app.Logger.LogWarning(new EventId(4102, "ReintentoMigraciones"),
                    "SQL Server aún no está disponible; reintento de migraciones {Intento}/{Total} en {Segundos} s. Correlación: {Correlacion}. Código SQL: {CodigoSql}.",
                    intento,
                    intentosMaximos,
                    espera.TotalSeconds,
                    correlacion,
                    DiagnosticoSql.CodigoSql(excepcion));

                await Task.Delay(espera);
            }
            catch (Exception excepcion)
            {
                app.Logger.LogCritical(new EventId(4103, "FalloMigraciones"),
                    "No fue posible aplicar las migraciones. Correlación: {Correlacion}. Código SQL: {CodigoSql}.",
                    correlacion, DiagnosticoSql.CodigoSql(excepcion));
                throw new InvalidOperationException("No fue posible aplicar las migraciones.");
            }
        }
    }

    private static async Task CrearAdministradorInicialAsync(
        WebApplication app,
        IServiceProvider servicios)
    {
        if (!app.Configuration.GetValue("AdministradorInicial:Habilitado", false))
        {
            app.Logger.LogInformation(
                "Administrador inicial deshabilitado por configuración.");
            return;
        }

        var servicio = servicios.GetRequiredService<AdministradorInicialService>();
        ResultadoAdministradorInicial resultado;
        try
        {
            resultado = await servicio.AsegurarAsync(
                app.Configuration["AdministradorInicial:Nombre"],
                app.Configuration["AdministradorInicial:Correo"],
                app.Configuration["AdministradorInicial:Contrasena"]);
        }
        catch (Exception excepcion)
        {
            app.Logger.LogCritical(new EventId(4104, "FalloAdministradorInicial"),
                "No fue posible inicializar el administrador. Correlación: {Correlacion}. Código SQL: {CodigoSql}.",
                DiagnosticoSql.Correlacion(Guid.NewGuid()), DiagnosticoSql.CodigoSql(excepcion));
            throw new InvalidOperationException("No fue posible inicializar el administrador.");
        }

        if (resultado.EsError)
        {
            app.Logger.LogError(
                "Administrador inicial: {Mensaje}",
                resultado.Mensaje);
            throw new InvalidOperationException(
                "No fue posible inicializar el administrador: " + resultado.Mensaje);
        }

        app.Logger.LogInformation(
            "Administrador inicial: {Mensaje}",
            resultado.Mensaje);
    }

    private static bool EsTransitorio(Exception excepcion) =>
        excepcion switch
        {
            TimeoutException => true,
            // 1801: la base ya existe. Puede ocurrir si SQL Server todavía está
            // recuperando la base y EF no pudo abrirla; se reintenta porque
            // MigrateAsync es idempotente y el siguiente intento la encuentra.
            SqlException sql => sql.IsTransient ||
                sql.Number is 40 or 53 or 233 or 1801 or 4060 or 10054 or 10060 or 11001,
            _ => excepcion.InnerException is not null &&
                EsTransitorio(excepcion.InnerException)
        };
}
