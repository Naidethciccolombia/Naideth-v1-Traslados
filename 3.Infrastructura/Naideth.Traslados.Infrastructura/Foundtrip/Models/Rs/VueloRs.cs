using System.Text.Json.Serialization;
using Naideth.Traslados.Infrastructura.Foundtrip.Convertidores;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rs
{
    public class VueloRs
    {
        // La doc lo declara cuerda pero el ejemplo trae entero
        [JsonPropertyName("id_vuelo")]
        [JsonConverter(typeof(TextoFlexibleConverter))]
        public string? IdVuelo { get; set; }

        [JsonPropertyName("numero_vuelo")]
        public string? NumeroVuelo { get; set; }

        [JsonPropertyName("tipo_vuelo")]
        public int? TipoVuelo { get; set; }

        [JsonPropertyName("fecha_llegada")]
        public string? FechaLlegada { get; set; }

        [JsonPropertyName("fecha_salida")]
        public string? FechaSalida { get; set; }
    }
}
