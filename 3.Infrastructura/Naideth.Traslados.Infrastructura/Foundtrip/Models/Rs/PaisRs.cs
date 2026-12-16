using System.Text.Json.Serialization;
using Naideth.Traslados.Infrastructura.Foundtrip.Convertidores;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rs
{
    public class PaisRs
    {
        // La doc lo declara decimal/entero/cuerda
        [JsonPropertyName("id")]
        [JsonConverter(typeof(TextoFlexibleConverter))]
        public string? Id { get; set; }

        [JsonPropertyName("nombre")]
        public string? Nombre { get; set; }
    }
}
