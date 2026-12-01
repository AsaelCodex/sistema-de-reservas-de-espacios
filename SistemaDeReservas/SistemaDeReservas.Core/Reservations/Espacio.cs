namespace SistemaDeReservas.Core.Reservations;

public class Espacio
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public int TipoEspacioId { get; set; }
    public TipoEspacio? TipoEspacio { get; set; }
    public int UbicacionId { get; set; }
    public Ubicacion? Ubicacion { get; set; }
}
