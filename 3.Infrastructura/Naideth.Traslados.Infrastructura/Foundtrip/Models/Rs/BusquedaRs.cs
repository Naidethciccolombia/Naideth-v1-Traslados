using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rs
{
    public class BusquedaRs
    {
        // Puede venir como objeto o como arreglo (busquedas multi-origen); solo se usa como eco.
        [JsonPropertyName("request")]
        public JsonElement? Request { get; set; }

        [JsonPropertyName("sillaNino")]
        public SillaRs? SillaNino { get; set; }

        [JsonPropertyName("sillaInfante")]
        public SillaRs? SillaInfante { get; set; }

        [JsonPropertyName("regulares")]
        public List<OpcionTrasladoRs>? Regulares { get; set; }

        [JsonPropertyName("privados")]
        public List<OpcionTrasladoRs>? Privados { get; set; }

        [JsonPropertyName("hoteles")]
        public List<ZonaHotelRs>? Hoteles { get; set; }

        [JsonPropertyName("registrarVuelo")]
        public string? RegistrarVuelo { get; set; }

        [JsonPropertyName("vuelos")]
        public List<VueloRs>? Vuelos { get; set; }

        [JsonPropertyName("aerolineas")]
        public List<AerolineaRs>? Aerolineas { get; set; }

        [JsonPropertyName("paises")]
        public List<PaisRs>? Paises { get; set; }

        [JsonPropertyName("info")]
        public string? Info { get; set; }
    }
}
