using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ServidorMcp.Server.Analysis;
using ServidorMcp.Server.Models;

namespace ServidorMcp.Server.Services;

internal sealed class ProjectAnalysisService
{
    private static readonly IReadOnlySet<string> AllowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".csproj", ".sln", ".slnx", ".json", ".yaml", ".yml"
    };

    private static readonly IReadOnlySet<string> ConfigFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "appsettings.json",
        "appsettings.Development.json",
        "docker-compose.yml",
        "docker-compose.yaml"
    };

    public ProjectAnalysisResult Analyze(IEnumerable<string> projectPaths)
    {
        var projectSummaries = new List<ProjectSummary>();
        var controllerRoutes = new List<ControllerRouteInfo>();
        var dbInfos = new List<DbInfo>();
        var messagingInfos = new List<MessagingInfo>();
        var consumerInfos = new List<ConsumerInfo>();
        var externalClientInfos = new List<ExternalClientInfo>();

        var layerFolderCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var namingConventions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawPath in projectPaths)
        {
            var errors = new List<string>();
            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(rawPath);
            }
            catch
            {
                projectSummaries.Add(new ProjectSummary(rawPath, [], [], [], ["Path inválido."]));
                continue;
            }

            if (!Directory.Exists(fullPath))
            {
                projectSummaries.Add(new ProjectSummary(fullPath, [], [], [], ["Diretório não existe ou não acessível."]));
                continue;
            }

            IReadOnlyList<string> csprojFiles;
            try
            {
                csprojFiles = FileScanner.EnumerateInterestingFiles(fullPath, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".csproj" }, maxFiles: 200)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception ex)
            {
                errors.Add($"Falha ao enumerar .csproj: {ex.Message}");
                csprojFiles = [];
            }

            var targetFrameworks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var csproj in csprojFiles)
            {
                try
                {
                    var doc = XDocument.Load(csproj);
                    foreach (var tfm in ReadTargetFrameworks(doc))
                        targetFrameworks.Add(tfm);

                    foreach (var pkg in ReadPackageReferences(doc))
                    {
                        var msg = InferMessagingFromPackage(pkg);
                        if (msg is not null)
                            messagingInfos.Add(new MessagingInfo(Path.GetFileNameWithoutExtension(csproj), msg.Value.kind, [msg.Value.evidence]));

                        var client = InferClientFromPackage(pkg);
                        if (client is not null)
                            externalClientInfos.Add(new ExternalClientInfo(Path.GetFileNameWithoutExtension(csproj), client.Value.kind, client.Value.evidence));
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"Falha ao ler csproj '{csproj}': {ex.Message}");
                }
            }

            var topFolders = new List<string>();
            try
            {
                topFolders = Directory.EnumerateDirectories(fullPath)
                    .Select(Path.GetFileName)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Cast<string>()
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                    .Take(25)
                    .ToList();

                foreach (var folder in topFolders)
                {
                    if (IsLayerFolder(folder))
                        layerFolderCounts[folder] = layerFolderCounts.TryGetValue(folder, out var c) ? c + 1 : 1;
                }
            }
            catch (Exception ex)
            {
                errors.Add($"Falha ao listar pastas: {ex.Message}");
            }

            // Files scan (bounded)
            var interestingFiles = FileScanner.EnumerateInterestingFiles(fullPath, AllowedExtensions, maxFiles: FileScanner.DefaultMaxFilesPerRoot);

            // Controllers and routes
            foreach (var csFile in interestingFiles.Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
            {
                if (!FileScanner.TryReadAllText(csFile, FileScanner.DefaultMaxFileBytes, out var csText))
                    continue;

                foreach (var route in ControllerRouteHeuristics.ExtractRoutes(csText))
                {
                    controllerRoutes.Add(new ControllerRouteInfo(
                        Project: Path.GetFileName(fullPath),
                        Controller: route.Controller,
                        HttpMethod: route.HttpMethod,
                        Route: route.Route,
                        SourceFile: MakeRelative(fullPath, csFile)));
                }

                foreach (var consumer in ConsumerHeuristics.ExtractConsumers(csText))
                {
                    consumerInfos.Add(new ConsumerInfo(
                        Project: Path.GetFileName(fullPath),
                        Name: consumer.Name,
                        Evidence: $"{consumer.Kind} ({MakeRelative(fullPath, csFile)})"));
                }

                foreach (var client in ExternalClientHeuristics.ExtractClients(csText))
                {
                    externalClientInfos.Add(new ExternalClientInfo(
                        Project: Path.GetFileName(fullPath),
                        Kind: client.Kind,
                        Evidence: $"{client.Evidence} ({MakeRelative(fullPath, csFile)})"));
                }

                if (csText.Contains("IRepository", StringComparison.Ordinal) || csText.Contains("Repository", StringComparison.Ordinal))
                    namingConventions.Add("Uso de sufixo 'Repository' detectado");
                if (csText.Contains("Service", StringComparison.Ordinal))
                    namingConventions.Add("Uso de sufixo 'Service' detectado");
                if (csText.Contains("Handler", StringComparison.Ordinal))
                    namingConventions.Add("Uso de sufixo 'Handler' detectado");
            }

            // Configs and DB inference
            var configCandidates = interestingFiles
                .Where(f => ConfigFileNames.Contains(Path.GetFileName(f)) || f.Contains("appsettings", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".yml", StringComparison.OrdinalIgnoreCase))
                .Take(200)
                .ToList();

            var dbEvidenceKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string? dbSampleMasked = null;
            string dbProvider = "não identificado";

            foreach (var cfg in configCandidates)
            {
                if (!FileScanner.TryReadAllText(cfg, FileScanner.DefaultMaxFileBytes, out var content))
                    continue;

                var masked = SecretMasker.MaskSecrets(content);

                if (cfg.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryExtractConnectionStringsFromJson(masked, out var connStrings))
                    {
                        foreach (var (name, value) in connStrings)
                        {
                            dbEvidenceKeys.Add($"ConnectionStrings:{name}");
                            dbProvider = BetterDbProvider(dbProvider, InferDbProvider(value));
                            dbSampleMasked ??= value;
                        }
                    }
                }

                // Generic provider inference
                var providerFromText = InferDbProvider(masked);
                dbProvider = BetterDbProvider(dbProvider, providerFromText);

                if (dbSampleMasked is null && LooksLikeConnectionString(masked))
                    dbSampleMasked = TakeFirstConnectionString(masked);
            }

            if (dbEvidenceKeys.Count > 0 || dbProvider != "não identificado")
            {
                dbInfos.Add(new DbInfo(
                    Project: Path.GetFileName(fullPath),
                    Provider: dbProvider,
                    Keys: dbEvidenceKeys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList(),
                    SampleMasked: dbSampleMasked));
            }

            projectSummaries.Add(new ProjectSummary(
                RootPath: fullPath,
                CsprojFiles: csprojFiles.Select(p => MakeRelative(fullPath, p)).ToList(),
                TargetFrameworks: targetFrameworks.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList(),
                TopFolders: topFolders,
                Errors: errors));
        }

        var conventions = new ConventionSummary(
            LayerFolders: layerFolderCounts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => kv.Key).Take(12).ToList(),
            NamingConventions: namingConventions.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).Take(12).ToList());

        return new ProjectAnalysisResult(
            Projects: projectSummaries,
            Controllers: controllerRoutes.Take(500).ToList(),
            Databases: dbInfos,
            Messaging: messagingInfos.DistinctBy(m => (m.Project, m.Kind)).Take(50).ToList(),
            Consumers: consumerInfos.DistinctBy(c => (c.Project, c.Name)).Take(100).ToList(),
            ExternalClients: externalClientInfos.DistinctBy(c => (c.Project, c.Kind, c.Evidence)).Take(150).ToList(),
            Conventions: conventions);
    }

    private static string MakeRelative(string root, string path)
    {
        try
        {
            var rel = Path.GetRelativePath(root, path);
            return rel.Replace('\\', '/');
        }
        catch
        {
            return path;
        }
    }

    private static IEnumerable<string> ReadTargetFrameworks(XDocument doc)
    {
        XNamespace ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;

        var tfm = doc.Descendants(ns + "TargetFramework").FirstOrDefault()?.Value;
        if (!string.IsNullOrWhiteSpace(tfm))
            yield return tfm.Trim();

        var tfms = doc.Descendants(ns + "TargetFrameworks").FirstOrDefault()?.Value;
        if (!string.IsNullOrWhiteSpace(tfms))
        {
            foreach (var v in tfms.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                yield return v;
        }
    }

    private static IEnumerable<string> ReadPackageReferences(XDocument doc)
    {
        XNamespace ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;
        foreach (var pr in doc.Descendants(ns + "PackageReference"))
        {
            var include = pr.Attribute("Include")?.Value;
            if (!string.IsNullOrWhiteSpace(include))
                yield return include;
        }
    }

    private static bool TryExtractConnectionStringsFromJson(string json, out Dictionary<string, string> connectionStrings)
    {
        connectionStrings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("ConnectionStrings", out var csObj) || csObj.ValueKind != JsonValueKind.Object)
                return false;

            foreach (var prop in csObj.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                    connectionStrings[prop.Name] = prop.Value.GetString() ?? string.Empty;
            }

            return connectionStrings.Count > 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool LooksLikeConnectionString(string text) =>
        text.Contains("Host=", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("Server=", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("Data Source=", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("Username=", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("User Id=", StringComparison.OrdinalIgnoreCase);

    private static string? TakeFirstConnectionString(string text)
    {
        var match = Regex.Match(text, @"(?:(Host|Server|Data Source)\s*=\s*[^\r\n;]+;[^\r\n]+)", RegexOptions.IgnoreCase);
        return match.Success ? match.Value : null;
    }

    private static string InferDbProvider(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "não identificado";

        var t = text;
        if (t.Contains("postgres", StringComparison.OrdinalIgnoreCase) || t.Contains("Host=", StringComparison.OrdinalIgnoreCase) && t.Contains("Username=", StringComparison.OrdinalIgnoreCase))
            return "PostgreSQL";
        if (t.Contains("Server=", StringComparison.OrdinalIgnoreCase) && t.Contains("Initial Catalog=", StringComparison.OrdinalIgnoreCase))
            return "SQL Server";
        if (t.Contains("mysql", StringComparison.OrdinalIgnoreCase) || (t.Contains("Server=", StringComparison.OrdinalIgnoreCase) && t.Contains("Uid=", StringComparison.OrdinalIgnoreCase)))
            return "MySQL";
        if (t.Contains("mongodb", StringComparison.OrdinalIgnoreCase))
            return "MongoDB";
        if (t.Contains("redis", StringComparison.OrdinalIgnoreCase))
            return "Redis";

        return "não identificado";
    }

    private static string BetterDbProvider(string current, string candidate)
    {
        if (current == "não identificado")
            return candidate;
        if (candidate == "não identificado")
            return current;
        if (string.Equals(current, candidate, StringComparison.OrdinalIgnoreCase))
            return current;

        // Divergência: preserve ambos (pode haver múltiplos serviços/DBs)
        return $"{current} + {candidate}";
    }

    private static bool IsLayerFolder(string folder) =>
        folder.Equals("Domain", StringComparison.OrdinalIgnoreCase) ||
        folder.Equals("Application", StringComparison.OrdinalIgnoreCase) ||
        folder.Equals("Infrastructure", StringComparison.OrdinalIgnoreCase) ||
        folder.Equals("Infra", StringComparison.OrdinalIgnoreCase) ||
        folder.Equals("Api", StringComparison.OrdinalIgnoreCase) ||
        folder.Equals("Presentation", StringComparison.OrdinalIgnoreCase) ||
        folder.Equals("Web", StringComparison.OrdinalIgnoreCase) ||
        folder.Equals("src", StringComparison.OrdinalIgnoreCase) ||
        folder.Equals("internal", StringComparison.OrdinalIgnoreCase);

    private static (string kind, string evidence)? InferMessagingFromPackage(string pkg)
    {
        if (pkg.Equals("Confluent.Kafka", StringComparison.OrdinalIgnoreCase))
            return ("Kafka", "PackageReference: Confluent.Kafka");
        if (pkg.StartsWith("Azure.Messaging.ServiceBus", StringComparison.OrdinalIgnoreCase))
            return ("Azure Service Bus", $"PackageReference: {pkg}");
        if (pkg.Equals("RabbitMQ.Client", StringComparison.OrdinalIgnoreCase))
            return ("RabbitMQ", "PackageReference: RabbitMQ.Client");
        if (pkg.StartsWith("MassTransit", StringComparison.OrdinalIgnoreCase))
            return ("MassTransit", $"PackageReference: {pkg}");
        if (pkg.StartsWith("Amazon.SQS", StringComparison.OrdinalIgnoreCase) || pkg.StartsWith("AWSSDK.SQS", StringComparison.OrdinalIgnoreCase))
            return ("SQS", $"PackageReference: {pkg}");

        return null;
    }

    private static (string kind, string evidence)? InferClientFromPackage(string pkg)
    {
        if (pkg.StartsWith("Refit", StringComparison.OrdinalIgnoreCase))
            return ("Refit", $"PackageReference: {pkg}");
        if (pkg.StartsWith("Grpc.Net.Client", StringComparison.OrdinalIgnoreCase) || pkg.StartsWith("Grpc.AspNetCore", StringComparison.OrdinalIgnoreCase))
            return ("gRPC", $"PackageReference: {pkg}");

        return null;
    }
}

internal static class ControllerRouteHeuristics
{
    internal sealed record RouteExtraction(string Controller, string HttpMethod, string Route);

    private static readonly Regex ClassRegex = new(@"\bclass\s+(?<name>\w+)\s*:\s*(?<base>ControllerBase|Controller)\b", RegexOptions.Compiled);
    private static readonly Regex RouteAttrRegex = new("\\[\\s*Route\\s*\\(\\s*\\\"(?<route>[^\\\"]+)\\\"\\s*\\)\\s*\\]", RegexOptions.Compiled);
    private static readonly Regex HttpAttrRegex = new("\\[\\s*Http(?<verb>Get|Post|Put|Delete|Patch)\\s*(\\(\\s*\\\"(?<route>[^\\\"]*)\\\"\\s*\\))?\\s*\\]", RegexOptions.Compiled);

    public static IEnumerable<RouteExtraction> ExtractRoutes(string csText)
    {
        // Heurística simples (não é parser de C#): suficiente p/ MVP.
        var lines = csText.Split('\n');
        var pendingAttrs = new List<string>(8);
        string? controller = null;
        string? baseRoute = null;

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith("["))
            {
                pendingAttrs.Add(line);
                continue;
            }

            var classMatch = ClassRegex.Match(line);
            if (classMatch.Success)
            {
                controller = classMatch.Groups["name"].Value;
                baseRoute = pendingAttrs.Select(a => RouteAttrRegex.Match(a)).FirstOrDefault(m => m.Success)?.Groups["route"].Value;
                pendingAttrs.Clear();
                continue;
            }

            if (controller is null)
            {
                pendingAttrs.Clear();
                continue;
            }

            // method: look for Http* attributes collected right before method signature
            if (pendingAttrs.Count > 0 && (line.Contains("(") && line.Contains(")") && (line.Contains("public") || line.Contains("internal") || line.Contains("private"))))
            {
                foreach (var attr in pendingAttrs)
                {
                    var http = HttpAttrRegex.Match(attr);
                    if (!http.Success)
                        continue;

                    var verb = http.Groups["verb"].Value.ToUpperInvariant();
                    var methodRoute = http.Groups["route"].Value;

                    var combined = CombineRoutes(baseRoute, methodRoute);
                    yield return new RouteExtraction(controller, verb, combined);
                }

                pendingAttrs.Clear();
            }
            else if (!line.StartsWith("["))
            {
                // reset if we hit non-attribute code without matching method
                if (pendingAttrs.Count > 0 && !line.StartsWith("//"))
                    pendingAttrs.Clear();
            }
        }
    }

    private static string CombineRoutes(string? baseRoute, string? methodRoute)
    {
        var b = (baseRoute ?? string.Empty).Trim().Trim('/');
        var m = (methodRoute ?? string.Empty).Trim().Trim('/');

        if (string.IsNullOrWhiteSpace(b) && string.IsNullOrWhiteSpace(m))
            return "/";
        if (string.IsNullOrWhiteSpace(b))
            return "/" + m;
        if (string.IsNullOrWhiteSpace(m))
            return "/" + b;

        return "/" + b + "/" + m;
    }
}

internal static class ConsumerHeuristics
{
    internal sealed record ConsumerExtraction(string Name, string Kind);

    private static readonly Regex BackgroundServiceRegex = new(@"\bclass\s+(?<name>\w+)\s*:\s*BackgroundService\b", RegexOptions.Compiled);
    private static readonly Regex HostedServiceRegex = new(@"\bclass\s+(?<name>\w+)\s*:\s*IHostedService\b", RegexOptions.Compiled);
    private static readonly Regex MassTransitConsumerRegex = new(@"\bclass\s+(?<name>\w+)\s*:\s*IConsumer\s*<", RegexOptions.Compiled);

    public static IEnumerable<ConsumerExtraction> ExtractConsumers(string csText)
    {
        var m1 = BackgroundServiceRegex.Match(csText);
        if (m1.Success) yield return new ConsumerExtraction(m1.Groups["name"].Value, "BackgroundService");

        var m2 = HostedServiceRegex.Match(csText);
        if (m2.Success) yield return new ConsumerExtraction(m2.Groups["name"].Value, "IHostedService");

        var m3 = MassTransitConsumerRegex.Match(csText);
        if (m3.Success) yield return new ConsumerExtraction(m3.Groups["name"].Value, "MassTransit IConsumer<T>");
    }
}

internal static class ExternalClientHeuristics
{
    internal sealed record ClientExtraction(string Kind, string Evidence);

    public static IEnumerable<ClientExtraction> ExtractClients(string csText)
    {
        if (csText.Contains("AddHttpClient", StringComparison.Ordinal))
            yield return new ClientExtraction("HttpClientFactory", "AddHttpClient");
        if (csText.Contains("HttpClient", StringComparison.Ordinal))
            yield return new ClientExtraction("HttpClient", "HttpClient");
        if (csText.Contains("Refit", StringComparison.Ordinal))
            yield return new ClientExtraction("Refit", "Refit");
        if (csText.Contains("GrpcChannel", StringComparison.Ordinal) || csText.Contains("GrpcClient", StringComparison.Ordinal))
            yield return new ClientExtraction("gRPC", "GrpcChannel/GrpcClient");
    }
}
