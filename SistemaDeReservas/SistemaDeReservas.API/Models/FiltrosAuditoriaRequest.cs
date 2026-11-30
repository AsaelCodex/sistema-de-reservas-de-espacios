using System.ComponentModel.DataAnnotations;

namespace SistemaDeReservas.API.Models;

public sealed class FiltrosAuditoriaRequest
{
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? UsuarioId { get; init; }

    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? Entidad { get; init; }

    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? Desde { get; init; }

    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? Hasta { get; init; }
}
