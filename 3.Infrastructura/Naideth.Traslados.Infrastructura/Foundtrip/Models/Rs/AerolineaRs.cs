using System.Text.Json.Serialization;
using Naideth.Traslados.Infrastructura.Foundtrip.Convertidores;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rs
{
    public class AerolineaRs
    {
        // La doc lo declara entero/cuerda
        [JsonPropertyName("id_aerolinea")]
        [JsonConverter(typeof(TextoFlexibleConverter))]
        public string? IdAerolinea { get; set; }

        [JsonPropertyName("nombre_aerolinea")]
        public string? NombreAerolinea { get; set; }

        [JsonPropertyName("codigo_iata")]
        public string? CodigoIata { get; set; }
    }
}
