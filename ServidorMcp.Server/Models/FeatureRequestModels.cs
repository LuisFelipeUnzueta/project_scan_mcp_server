using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace ServidorMcp.Server.Models;

public sealed record UserAnswers(
    [property: Required, JsonPropertyName("controllerRoutes")] string ControllerRoutes,
    [property: Required, JsonPropertyName("database")] string Database,
    [property: Required, JsonPropertyName("events")] string Events,
    [property: Required, JsonPropertyName("consumers")] string Consumers,
    [property: Required, JsonPropertyName("externalClients")] string ExternalClients);

public sealed record AnalyzeProjectsRequest(
    [property: Required, JsonPropertyName("projectPaths")] string[] ProjectPaths,
    [property: Required, JsonPropertyName("answers")] UserAnswers Answers);

public sealed record AnalyzeAndSuggestRequest(
    [property: Required, JsonPropertyName("projectPaths")] string[] ProjectPaths,
    [property: Required, JsonPropertyName("featureRequest")] string FeatureRequest,
    [property: Required, JsonPropertyName("answers")] UserAnswers Answers);
