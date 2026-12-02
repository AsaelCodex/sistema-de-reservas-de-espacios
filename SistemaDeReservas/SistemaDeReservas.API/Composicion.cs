internal static partial class Composicion
{
    internal static void AgregarModuloDominio(WebApplicationBuilder builder) =>
        AgregarReservas(builder);

    static partial void AgregarReservas(WebApplicationBuilder builder);
}
