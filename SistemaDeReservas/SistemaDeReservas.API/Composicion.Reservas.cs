using SistemaDeReservas.Business.Clima;
using SistemaDeReservas.Business.Reservas;
using SistemaDeReservas.Core.Reservations;
using SistemaDeReservas.Core.Weather;
using SistemaDeReservas.Infrastructure.Weather;
using SistemaDeReservas.Business.Reportes;
using SistemaDeReservas.Infrastructure.Repositories;

internal static partial class Composicion
{
    static partial void AgregarReservas(WebApplicationBuilder builder)
    {
        // P4-03: ubicación única del recinto, zona horaria y umbral de lluvia. La
        // clave de WeatherAPI es independiente: si falta, la aplicación arranca y solo
        // la evaluación climática responde de forma controlada.
        var opcionesClima = new OpcionesEvaluacionClimatica(
            new UbicacionClima(
                builder.Configuration["Clima:Ubicacion:Nombre"] ??
                    "ITLA, La Caleta, Santo Domingo Este",
                builder.Configuration.GetValue<double?>("Clima:Ubicacion:Latitud") ??
                    18.4512,
                builder.Configuration.GetValue<double?>("Clima:Ubicacion:Longitud") ??
                    -69.6626,
                builder.Configuration["Clima:Ubicacion:ZonaHoraria"] ??
                    "America/Santo_Domingo"),
            builder.Configuration.GetValue<int?>("Clima:UmbralProbabilidadLluvia") ??
                OpcionesEvaluacionClimatica.UmbralPredeterminado);
        opcionesClima.Validar();

        var timeoutClimaSegundos =
            builder.Configuration.GetValue<int?>("Clima:TimeoutSegundos") ?? 10;
        if (timeoutClimaSegundos is <= 0 or > 60)
        {
            throw new InvalidOperationException(
                "Clima:TimeoutSegundos must be between 1 and 60");
        }

        var diasPronosticoClima =
            builder.Configuration.GetValue<int?>("Clima:DiasPronostico") ?? 3;
        if (diasPronosticoClima is < 1 or > 14)
        {
            throw new InvalidOperationException(
                "Clima:DiasPronostico must be between 1 and 14");
        }

        var weatherApiKey = builder.Configuration["WeatherApi:ApiKey"] ?? string.Empty;

        builder.Services.AddScoped<IReservaRepository, ReservaRepository>();
        builder.Services.AddScoped<CrearReservaService>();
        builder.Services.AddScoped<ListadoReservasService>();
        builder.Services.AddScoped<TransicionReservaService>();
        builder.Services.AddScoped<ReservasPorEspacioService>();

        // P4-03: el cliente externo usa un host HTTPS fijo, no registra la URL con la
        // clave y aplica su propio tiempo de espera sobre la cancelación del usuario.
        builder.Services.AddSingleton(opcionesClima);
        builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
        builder.Services
            .AddHttpClient("WeatherApi", cliente =>
            {
                cliente.Timeout = Timeout.InfiniteTimeSpan;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false
            })
            .RemoveAllLoggers();
        builder.Services.AddScoped<IProveedorClima>(sp =>
            new ClienteWeatherApi(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient("WeatherApi"),
                weatherApiKey,
                TimeSpan.FromSeconds(timeoutClimaSegundos),
                diasPronosticoClima));
        builder.Services.AddScoped<EvaluacionClimaticaService>();
    }
}
