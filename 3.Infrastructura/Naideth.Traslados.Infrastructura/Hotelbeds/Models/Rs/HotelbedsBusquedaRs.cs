using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Hotelbeds.Models.Rs
{
    public class HotelbedsBusquedaRs
    {
        [JsonPropertyName("services")]
        public List<ServicioTrasladoHotelbedsRs>? Services { get; set; }
    }
}
