using System.Text.Json.Serialization;
using Naideth.Traslados.Infrastructura.Foundtrip.Convertidores;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rs
{
    public class CancelacionRs
    {
        // Estatus de la respuesta: el proveedor lo devuelve como texto ("true"/"false") o entero (1/0).
        [JsonPropertyName("ok")]
        [JsonConverter(typeof(TextoFlexibleConverter))]
        public string? Ok { get; set; }

        // Informacion sobre el resultado de la cancelacion.
        [JsonPropertyName("msg")]
        public string? Mensaje { get; set; }
    }
}
