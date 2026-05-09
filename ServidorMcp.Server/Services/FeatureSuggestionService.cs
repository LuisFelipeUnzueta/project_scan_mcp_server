using System.Text;
using System.Text.Json;
using ServidorMcp.Server.Analysis;
using ServidorMcp.Server.Models;

namespace ServidorMcp.Server.Services;

internal sealed class FeatureSuggestionService
{
    private readonly ProjectAnalysisService _analysisService = new();

    public string AnalyzeProjectsMarkdown(AnalyzeProjectsRequest request)
    {
        var analysis = _analysisService.Analyze(request.ProjectPaths);
        return RenderAnalysisMarkdown(analysis, request.Answers);
    }

    public string AnalyzeAndSuggestMarkdown(AnalyzeAndSuggestRequest request)
    {
        var analysis = _analysisService.Analyze(request.ProjectPaths);
        return RenderFullSuggestionMarkdown(analysis, request);
    }

    public static string RenderQuestionsMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Questionário (5 perguntas)");
        sb.AppendLine();
        sb.AppendLine("1. Quais são as rotas das controllers?");
        sb.AppendLine("2. Qual o banco de dados?");
        sb.AppendLine("3. Qual estrutura de eventos: Kafka, service bus, nenhum?");
        sb.AppendLine("4. Possui consumer? Quais?");
        sb.AppendLine("5. Consulta clients externos? Quais?");
        sb.AppendLine();
        sb.AppendLine("## Exemplo de payload (answers)");
        sb.AppendLine("```json");
        sb.AppendLine(JsonSerializer.Serialize(new
        {
            controllerRoutes = "GET /api/categories; POST /api/categories; PUT /api/categories/{id}; DELETE /api/categories/{id}",
            database = "PostgreSQL",
            events = "Kafka",
            consumers = "Consumer de TransactionCreated",
            externalClients = "Client HTTP para Serviço de Usuários"
        }, new JsonSerializerOptions { WriteIndented = true }));
        sb.AppendLine("```");
        return sb.ToString();
    }

    private static string RenderAnalysisMarkdown(ProjectAnalysisResult analysis, UserAnswers answers)
    {
        var sb = new StringBuilder();

        sb.AppendLine("# Resumo");
        sb.AppendLine($"- Paths analisados: {analysis.Projects.Count}");
        sb.AppendLine($"- Controllers/rotas detectadas: {analysis.Controllers.Count}");
        sb.AppendLine($"- DBs detectados: {analysis.Databases.Count}");
        sb.AppendLine($"- Mensageria detectada: {analysis.Messaging.Count}");
        sb.AppendLine($"- Consumers detectados: {analysis.Consumers.Count}");
        sb.AppendLine($"- Clients externos detectados: {analysis.ExternalClients.Count}");
        sb.AppendLine();

        sb.AppendLine("# Respostas do usuário (5 perguntas)");
        sb.AppendLine($"- Rotas informadas: {SecretMasker.MaskSecrets(answers.ControllerRoutes)}");
        sb.AppendLine($"- Banco informado: {SecretMasker.MaskSecrets(answers.Database)}");
        sb.AppendLine($"- Eventos informados: {SecretMasker.MaskSecrets(answers.Events)}");
        sb.AppendLine($"- Consumers informados: {SecretMasker.MaskSecrets(answers.Consumers)}");
        sb.AppendLine($"- Clients externos informados: {SecretMasker.MaskSecrets(answers.ExternalClients)}");
        sb.AppendLine();

        sb.AppendLine("# Padrões encontrados nos projetos de referência");
        sb.AppendLine("## Estrutura de pastas (camadas mais frequentes)");
        if (analysis.Conventions.LayerFolders.Count == 0)
            sb.AppendLine("- não identificado (pasta raiz sem convenções claras)");
        else
            sb.AppendLine($"- {string.Join(", ", analysis.Conventions.LayerFolders)}");
        sb.AppendLine();

        sb.AppendLine("## Convenções de nomes (heurísticas)");
        if (analysis.Conventions.NamingConventions.Count == 0)
            sb.AppendLine("- não identificado");
        else
        {
            foreach (var c in analysis.Conventions.NamingConventions)
                sb.AppendLine($"- {c}");
        }
        sb.AppendLine();

        sb.AppendLine("## Diagnóstico detectado (consolidado)");
        sb.AppendLine("### Rotas detectadas (amostra)");
        if (analysis.Controllers.Count == 0)
        {
            sb.AppendLine("- não identificado");
        }
        else
        {
            foreach (var r in analysis.Controllers.Take(25))
                sb.AppendLine($"- {r.HttpMethod} {r.Route} — {r.Controller} ({r.SourceFile})");
            if (analysis.Controllers.Count > 25)
                sb.AppendLine($"- ... (+{analysis.Controllers.Count - 25} rotas)");
        }
        sb.AppendLine();

        sb.AppendLine("### Banco de dados");
        if (analysis.Databases.Count == 0)
        {
            sb.AppendLine("- não identificado (nenhuma ConnectionStrings/appsettings encontrado ou inferência fraca)");
        }
        else
        {
            foreach (var db in analysis.Databases)
            {
                sb.AppendLine($"- {db.Project}: {db.Provider}");
                if (db.Keys.Count > 0)
                    sb.AppendLine($"  - Keys: {string.Join(", ", db.Keys)}");
                if (!string.IsNullOrWhiteSpace(db.SampleMasked))
                    sb.AppendLine($"  - Exemplo (mascarado): {db.SampleMasked}");
            }
        }
        sb.AppendLine();

        sb.AppendLine("### Mensageria/eventos");
        if (analysis.Messaging.Count == 0)
            sb.AppendLine("- não identificado");
        else
            foreach (var m in analysis.Messaging)
                sb.AppendLine($"- {m.Project}: {m.Kind} ({string.Join("; ", m.Evidence)})");
        sb.AppendLine();

        sb.AppendLine("### Consumers");
        if (analysis.Consumers.Count == 0)
            sb.AppendLine("- não identificado");
        else
            foreach (var c in analysis.Consumers.Take(25))
                sb.AppendLine($"- {c.Project}: {c.Name} — {c.Evidence}");
        if (analysis.Consumers.Count > 25)
            sb.AppendLine($"- ... (+{analysis.Consumers.Count - 25})");
        sb.AppendLine();

        sb.AppendLine("### Clients externos");
        if (analysis.ExternalClients.Count == 0)
            sb.AppendLine("- não identificado");
        else
            foreach (var c in analysis.ExternalClients.Take(25))
                sb.AppendLine($"- {c.Project}: {c.Kind} — {c.Evidence}");
        if (analysis.ExternalClients.Count > 25)
            sb.AppendLine($"- ... (+{analysis.ExternalClients.Count - 25})");
        sb.AppendLine();

        return sb.ToString();
    }

    private static string RenderFullSuggestionMarkdown(ProjectAnalysisResult analysis, AnalyzeAndSuggestRequest request)
    {
        var answers = request.Answers;
        var sb = new StringBuilder();

        // (1) Resumo
        sb.AppendLine("# 1) Resumo");
        sb.AppendLine($"- O que foi analisado: {analysis.Projects.Count} paths");
        sb.AppendLine($"- Detectado: {analysis.Controllers.Count} rotas; {analysis.Databases.Count} sinais de DB; {analysis.Messaging.Count} sinais de eventos; {analysis.Consumers.Count} consumers; {analysis.ExternalClients.Count} clients");
        sb.AppendLine("- Não detectado: itens ausentes serão marcados como 'não identificado' e sugerido onde olhar");
        sb.AppendLine();

        // (2) Respostas do usuário
        sb.AppendLine("# 2) Respostas do usuário (5 perguntas)");
        sb.AppendLine($"- Rotas das controllers: {SecretMasker.MaskSecrets(answers.ControllerRoutes)}");
        sb.AppendLine($"- Banco de dados: {SecretMasker.MaskSecrets(answers.Database)}");
        sb.AppendLine($"- Eventos/mensageria: {SecretMasker.MaskSecrets(answers.Events)}");
        sb.AppendLine($"- Consumers: {SecretMasker.MaskSecrets(answers.Consumers)}");
        sb.AppendLine($"- Clients externos: {SecretMasker.MaskSecrets(answers.ExternalClients)}");
        sb.AppendLine();

        // (3) Padrões encontrados
        sb.AppendLine("# 3) Padrões encontrados nos projetos de referência");
        sb.AppendLine("## Estrutura de pastas");
        sb.AppendLine(analysis.Conventions.LayerFolders.Count == 0
            ? "- não identificado"
            : $"- Camadas mais frequentes: {string.Join(", ", analysis.Conventions.LayerFolders)}");
        sb.AppendLine();

        sb.AppendLine("## Convenções de nomes");
        if (analysis.Conventions.NamingConventions.Count == 0)
            sb.AppendLine("- não identificado");
        else
            foreach (var c in analysis.Conventions.NamingConventions)
                sb.AppendLine($"- {c}");
        sb.AppendLine();

        sb.AppendLine("## Diagnóstico técnico (detectado)");
        sb.AppendLine("- Rotas detectadas: " + (analysis.Controllers.Count == 0 ? "não identificado" : $"{analysis.Controllers.Count} (amostra abaixo)"));
        foreach (var r in analysis.Controllers.Take(15))
            sb.AppendLine($"  - {r.HttpMethod} {r.Route} — {r.Controller} ({r.SourceFile})");
        if (analysis.Controllers.Count > 15)
            sb.AppendLine($"  - ... (+{analysis.Controllers.Count - 15})");

        sb.AppendLine("- Banco detectado: " + (analysis.Databases.Count == 0 ? "não identificado" : string.Join(" | ", analysis.Databases.Select(d => $"{d.Project}: {d.Provider}"))));
        sb.AppendLine("- Eventos detectados: " + (analysis.Messaging.Count == 0 ? "não identificado" : string.Join(" | ", analysis.Messaging.Select(m => $"{m.Project}: {m.Kind}"))));
        sb.AppendLine();

        // (4) Sugestão de implementação
        sb.AppendLine("# 4) Sugestão de implementação da feature");
        sb.AppendLine($"**Feature solicitada:** {SecretMasker.MaskSecrets(request.FeatureRequest)}");
        sb.AppendLine();

        var layerHint = analysis.Conventions.LayerFolders.Count > 0
            ? string.Join("/", analysis.Conventions.LayerFolders.Take(3))
            : "Domain/Application/Infrastructure/Api";

        sb.AppendLine("## Pastas/arquivos a criar (sugestão)");
        sb.AppendLine("- Domain/");
        sb.AppendLine("  - Entities/<Entity>.cs");
        sb.AppendLine("  - ValueObjects/<ValueObject>.cs (se aplicável)");
        sb.AppendLine("  - Events/<Event>.cs (se houver publicação)");
        sb.AppendLine("  - Repositories/I<Entity>Repository.cs");
        sb.AppendLine("- Application/");
        sb.AppendLine("  - Dtos/<Dto>.cs");
        sb.AppendLine("  - Commands/<Command>.cs");
        sb.AppendLine("  - Handlers/<Handler>.cs");
        sb.AppendLine("- Infrastructure/");
        sb.AppendLine("  - Persistence/<DbContext|Dapper>/... (conforme padrão detectado)");
        sb.AppendLine("  - Messaging/<Producer|Publisher>.cs (se aplicável)");
        sb.AppendLine("  - Clients/<ExternalClient>.cs (se aplicável)");
        sb.AppendLine("- Api/");
        sb.AppendLine("  - Controllers/<Feature>Controller.cs");
        sb.AppendLine();
        sb.AppendLine($"Observação: ajuste os nomes para combinar com a convenção predominante detectada ({layerHint}).");
        sb.AppendLine();

        sb.AppendLine("## Endpoints");
        sb.AppendLine("- Use as rotas informadas pelo usuário como fonte de verdade, e alinhe com as rotas detectadas nos projetos.");
        sb.AppendLine($"- Rotas informadas: {SecretMasker.MaskSecrets(answers.ControllerRoutes)}");
        sb.AppendLine();

        sb.AppendLine("## Integrações");
        sb.AppendLine("- DB: " + (analysis.Databases.Count == 0 ? SecretMasker.MaskSecrets(answers.Database) : string.Join(" | ", analysis.Databases.Select(d => d.Provider))));
        sb.AppendLine("- Eventos: " + (analysis.Messaging.Count == 0 ? SecretMasker.MaskSecrets(answers.Events) : string.Join(" | ", analysis.Messaging.Select(m => m.Kind))));
        sb.AppendLine("- Consumers: " + (analysis.Consumers.Count == 0 ? SecretMasker.MaskSecrets(answers.Consumers) : string.Join(" | ", analysis.Consumers.Select(c => c.Name).Take(5))));
        sb.AppendLine("- Clients externos: " + (analysis.ExternalClients.Count == 0 ? SecretMasker.MaskSecrets(answers.ExternalClients) : string.Join(" | ", analysis.ExternalClients.Select(c => c.Kind).Distinct().Take(5))));
        sb.AppendLine();

        // (5) Trechos de código
        sb.AppendLine("# 5) Trechos de código");
        sb.AppendLine("Abaixo está um esqueleto mínimo (adapte para o padrão detectado: Result Pattern, MediatR, etc.).");
        sb.AppendLine();

        sb.AppendLine("## Controller (exemplo)");
        sb.AppendLine("```csharp");
        sb.AppendLine("using Microsoft.AspNetCore.Mvc;");
        sb.AppendLine();
        sb.AppendLine("[ApiController]");
        sb.AppendLine("[Route(\"api/[controller]\")]");
        sb.AppendLine("public sealed class FeatureController : ControllerBase");
        sb.AppendLine("{");
        sb.AppendLine("    [HttpPost]");
        sb.AppendLine("    public async Task<IActionResult> Create([FromBody] CreateFeatureRequest request, CancellationToken ct)");
        sb.AppendLine("    {");
        sb.AppendLine("        // TODO: chamar Application layer");
        sb.AppendLine("        return Created(string.Empty, new { id = Guid.NewGuid() });");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("public sealed record CreateFeatureRequest(string Name);");
        sb.AppendLine("```");
        sb.AppendLine();

        sb.AppendLine("## Domain (entidade + evento)");
        sb.AppendLine("```csharp");
        sb.AppendLine("public sealed class Feature");
        sb.AppendLine("{");
        sb.AppendLine("    public Guid Id { get; }");
        sb.AppendLine("    public string Name { get; private set; }");
        sb.AppendLine();
        sb.AppendLine("    public Feature(Guid id, string name)");
        sb.AppendLine("    {");
        sb.AppendLine("        Id = id;");
        sb.AppendLine("        Name = name;");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("public sealed record FeatureCreated(Guid FeatureId, DateTimeOffset OccurredAt);");
        sb.AppendLine("```");
        sb.AppendLine();

        sb.AppendLine("## Application (command + handler)");
        sb.AppendLine("```csharp");
        sb.AppendLine("public sealed record CreateFeatureCommand(string Name);");
        sb.AppendLine();
        sb.AppendLine("public interface IFeatureRepository");
        sb.AppendLine("{");
        sb.AppendLine("    Task AddAsync(Feature feature, CancellationToken ct);");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("public interface IEventPublisher");
        sb.AppendLine("{");
        sb.AppendLine("    Task PublishAsync<T>(T message, CancellationToken ct);");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("public sealed class CreateFeatureHandler");
        sb.AppendLine("{");
        sb.AppendLine("    private readonly IFeatureRepository _repo;");
        sb.AppendLine("    private readonly IEventPublisher _publisher;");
        sb.AppendLine();
        sb.AppendLine("    public CreateFeatureHandler(IFeatureRepository repo, IEventPublisher publisher)");
        sb.AppendLine("    {");
        sb.AppendLine("        _repo = repo;");
        sb.AppendLine("        _publisher = publisher;");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    public async Task<Guid> HandleAsync(CreateFeatureCommand cmd, CancellationToken ct)");
        sb.AppendLine("    {");
        sb.AppendLine("        var feature = new Feature(Guid.NewGuid(), cmd.Name);");
        sb.AppendLine("        await _repo.AddAsync(feature, ct);");
        sb.AppendLine("        await _publisher.PublishAsync(new FeatureCreated(feature.Id, DateTimeOffset.UtcNow), ct);");
        sb.AppendLine("        return feature.Id;");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine("```");
        sb.AppendLine();

        sb.AppendLine("## Próximos passos recomendados");
        sb.AppendLine("- Validar as rotas finais com os controllers existentes detectados.");
        sb.AppendLine("- Confirmar provider/ORM (EF Core vs Dapper) olhando: Startup/DI + projetos Infrastructure.");
        sb.AppendLine("- Confirmar mensageria real (Kafka/ASB/Rabbit) olhando: packages + configuração de producer/consumer.");

        return sb.ToString();
    }
}
