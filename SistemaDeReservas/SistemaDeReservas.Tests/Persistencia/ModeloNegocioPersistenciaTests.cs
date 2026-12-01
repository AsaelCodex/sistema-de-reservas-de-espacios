using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using SistemaDeReservas.Business.Reservas;
using SistemaDeReservas.Core.Reservations;
using SistemaDeReservas.Core.Users;
using SistemaDeReservas.Infrastructure.Repositories;

namespace SistemaDeReservas.Tests.Persistencia;

[Collection(ColeccionPersistencia.NombreColeccionPersistencia)]
[Trait("Categoria", "Persistencia")]
[Trait("Requerimiento", "RF-NEG-01")]
public sealed class ModeloNegocioPersistenciaTests : BasePruebaPersistencia
{
    private static readonly DateTime Fecha = new(2026, 11, 10);

    [LocalDbFact]
    public async Task Crear_ConJsonVigente_ConservaContratoYRelacionaCatalogo()
    {
        var usuario = await CrearUsuarioAsync(Rol.Administrador);
        var ahora = DateTime.UtcNow;
        var sesion = new Sesion
        {
            Id = Guid.NewGuid(), UsuarioId = usuario.Id, Token = Guid.NewGuid().ToString("N"),
            EmitidaEn = ahora, VencimientoEn = ahora.AddHours(1)
        };
        await using var contexto = NuevoContexto();
        await new SesionRepository(contexto).GuardarAsync(sesion);
        using var host = CrearHost();
        using var cliente = host.CreateClient();
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sesion.Token);
        using var contenido = new StringContent(
            """{"espacio":"  salón a  ","fecha":"2026-11-10","horaInicio":"10:00:00","horaFin":"12:00:00"}""",
            Encoding.UTF8, "application/json");
        using var creacion = await cliente.PostAsync("/api/reservas", contenido);
        Assert.Equal(HttpStatusCode.Created, creacion.StatusCode);
        using var creada = JsonDocument.Parse(await creacion.Content.ReadAsStringAsync());
        var id = creada.RootElement.GetProperty("id").GetGuid();
        VerificarReservaJson(creada.RootElement, id, usuario.Id, "Solicitada");

        using var confirmacion = await cliente.PutAsync($"/api/reservas/{id}/confirmar", null);
        Assert.Equal(HttpStatusCode.OK, confirmacion.StatusCode);
        using var confirmada = JsonDocument.Parse(await confirmacion.Content.ReadAsStringAsync());
        VerificarReservaJson(confirmada.RootElement, id, usuario.Id, "Confirmada");

        foreach (var ruta in new[] { "/api/reservas/mias", "/api/reservas" })
        {
            using var respuesta = await cliente.GetAsync(ruta);
            Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
            using var lista = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync());
            Assert.Equal(1, lista.RootElement.GetArrayLength());
            VerificarReservaJson(lista.RootElement[0], id, usuario.Id, "Confirmada");
        }

        using var reporte = await cliente.GetAsync(
            "/api/reportes/reservas-por-espacio?desde=2026-11-10&hasta=2026-11-10");
        Assert.Equal(HttpStatusCode.OK, reporte.StatusCode);
        using var json = JsonDocument.Parse(await reporte.Content.ReadAsStringAsync());
        var grupo = json.RootElement.GetProperty("grupos")[0];
        Assert.Equal("SALÓN A", grupo.GetProperty("espacio").GetString());
        Assert.Equal(1, grupo.GetProperty("cantidadReservas").GetInt32());
        Assert.Equal(2m, grupo.GetProperty("horasTotales").GetDecimal());
        Assert.Equal(2m, grupo.GetProperty("duracionPromedioHoras").GetDecimal());
        Assert.Equal(1, json.RootElement.GetProperty("totalReservas").GetInt32());

        var reserva = await contexto.Reservas.AsNoTracking()
            .Include(r => r.Usuario)
            .Include(r => r.EspacioCatalogo).ThenInclude(e => e!.TipoEspacio)
            .Include(r => r.EspacioCatalogo).ThenInclude(e => e!.Ubicacion)
            .SingleAsync();
        Assert.Equal(id, reserva.Id);
        Assert.Equal(usuario.Id, reserva.Usuario!.Id);
        Assert.Equal("SALÓN A", reserva.EspacioCatalogo!.Nombre);
        Assert.Equal("Sin especificar", reserva.EspacioCatalogo.TipoEspacio!.Nombre);
        Assert.Equal("Sin especificar", reserva.EspacioCatalogo.Ubicacion!.Nombre);
    }

    [LocalDbFact]
    public async Task Migrar_DesdeEsquemaAnterior_PreservaValoresYCompletaRelaciones()
    {
        var usuario = await CrearUsuarioAsync();
        var originales = new[]
        {
            NuevaReserva(usuario.Id, "  Salón a  "),
            NuevaReserva(usuario.Id, "SALÓN A"),
            NuevaReserva(usuario.Id, "Salón B")
        };
        originales[0].Estado = EstadoReserva.Confirmada;
        originales[1].Estado = EstadoReserva.Cancelada;
        originales[2].Estado = EstadoReserva.Finalizada;

        await using (var anterior = NuevoContexto())
        {
            var migrador = anterior.GetService<IMigrator>();
            await migrador.MigrateAsync("20261130022503_RestablecimientoForzadoPendiente");
            foreach (var r in originales)
            {
                await anterior.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO [Reservas] ([Id], [UsuarioId], [Espacio], [Fecha], [HoraInicio], [HoraFin], [Estado], [CreadaEn])
                    VALUES ({r.Id}, {r.UsuarioId}, {r.Espacio}, {r.Fecha}, {r.HoraInicio}, {r.HoraFin}, {(int)r.Estado}, {r.CreadaEn})
                    """);
            }
            await migrador.MigrateAsync();
        }

        await using var contexto = NuevoContexto();
        var migradas = await contexto.Reservas.AsNoTracking()
            .Include(r => r.EspacioCatalogo).ToDictionaryAsync(r => r.Id);
        Assert.Equal(originales.Length, migradas.Count);
        foreach (var original in originales)
        {
            var migrada = migradas[original.Id];
            Assert.Equal(original.UsuarioId, migrada.UsuarioId);
            Assert.Equal(original.Espacio, migrada.Espacio);
            Assert.Equal(original.Fecha, migrada.Fecha);
            Assert.Equal(original.HoraInicio, migrada.HoraInicio);
            Assert.Equal(original.HoraFin, migrada.HoraFin);
            Assert.Equal(original.Estado, migrada.Estado);
            Assert.Equal(original.CreadaEn, migrada.CreadaEn);
            Assert.Equal(TipoEspacio.SinEspecificarId, migrada.EspacioCatalogo!.TipoEspacioId);
            Assert.Equal(Ubicacion.SinEspecificarId, migrada.EspacioCatalogo.UbicacionId);
        }
        Assert.Equal(migradas[originales[0].Id].EspacioId, migradas[originales[1].Id].EspacioId);
        Assert.NotEqual(migradas[originales[0].Id].EspacioId, migradas[originales[2].Id].EspacioId);
        Assert.Equal(2, await contexto.Espacios.CountAsync());
    }

    [LocalDbFact]
    public async Task Guardar_ConReferenciasInexistentes_ORechazarBorrado_DevuelveErrorSql()
    {
        var usuario = await CrearUsuarioAsync();
        var reserva = NuevaReserva(usuario.Id, "SALÓN A");
        await using var contexto = NuevoContexto();
        await new ReservaRepository(contexto).GuardarAsync(reserva);
        await VerificarRestriccionAsync(() => contexto.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [Reservas] SET [EspacioId] = -1 WHERE [Id] = {reserva.Id}"));
        await VerificarRestriccionAsync(() => contexto.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [Espacios] SET [TipoEspacioId] = -1 WHERE [Id] = {reserva.EspacioId}"));
        await VerificarRestriccionAsync(() => contexto.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [Espacios] SET [UbicacionId] = -1 WHERE [Id] = {reserva.EspacioId}"));
        await VerificarRestriccionAsync(() => contexto.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM [Espacios] WHERE [Id] = {reserva.EspacioId}"));
        await VerificarRestriccionAsync(() => contexto.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM [TiposEspacio] WHERE [Id] = {TipoEspacio.SinEspecificarId}"));
        await VerificarRestriccionAsync(() => contexto.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM [Ubicaciones] WHERE [Id] = {Ubicacion.SinEspecificarId}"));
    }

    [LocalDbFact]
    public async Task Crear_EnFechasDistintasConAltasConcurrentes_ReutilizaEspacio()
    {
        var usuario = await CrearUsuarioAsync(Rol.Administrador);
        var barrera = new BarreraAltasCatalogo();
        var resultados = await Task.WhenAll(
            CrearReservaAsync(usuario.Id, usuario.Rol, "salón a", Fecha,
                TimeSpan.FromHours(10), TimeSpan.FromHours(12), barrera),
            CrearReservaAsync(usuario.Id, usuario.Rol, "  SALÓN A  ", Fecha.AddDays(1),
                TimeSpan.FromHours(10), TimeSpan.FromHours(12), barrera));
        Assert.Equal(2, barrera.Llegadas);
        Assert.All(resultados, r => Assert.Equal(EstadoCreacionReserva.Creada, r.Estado));
        await VerificarEspacioCompartidoAsync();
    }

    [LocalDbFact]
    public async Task Crear_ConHorariosConsecutivosConcurrentes_AceptaAmbas()
    {
        var usuario = await CrearUsuarioAsync(Rol.Administrador);
        var barrera = new CoordinadorBloqueoInterceptor();
        var resultados = await Task.WhenAll(
            CrearReservaAsync(usuario.Id, usuario.Rol, "salón a", Fecha,
                TimeSpan.FromHours(10), TimeSpan.FromHours(12), barrera),
            CrearReservaAsync(usuario.Id, usuario.Rol, "  SALÓN A  ", Fecha,
                TimeSpan.FromHours(12), TimeSpan.FromHours(13), barrera));
        Assert.Equal(2, barrera.Llegadas);
        Assert.All(resultados, r => Assert.Equal(EstadoCreacionReserva.Creada, r.Estado));
        await VerificarEspacioCompartidoAsync();
    }

    [LocalDbFact]
    public async Task Crear_ConFalloSqlAlInsertarReserva_RevierteElAltaDelEspacioYPermiteReintento()
    {
        await using var contexto = NuevoContexto();
        var repositorio = new ReservaRepository(contexto);
        var reserva = NuevaReserva(Guid.NewGuid(), "SALÓN A");
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => repositorio.AgregarSiDisponibleAsync(reserva));
        Assert.Equal(547, Assert.IsType<SqlException>(error.InnerException).Number);
        Assert.Empty(contexto.ChangeTracker.Entries<Espacio>());
        Assert.Empty(contexto.ChangeTracker.Entries<Reserva>());

        await using var verificacion = NuevoContexto();
        Assert.Empty(await verificacion.Espacios.ToListAsync());
        Assert.Empty(await verificacion.Reservas.ToListAsync());
        reserva.UsuarioId = (await CrearUsuarioAsync()).Id;
        Assert.Equal(ResultadoAgregarReserva.Insertada, await repositorio.AgregarSiDisponibleAsync(reserva));
        Assert.Equal(reserva.EspacioId, (await verificacion.Espacios.SingleAsync()).Id);
        Assert.Equal(reserva.Id, (await verificacion.Reservas.SingleAsync()).Id);
    }

    private async Task VerificarEspacioCompartidoAsync()
    {
        await using var contexto = NuevoContexto();
        var espacio = await contexto.Espacios.SingleAsync();
        var reservas = await contexto.Reservas.ToListAsync();
        Assert.Equal(2, reservas.Count);
        Assert.All(reservas, r => Assert.Equal(espacio.Id, r.EspacioId));
    }

    private static async Task VerificarRestriccionAsync(Func<Task<int>> operacion)
    {
        var error = await Assert.ThrowsAsync<SqlException>(operacion);
        Assert.Equal(547, error.Number);
    }

    private static Reserva NuevaReserva(Guid usuarioId, string espacio) => new()
    {
        Id = Guid.NewGuid(), UsuarioId = usuarioId, Espacio = espacio, Fecha = Fecha,
        HoraInicio = TimeSpan.FromHours(10).Add(TimeSpan.FromTicks(1234567)),
        HoraFin = TimeSpan.FromHours(12).Add(TimeSpan.FromTicks(7654321)),
        CreadaEn = Fecha.AddTicks(1234567)
    };

    private static void VerificarReservaJson(JsonElement reserva, Guid id, Guid usuarioId, string estado)
    {
        Assert.Equal(new[] { "creadaEn", "espacio", "estado", "fecha", "horaFin", "horaInicio", "id", "usuarioId" },
            reserva.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(id, reserva.GetProperty("id").GetGuid());
        Assert.Equal(usuarioId, reserva.GetProperty("usuarioId").GetGuid());
        Assert.Equal("SALÓN A", reserva.GetProperty("espacio").GetString());
        Assert.Equal("10:00:00", reserva.GetProperty("horaInicio").GetString());
        Assert.Equal("12:00:00", reserva.GetProperty("horaFin").GetString());
        Assert.Equal(Fecha, reserva.GetProperty("fecha").GetDateTime());
        Assert.Equal(estado, reserva.GetProperty("estado").GetString());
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
        var host = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>()));
        try
        {
            foreach (var (nombre, valor) in variables)
                Environment.SetEnvironmentVariable(nombre, valor);
            _ = host.Server;
            return host;
        }
        finally
        {
            foreach (var (nombre, valor) in anteriores)
                Environment.SetEnvironmentVariable(nombre, valor);
        }
    }

    private sealed class BarreraAltasCatalogo : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _listas = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _llegadas;
        public int Llegadas => Volatile.Read(ref _llegadas);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("UPDLOCK", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref _llegadas) == 2)
                    _listas.TrySetResult();
                await _listas.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }
            return result;
        }
    }
}
