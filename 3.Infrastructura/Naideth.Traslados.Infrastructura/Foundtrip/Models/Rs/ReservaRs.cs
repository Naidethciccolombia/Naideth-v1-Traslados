using System.Collections.Generic;
using System.Text.Json.Serialization;
using Naideth.Traslados.Infrastructura.Foundtrip.Convertidores;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Models.Rs
{
    public class ReservaRs
    {
        // Estatus de la respuesta: el proveedor lo devuelve como texto ("true"/"false") o entero (1/0).
        [JsonPropertyName("ok")]
        [JsonConverter(typeof(TextoFlexibleConverter))]
        public string? Ok { get; set; }

        // Id interno de la reserva en Foundtrip (numero o texto).
        [JsonPropertyName("ID de Reserva")]
        [JsonConverter(typeof(TextoFlexibleConverter))]
        public string? IdReserva { get; set; }

        // Numero de referencia de la reserva.
        [JsonPropertyName("Referencia")]
        [JsonConverter(typeof(TextoFlexibleConverter))]
        public string? Referencia { get; set; }

        [JsonPropertyName("msg")]
        public string? Mensaje { get; set; }

        // Enlace del cupon de traslado.
        [JsonPropertyName("voucher")]
        public string? Voucher { get; set; }

        // Procedimientos estandarizados de recepcion.
        [JsonPropertyName("info")]
        public string? Info { get; set; }

        // Enlace de la imagen QR informativa.
        [JsonPropertyName("qr_code")]
        public string? QrCode { get; set; }

        // Informativos: los calcula el proveedor, no se envian en el request.
        [JsonPropertyName("complementos_obligatorios")]
        public List<ComplementoObligatorioRs>? ComplementosObligatorios { get; set; }
    }
}
