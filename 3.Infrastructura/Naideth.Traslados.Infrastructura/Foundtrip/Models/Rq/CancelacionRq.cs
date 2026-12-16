using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rq
{
    public class CancelacionRq
    {
        [JsonPropertyName("token_agencia")]
        public string TokenAgencia { get; set; } = string.Empty;

        // Informacion de Usuario: llegan en el DTO y, si vienen vacios, se toman de la credencial de integracion.
        [JsonPropertyName("nombre")]
        public string? Nombre { get; set; }

        [JsonPropertyName("apellido")]
        public string? Apellido { get; set; }

        [JsonPropertyName("email")]
        public string Email { get; set; } = string.Empty;

        [JsonPropertyName("nro_referencia")]
        public string NroReferencia { get; set; } = string.Empty;

        // Id del servicio asignado a la reserva (id de tarifa Foundtrip).
        [JsonPropertyName("id_servicio")]
        public string? IdServicio { get; set; }
    }
}
