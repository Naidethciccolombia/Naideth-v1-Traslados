using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Hotelbeds.Models.Rs
{
    public class HotelbedsReservaRs
    {
        [JsonPropertyName("bookings")]
        public List<HotelbedsBookingRs>? Bookings { get; set; }
    }

    public class HotelbedsBookingRs
    {
        [JsonPropertyName("reference")]
        public string? Reference { get; set; }

        [JsonPropertyName("creationDate")]
        public string? CreationDate { get; set; }

        [JsonPropertyName("status")]
        public string? Status { get; set; }

        [JsonPropertyName("holder")]
        public HotelbedsHolderRs? Holder { get; set; }

        [JsonPropertyName("transfers")]
        public List<HotelbedsTransferRs>? Transfers { get; set; }

        [JsonPropertyName("clientReference")]
        public string? ClientReference { get; set; }

        [JsonPropertyName("remark")]
        public string? Remark { get; set; }

        [JsonPropertyName("totalAmount")]
        public decimal? TotalAmount { get; set; }

        [JsonPropertyName("totalNetAmount")]
        public decimal? TotalNetAmount { get; set; }

        [JsonPropertyName("pendingAmount")]
        public decimal? PendingAmount { get; set; }

        [JsonPropertyName("currency")]
        public string? Currency { get; set; }

        [JsonPropertyName("links")]
        public List<HotelbedsEnlaceRs>? Links { get; set; }
    }

    public class HotelbedsHolderRs
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("surname")]
        public string? Surname { get; set; }

        [JsonPropertyName("email")]
        public string? Email { get; set; }

        [JsonPropertyName("phone")]
        public string? Phone { get; set; }
    }

    public class HotelbedsTransferRs
    {
        [JsonPropertyName("id")]
        public int? Id { get; set; }

        [JsonPropertyName("rateKey")]
        public string? RateKey { get; set; }

        [JsonPropertyName("status")]
        public string? Status { get; set; }

        [JsonPropertyName("transferType")]
        public string? TransferType { get; set; }

        [JsonPropertyName("paxes")]
        public List<HotelbedsPaxRs>? Paxes { get; set; }

        [JsonPropertyName("price")]
        public HotelbedsPrecioRs? Price { get; set; }

        [JsonPropertyName("links")]
        public List<HotelbedsEnlaceRs>? Links { get; set; }

        [JsonPropertyName("cancellationPolicies")]
        public List<HotelbedsPoliticaCancelacionRs>? CancellationPolicies { get; set; }
    }

    public class HotelbedsPrecioRs
    {
        [JsonPropertyName("totalAmount")]
        public decimal? TotalAmount { get; set; }

        [JsonPropertyName("transferAmount")]
        public decimal? TransferAmount { get; set; }

        [JsonPropertyName("extrasAmount")]
        public decimal? ExtrasAmount { get; set; }

        [JsonPropertyName("netAmount")]
        public decimal? NetAmount { get; set; }

        [JsonPropertyName("currencyId")]
        public string? CurrencyId { get; set; }
    }

    public class HotelbedsPaxRs
    {
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("age")]
        public int? Age { get; set; }
    }

    public class HotelbedsEnlaceRs
    {
        [JsonPropertyName("rel")]
        public string? Rel { get; set; }

        [JsonPropertyName("href")]
        public string? Href { get; set; }

        [JsonPropertyName("method")]
        public string? Method { get; set; }
    }

    public class HotelbedsPoliticaCancelacionRs
    {
        [JsonPropertyName("amount")]
        public decimal? Amount { get; set; }

        [JsonPropertyName("from")]
        public string? From { get; set; }

        [JsonPropertyName("utcOffset")]
        public string? UtcOffset { get; set; }

        [JsonPropertyName("currencyId")]
        public string? CurrencyId { get; set; }

        [JsonPropertyName("isForceMajeure")]
        public bool? IsForceMajeure { get; set; }
    }
}
