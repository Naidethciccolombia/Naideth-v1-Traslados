using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rs
{
    public class ZonaHotelRs
    {
        [JsonPropertyName("zona")]
        public int? Zona { get; set; }

        [JsonPropertyName("id_base")]
        public int? IdBase { get; set; }

        [JsonPropertyName("nombre_base")]
        public string? NombreBase { get; set; }

        [JsonPropertyName("hotel")]
        public List<HotelRs>? Hotel { get; set; }
    }
}
