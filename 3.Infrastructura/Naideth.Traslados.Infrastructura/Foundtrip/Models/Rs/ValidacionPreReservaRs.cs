using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rs
{
    public class ValidacionPreReservaRs
    {
        // Precio base validado: NO incluye los complementos obligatorios.
        [JsonPropertyName("precio")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public decimal? Precio { get; set; }

        // Condicional: solo viene cuando existen complementos obligatorios.
        [JsonPropertyName("nota")]
        public string? Nota { get; set; }
    }
}
