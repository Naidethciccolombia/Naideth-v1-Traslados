

using System.Text.Json.Serialization;
namespace Naideth.Traslados.Api.Contratos.V1.Busquedas.Rs
{ 

    public class FiltroPrecioRequest
    {

        [JsonPropertyName("minimo")]
        public decimal? minimo { get; set; }

        [JsonPropertyName("maximo")]
        public decimal? maximo { get; set; } 
    }

}
