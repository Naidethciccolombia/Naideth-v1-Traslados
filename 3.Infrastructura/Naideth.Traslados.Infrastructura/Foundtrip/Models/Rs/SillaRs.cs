using System.Collections.Generic;
using System.Text.Json.Serialization;
using Naideth.Traslados.Infrastructura.Foundtrip.Convertidores;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rs
{
    public class SillaRs
    {
        [JsonPropertyName("cantidad")]
        [JsonConverter(typeof(TextoFlexibleConverter))]
        public string? Cantidad { get; set; }

        [JsonPropertyName("tipo")]
        public Dictionary<string, string>? Tipo { get; set; }
    }
}
