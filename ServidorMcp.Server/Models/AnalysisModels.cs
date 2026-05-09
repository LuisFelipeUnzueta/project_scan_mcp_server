using System.Text.Json.Serialization;

namespace ServidorMcp.Server.Models;

public sealed record ControllerRouteInfo(
    [property: JsonPropertyName("project")] string Project,
    [property: JsonPropertyName("controller")] string Controller,
    [property: JsonPropertyName("httpMethod")] string HttpMethod,
    [property: JsonPropertyName("route")] string Route,
    [property: JsonPropertyName("sourceFile")] string SourceFile);

public sealed record DbInfo(
    [property: JsonPropertyName("project")] string Project,
    [property: JsonPropertyName("provider")] string Provider,
    [property: JsonPropertyName("keys")] IReadOnlyList<string> Keys,
    [property: JsonPropertyName("sampleMasked")] string? SampleMasked);

public sealed record MessagingInfo(
    [property: JsonPropertyName("project")] string Project,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("evidence")] IReadOnlyList<string> Evidence);

public sealed record ConsumerInfo(
    [property: JsonPropertyName("project")] string Project,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("evidence")] string Evidence);

public sealed record ExternalClientInfo(
    [property: JsonPropertyName("project")] string Project,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("evidence")] string Evidence);

public sealed record ProjectSummary(
    [property: JsonPropertyName("rootPath")] string RootPath,
    [property: JsonPropertyName("csprojFiles")] IReadOnlyList<string> CsprojFiles,
    [property: JsonPropertyName("targetFrameworks")] IReadOnlyList<string> TargetFrameworks,
    [property: JsonPropertyName("topFolders")] IReadOnlyList<string> TopFolders,
    [property: JsonPropertyName("errors")] IReadOnlyList<string> Errors);

public sealed record ConventionSummary(
    [property: JsonPropertyName("layerFolders")] IReadOnlyList<string> LayerFolders,
    [property: JsonPropertyName("namingConventions")] IReadOnlyList<string> NamingConventions);

public sealed record ProjectAnalysisResult(
    [property: JsonPropertyName("projects")] IReadOnlyList<ProjectSummary> Projects,
    [property: JsonPropertyName("controllers")] IReadOnlyList<ControllerRouteInfo> Controllers,
    [property: JsonPropertyName("databases")] IReadOnlyList<DbInfo> Databases,
    [property: JsonPropertyName("messaging")] IReadOnlyList<MessagingInfo> Messaging,
    [property: JsonPropertyName("consumers")] IReadOnlyList<ConsumerInfo> Consumers,
    [property: JsonPropertyName("externalClients")] IReadOnlyList<ExternalClientInfo> ExternalClients,
    [property: JsonPropertyName("conventions")] ConventionSummary Conventions);
