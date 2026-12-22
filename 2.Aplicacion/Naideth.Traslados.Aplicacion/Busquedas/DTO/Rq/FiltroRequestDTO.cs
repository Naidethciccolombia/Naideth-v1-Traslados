 
namespace Naideth.Traslados.Aplicacion.Busquedas.DTO.Rq
{ 
    public sealed record FiltroRequestDTO( FiltroPrecioRequestDTO? Precio, List<string>? Fuentes, decimal MarkUps, string? Ordenamiento, List<string>? Nombre, bool noFormateo = false, List<string>? TiposTraslado = null, List<string>? Categorias = null, List<string>? Ocupantes = null, List<string>? Maleteros = null); 
}
