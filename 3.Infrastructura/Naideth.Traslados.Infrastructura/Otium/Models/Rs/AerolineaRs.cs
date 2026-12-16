using System.Text.Json.Serialization;
using Naideth.Traslados.Infrastructura.Otium.Convertidores;

namespace Naideth.Traslados.Infrastructura.Otium.Models.Rs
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
