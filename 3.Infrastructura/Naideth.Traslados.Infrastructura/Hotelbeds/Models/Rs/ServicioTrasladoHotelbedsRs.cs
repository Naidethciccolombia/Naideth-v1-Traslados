using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Hotelbeds.Models.Rs
{
    public class ServicioTrasladoHotelbedsRs
    {
        [JsonPropertyName("id")]
        public int? Id { get; set; }

        [JsonPropertyName("serviceId")]
        public string? ServiceId { get; set; }

        // DEPARTURE / ARRIVAL
        [JsonPropertyName("direction")]
        public string? Direction { get; set; }

        // SHARED / PRIVATE
        [JsonPropertyName("transferType")]
        public string? TransferType { get; set; }

        [JsonPropertyName("vehicle")]
        public VehiculoRs? Vehicle { get; set; }

        [JsonPropertyName("category")]
        public CategoriaRs? Category { get; set; }

        [JsonPropertyName("pickupInformation")]
        public PickupInformationRs? PickupInformation { get; set; }

        [JsonPropertyName("minPaxCapacity")]
        public int? MinPaxCapacity { get; set; }

        [JsonPropertyName("maxPaxCapacity")]
        public int? MaxPaxCapacity { get; set; }

        [JsonPropertyName("content")]
        public ContenidoServicioRs? Content { get; set; }

        [JsonPropertyName("price")]
        public PrecioServicioRs? Price { get; set; }

        [JsonPropertyName("rateKey")]
        public string? RateKey { get; set; }

        [JsonPropertyName("cancellationPolicies")]
        public List<PoliticaCancelacionRs>? CancellationPolicies { get; set; }

        [JsonPropertyName("factsheetId")]
        public int? FactsheetId { get; set; }

        [JsonPropertyName("extras")]
        public List<ExtraRs>? Extras { get; set; }
    }

    public class VehiculoRs
    {
        [JsonPropertyName("code")]
        public string? Code { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }
    }

    public class CategoriaRs
    {
        [JsonPropertyName("code")]
        public string? Code { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }
    }

    public class LugarRs
    {
        [JsonPropertyName("code")]
        public string? Code { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("type")]
        public string? Type { get; set; }
    }

    public class PickupInformationRs
    {
        [JsonPropertyName("from")]
        public LugarRs? From { get; set; }

        [JsonPropertyName("to")]
        public LugarRs? To { get; set; }

        [JsonPropertyName("date")]
        public string? Date { get; set; }

        [JsonPropertyName("time")]
        public string? Time { get; set; }
    }

    public class ImagenRs
    {
        [JsonPropertyName("url")]
        public string? Url { get; set; }

        [JsonPropertyName("type")]
        public string? Type { get; set; }
    }

    public class DetalleTransferenciaRs
    {
        // TRFTIME / MINPAX / MAXPAX / LUGGAGE
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("value")]
        public string? Value { get; set; }
    }

    public class InfoTiempoRs
    {
        [JsonPropertyName("value")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public decimal? Value { get; set; }

        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("metric")]
        public string? Metric { get; set; }

        [JsonPropertyName("remarks")]
        public string? Remarks { get; set; }
    }

    public class ContenidoServicioRs
    {
        [JsonPropertyName("vehicle")]
        public VehiculoRs? Vehicle { get; set; }

        [JsonPropertyName("category")]
        public CategoriaRs? Category { get; set; }

        [JsonPropertyName("images")]
        public List<ImagenRs>? Images { get; set; }

        [JsonPropertyName("transferDetailInfo")]
        public List<DetalleTransferenciaRs>? TransferDetailInfo { get; set; }

        [JsonPropertyName("supplierTransferTimeInfo")]
        public List<InfoTiempoRs>? SupplierTransferTimeInfo { get; set; }
    }

    public class PrecioServicioRs
    {
        [JsonPropertyName("totalAmount")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public decimal? TotalAmount { get; set; }

        [JsonPropertyName("netAmount")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public decimal? NetAmount { get; set; }

        [JsonPropertyName("currencyId")]
        public string? CurrencyId { get; set; }
    }

    public class PoliticaCancelacionRs
    {
        [JsonPropertyName("amount")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public decimal? Amount { get; set; }

        [JsonPropertyName("from")]
        public string? From { get; set; }

        [JsonPropertyName("utcOffset")]
        public string? UtcOffset { get; set; }

        [JsonPropertyName("currencyId")]
        public string? CurrencyId { get; set; }
    }

    public class ExtraRs
    {
        [JsonPropertyName("amount")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public decimal? Amount { get; set; }

        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("code")]
        public string? Code { get; set; }
    }
}
