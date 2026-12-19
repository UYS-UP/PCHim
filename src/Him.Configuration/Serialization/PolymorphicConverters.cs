using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Him.Configuration.Serialization
{
    public sealed class ConnectionJsonConfigConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert)
        {
            return typeToConvert == typeof(ConnectionJsonConfig);
        }

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            return new ConnectionJsonConfigConverter();
        }

        private sealed class ConnectionJsonConfigConverter : JsonConverter<ConnectionJsonConfig>
        {
            public override ConnectionJsonConfig? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.Null)
                {
                    return null;
                }

                using var document = JsonDocument.ParseValue(ref reader);
                var root = document.RootElement;
                var type = JsonDiscriminatorReader.Read(root, "连接配置");
                switch (type)
                {
                    case "modbusTcp":
                        return Deserialize<ModbusTcpConnectionJsonConfig>(root, options);
                    case "modbusRtu":
                        return Deserialize<ModbusRtuConnectionJsonConfig>(root, options);
                    case "modbusAscii":
                        return Deserialize<ModbusAsciiConnectionJsonConfig>(root, options);
                    case "s7":
                        return Deserialize<S7ConnectionJsonConfig>(root, options);
                    default:
                        throw new JsonException(
                            $"未知连接配置类型 '{type}'，支持 modbusTcp / modbusRtu / modbusAscii / s7。");
                }
            }

            public override void Write(Utf8JsonWriter writer, ConnectionJsonConfig value, JsonSerializerOptions options)
            {
                if (value == null)
                {
                    writer.WriteNullValue();
                    return;
                }

                var type = value switch
                {
                    ModbusTcpConnectionJsonConfig => "modbusTcp",
                    ModbusRtuConnectionJsonConfig => "modbusRtu",
                    ModbusAsciiConnectionJsonConfig => "modbusAscii",
                    S7ConnectionJsonConfig => "s7",
                    _ => throw new JsonException($"不支持的连接配置类型 {value.GetType().Name}。")
                };

                JsonPolymorphicWriter.Write(writer, value, type, options);
            }

            private static T Deserialize<T>(JsonElement root, JsonSerializerOptions options)
                where T : ConnectionJsonConfig
            {
                var result = root.Deserialize<T>(options);
                if (result == null)
                {
                    throw new JsonException($"反序列化连接配置 {typeof(T).Name} 得到 null。");
                }

                return result;
            }
        }
    }

    public sealed class PointJsonConfigConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert)
        {
            return typeToConvert == typeof(PointJsonConfig);
        }

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            return new PointJsonConfigConverter();
        }

        private sealed class PointJsonConfigConverter : JsonConverter<PointJsonConfig>
        {
            public override PointJsonConfig? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.Null)
                {
                    return null;
                }

                using var document = JsonDocument.ParseValue(ref reader);
                var root = document.RootElement;
                var type = JsonDiscriminatorReader.Read(root, "点位配置");
                switch (type)
                {
                    case "modbus":
                    {
                        var result = root.Deserialize<ModbusPointJsonConfig>(options);
                        return result ?? throw new JsonException("反序列化 Modbus 点位配置得到 null。");
                    }
                    case "s7":
                    {
                        var result = root.Deserialize<S7PointJsonConfig>(options);
                        return result ?? throw new JsonException("反序列化 S7 点位配置得到 null。");
                    }
                    default:
                        throw new JsonException($"未知点位配置类型 '{type}'，支持 modbus / s7。");
                }
            }

            public override void Write(Utf8JsonWriter writer, PointJsonConfig value, JsonSerializerOptions options)
            {
                if (value == null)
                {
                    writer.WriteNullValue();
                    return;
                }

                var type = value switch
                {
                    ModbusPointJsonConfig => "modbus",
                    S7PointJsonConfig => "s7",
                    _ => throw new JsonException($"不支持的点位配置类型 {value.GetType().Name}。")
                };

                JsonPolymorphicWriter.Write(writer, value, type, options);
            }
        }
    }

    internal static class JsonPolymorphicWriter
    {
        public static void Write(
            Utf8JsonWriter writer,
            object value,
            string discriminator,
            JsonSerializerOptions options)
        {
            var element = JsonSerializer.SerializeToElement(value, value.GetType(), options);
            writer.WriteStartObject();
            writer.WriteString("type", discriminator);
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, "type", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                property.WriteTo(writer);
            }

            writer.WriteEndObject();
        }
    }

    internal static class JsonDiscriminatorReader
    {
        public static string Read(JsonElement root, string context)
        {
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException($"{context}必须是 JSON 对象。");
            }

            foreach (var property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, "type", StringComparison.OrdinalIgnoreCase))
                {
                    if (property.Value.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(property.Value.GetString()))
                    {
                        throw new JsonException($"{context}的 type 字段必须是非空字符串。");
                    }

                    return property.Value.GetString()!;
                }
            }

            throw new JsonException($"{context}缺少 type 字段。");
        }
    }
}
