using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rq
{
    public class ReservaRq
    {
        [JsonPropertyName("token_agencia")]
        public string TokenAgencia { get; set; } = string.Empty;

        // Informacion de Usuario (credencial de integracion, como en busqueda/validacion).
        [JsonPropertyName("email")]
        public string Email { get; set; } = string.Empty;

        [JsonPropertyName("referencia_agencia")]
        public string ReferenciaAgencia { get; set; } = string.Empty;

        [JsonPropertyName("nombre_titular")]
        public string NombreTitular { get; set; } = string.Empty;

        [JsonPropertyName("apellido_titular")]
        public string ApellidoTitular { get; set; } = string.Empty;

        [JsonPropertyName("telefono_titular")]
        public string? TelefonoTitular { get; set; }

        [JsonPropertyName("email_titular")]
        public string? EmailTitular { get; set; }

        [JsonPropertyName("nro_pasaporte")]
        public string? NroPasaporte { get; set; }

        [JsonPropertyName("traslados")]
        public List<TrasladoReservaRq> Traslados { get; set; } = new List<TrasladoReservaRq>();

        [JsonPropertyName("request")]
        public RequestReservaRq? Request { get; set; }

        // Hora de ida (HH:mm) del trayecto 1; vacia en caso de no existir.
        [JsonPropertyName("hora_ida")]
        public string HoraIda { get; set; } = string.Empty;

        // Hora de vuelta (HH:mm) del trayecto 2; vacia si no hay regreso.
        [JsonPropertyName("hora_vuelta")]
        public string HoraVuelta { get; set; } = string.Empty;

        // Pagos de contado: opcional y sin datos desde el front por ahora (decision con el usuario): se omite.
    }
}
