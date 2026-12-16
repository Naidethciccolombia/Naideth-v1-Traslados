using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rq
{
    public class TrasladoReservaRq
    {
        // Id de servicio devuelto por Foundtrip en la respuesta SEARCH.
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        // 0: Roundtrip / 1: One Way (normalizado desde el auxiliar TipoTraslado).
        [JsonPropertyName("tipo_traslado")]
        public int TipoTraslado { get; set; }

        // 1: Entrada / 2: Salida / 3: Interhotel.
        [JsonPropertyName("tipo_item")]
        public int? TipoItem { get; set; }

        [JsonPropertyName("id_origen")]
        public string IdOrigen { get; set; } = string.Empty;

        [JsonPropertyName("id_destino")]
        public string IdDestino { get; set; } = string.Empty;

        [JsonPropertyName("tipo_servicio")]
        public string? TipoServicio { get; set; }

        // Titulo del servicio IN/OUT/INTERHOTEL/ROUNDTRIP devuelto en SEARCH.
        [JsonPropertyName("titulo_opcion")]
        public string TituloOpcion { get; set; } = string.Empty;

        // Precio validado en la pre-reserva (base + complementos obligatorios).
        [JsonPropertyName("precio")]
        public decimal? Precio { get; set; }

        // Id de moneda devuelto en SEARCH (Default: 1 - USD).
        [JsonPropertyName("id_moneda")]
        public string? IdMoneda { get; set; }

        // Id base del Hotel: no capturado en busqueda, se omite por ahora (decision con el usuario).
        [JsonPropertyName("id_hotel")]
        public string? IdHotel { get; set; }

        // Vuelos: no requerido para interhotel y sin datos desde el front por ahora: se omite.
        // Sillas: sin datos desde el front por ahora (decision con el usuario): se omite.

        [JsonPropertyName("observacion")]
        public string? Observacion { get; set; }

        // Id de pais de Foundtrip: no capturado en busqueda, se omite por ahora (decision con el usuario).
        [JsonPropertyName("pais")]
        public string? Pais { get; set; }
    }
}
