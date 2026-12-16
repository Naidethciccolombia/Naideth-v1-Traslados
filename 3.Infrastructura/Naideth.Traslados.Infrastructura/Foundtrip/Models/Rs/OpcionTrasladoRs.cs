using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rs
{
    public class OpcionTrasladoRs
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        // 0: Roundtrip / 1: Entrada / 2: Salida / 3: Interhotel
        [JsonPropertyName("tipo_traslado")]
        public int? TipoTraslado { get; set; }

        [JsonPropertyName("img")]
        public string? Img { get; set; }

        // 1: Entrada / 2: Salida / 3: Interhotel (0 en Roundtrip)
        [JsonPropertyName("tipo_item")]
        public int? TipoItem { get; set; }

        [JsonPropertyName("id_origen")]
        public int? IdOrigen { get; set; }

        [JsonPropertyName("id_destino")]
        public int? IdDestino { get; set; }

        [JsonPropertyName("tipo_servicio")]
        public string? TipoServicio { get; set; }

        [JsonPropertyName("titulo_opcion")]
        public string? TituloOpcion { get; set; }

        // Precio base: no incluye complementos obligatorios
        [JsonPropertyName("precio")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public decimal? Precio { get; set; }

        // Viene como entero (1 - USD) y a veces como texto
        [JsonPropertyName("id_moneda")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int? IdMoneda { get; set; }

        [JsonPropertyName("complementos_obligatorios")]
        public List<ComplementoObligatorioRs>? ComplementosObligatorios { get; set; }
    }
}
