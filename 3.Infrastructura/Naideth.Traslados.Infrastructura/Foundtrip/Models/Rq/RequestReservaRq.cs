using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rq
{
    public class RequestReservaRq
    {
        // Id del usuario devuelto por Foundtrip en la respuesta SEARCH.
        [JsonPropertyName("usuario_id")]
        public string? UsuarioId { get; set; }

        [JsonPropertyName("fecha_desde")]
        public string FechaDesde { get; set; } = string.Empty;

        [JsonPropertyName("fecha_hasta")]
        public string FechaHasta { get; set; } = string.Empty;

        [JsonPropertyName("adulto")]
        public int Adulto { get; set; }

        [JsonPropertyName("nino")]
        public int Nino { get; set; }

        [JsonPropertyName("infante")]
        public int Infante { get; set; }

        // Sin sillas desde el front por ahora (decision con el usuario): se omiten.
        [JsonPropertyName("silla_nino")]
        public int? SillaNino { get; set; }

        [JsonPropertyName("silla_infante")]
        public int? SillaInfante { get; set; }
    }
}
