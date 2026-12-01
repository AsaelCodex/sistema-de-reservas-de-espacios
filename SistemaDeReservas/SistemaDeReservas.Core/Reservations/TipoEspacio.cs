namespace SistemaDeReservas.Core.Reservations;

public class TipoEspacio
{
    public const int SinEspecificarId = 1;

    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
}
