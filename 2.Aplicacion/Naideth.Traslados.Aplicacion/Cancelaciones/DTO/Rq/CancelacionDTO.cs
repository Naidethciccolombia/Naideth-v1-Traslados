 
namespace Naideth.Traslados.Aplicacion.Cancelaciones.DTO
{
    public sealed record CancelacionDTO( string Localizador, string Source, string? IdServicio = null, string? Nombre = null, string? Apellido = null);
}
  