using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rs
{
    public class HotelRs
    {
        [JsonPropertyName("id_base")]
        public int? IdBase { get; set; }

        [JsonPropertyName("nombre_base")]
        public string? NombreBase { get; set; }

        // Latitud,Longitud
        [JsonPropertyName("geolocalizacion")]
        public string? Geolocalizacion { get; set; }
    }
}
