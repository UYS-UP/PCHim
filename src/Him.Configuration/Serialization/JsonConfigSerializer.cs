using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Him.Configuration.Serialization;
using Him.Configuration.Validation;

namespace Him.Configuration
{
    public static class JsonConfigSerializer
    {
        public static JsonSerializerOptions Options { get; } = CreateOptions();

        public static JsonSerializerOptions CreateOptions()
        {
            var options = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                WriteIndented = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
            };
            options.Converters.Add(new ConnectionJsonConfigConverterFactory());
            options.Converters.Add(new PointJsonConfigConverterFactory());
            options.Converters.Add(new JsonStringEnumConverter());
            return options;
        }

        public static ProjectJsonConfig Deserialize(string json)
        {
            if (json == null)
            {
                throw new ArgumentNullException(nameof(json));
            }

            var config = JsonSerializer.Deserialize<ProjectJsonConfig>(json, Options);
            if (config == null)
            {
                throw new JsonException("项目配置反序列化结果为 null。");
            }

            return config;
        }

        public static string Serialize(ProjectJsonConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            return JsonSerializer.Serialize(config, Options);
        }
    }

    public sealed class JsonConfigLoadResult
    {
        public JsonConfigLoadResult(ProjectJsonConfig? config, IReadOnlyList<ConfigValidationError> errors)
        {
            Config = config;
            Errors = errors;
        }

        public ProjectJsonConfig? Config { get; }

        public IReadOnlyList<ConfigValidationError> Errors { get; }

        public bool IsSuccess => Config != null && Errors.Count == 0;
    }

    public static class JsonConfigLoader
    {
        public static JsonConfigLoadResult Load(string json)
        {
            if (json == null)
            {
                return new JsonConfigLoadResult(
                    null,
                    new[] { new ConfigValidationError("$", "JSON 内容不能为空。") });
            }

            try
            {
                var config = JsonConfigSerializer.Deserialize(json);
                var errors = ProjectJsonConfigValidator.Validate(config);
                return new JsonConfigLoadResult(config, errors);
            }
            catch (JsonException ex)
            {
                return new JsonConfigLoadResult(
                    null,
                    new[] { new ConfigValidationError("$", ex.Message) });
            }
        }
    }
}
