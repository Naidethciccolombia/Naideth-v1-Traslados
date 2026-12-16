using System;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Naideth.Traslados.Infrastructura.Foundtrip.Convertidores
{
    /// <summary>
    /// Lee campos que el proveedor devuelve a veces como texto y a veces como numero.
    /// </summary>
    public class TextoFlexibleConverter : JsonConverter<string?>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return reader.TokenType switch
            {
                JsonTokenType.String => reader.GetString(),
                JsonTokenType.Number => Encoding.UTF8.GetString(reader.ValueSpan),
                JsonTokenType.True => "true",
                JsonTokenType.False => "false",
                _ => null
            };
        }

        public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
        {
            if (value == null)
                writer.WriteNullValue();
            else
                writer.WriteStringValue(value);
        }
    }
}
