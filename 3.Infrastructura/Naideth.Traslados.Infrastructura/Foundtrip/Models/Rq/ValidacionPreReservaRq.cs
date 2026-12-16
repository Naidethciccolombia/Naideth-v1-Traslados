using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rq
{
    public class ValidacionPreReservaRq
    {
        [JsonPropertyName("token_agencia")]
        public string TokenAgencia { get; set; } = string.Empty;

        [JsonPropertyName("nombre")]
        public string Nombre { get; set; } = string.Empty;

        [JsonPropertyName("apellido")]
        public string Apellido { get; set; } = string.Empty;

        [JsonPropertyName("email")]
        public string Email { get; set; } = string.Empty;

        [JsonPropertyName("request")]
        public RequestValidacionRq? Request { get; set; }

        // Pendiente de confirmar con el proveedor: se omite por ahora (decision con el usuario).
        [JsonPropertyName("id_hotel")]
        public int? IdHotel { get; set; }

        [JsonPropertyName("id_origen")]
        public int? IdOrigen { get; set; }

        [JsonPropertyName("id_destino")]
        public int? IdDestino { get; set; }

        // Sin datos de vuelo en el dominio: se omiten por ahora (decision con el usuario).
        [JsonPropertyName("Id_vuelo")]
        public string? IdVuelo { get; set; }

        [JsonPropertyName("id_vuelo_salida")]
        public string? IdVueloSalida { get; set; }

        // 1: One Way / 0: Roundtrip
        [JsonPropertyName("tipo_traslado")]
        public int? TipoTraslado { get; set; }

        // 1: Entrada / 2: Salida / 3: Interhotel
        [JsonPropertyName("tipo_item")]
        public int? TipoItem { get; set; }

        [JsonPropertyName("tipo_servicio")]
        public string? TipoServicio { get; set; }
    }
}
