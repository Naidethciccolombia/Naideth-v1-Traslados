using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Hotelbeds.Models.Rq
{
    public class HotelbedsReservaRq
    {
        [JsonPropertyName("language")]
        public string Language { get; set; } = string.Empty;

        [JsonPropertyName("holder")]
        public HotelbedsHolderRq Holder { get; set; } = new HotelbedsHolderRq();

        [JsonPropertyName("transfers")]
        public List<HotelbedsTransferRq> Transfers { get; set; } = new List<HotelbedsTransferRq>();

        [JsonPropertyName("clientReference")]
        public string? ClientReference { get; set; }

        [JsonPropertyName("remark")]
        public string? Remark { get; set; }
    }

    public class HotelbedsHolderRq
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("surname")]
        public string Surname { get; set; } = string.Empty;

        [JsonPropertyName("email")]
        public string Email { get; set; } = string.Empty;

        [JsonPropertyName("phone")]
        public string Phone { get; set; } = string.Empty;
    }

    public class HotelbedsTransferRq
    {
        [JsonPropertyName("rateKey")]
        public string RateKey { get; set; } = string.Empty;

        // transferDetails (vuelo) se omite por decision del usuario: el modelo no tiene numero de vuelo.
    }
}
