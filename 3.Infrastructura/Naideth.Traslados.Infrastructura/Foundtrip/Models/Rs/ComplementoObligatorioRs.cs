using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rs
{
    public class ComplementoObligatorioRs
    {
        [JsonPropertyName("nombre")]
        public string? Nombre { get; set; }

        // Solo viene uno de los dos: total_in (entrada/ida) o total_out (salida/regreso)
        [JsonPropertyName("total_in")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public decimal? TotalIn { get; set; }

        [JsonPropertyName("total_out")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public decimal? TotalOut { get; set; }
    }
}
