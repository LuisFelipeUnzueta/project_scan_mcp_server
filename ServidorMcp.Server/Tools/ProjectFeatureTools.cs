using System.ComponentModel;
using ModelContextProtocol.Server;
using ServidorMcp.Server.Models;
using ServidorMcp.Server.Services;

namespace ServidorMcp.Server.Tools;

[McpServerToolType]
public static class ProjectFeatureTools
{
    private static readonly FeatureSuggestionService Service = new();

    [McpServerTool, Description("Retorna as 5 perguntas que o usuário deve responder antes de pedir a sugestão de implementação.")]
    public static string GetFeatureQuestions() => FeatureSuggestionService.RenderQuestionsMarkdown();

    [McpServerTool, Description("Analisa projetos .NET locais (somente leitura) para inferir rotas, DB, eventos, consumers e clients externos, retornando diagnóstico em Markdown.")]
    public static string AnalyzeProjects(AnalyzeProjectsRequest request)
    {
        Validate(request.ProjectPaths, request.Answers);
        return Service.AnalyzeProjectsMarkdown(request);
    }

    [McpServerTool, Description("Analisa projetos .NET locais (somente leitura) e sugere uma implementação de feature alinhada às convenções detectadas, retornando um guia em Markdown.")]
    public static string SuggestFeatureImplementation(AnalyzeAndSuggestRequest request)
    {
        Validate(request.ProjectPaths, request.Answers);
        if (string.IsNullOrWhiteSpace(request.FeatureRequest))
            throw new ArgumentException("featureRequest é obrigatório.");

        return Service.AnalyzeAndSuggestMarkdown(request);
    }

    [McpServerTool(Name = "analyze_and_suggest_feature", ReadOnly = true, Idempotent = true, Destructive = false),
     Description("Tool única (all-in-one) que recebe projectPaths + featureRequest + answers e retorna a sugestão completa em Markdown.")]
    public static string AnalyzeAndSuggestFeature(
        [Description("Payload contendo projectPaths, featureRequest e answers (5 perguntas).")]
        AnalyzeAndSuggestRequest request)
    {
        // Mesma lógica do prompt de referência: análise + sugestão em uma chamada.
        return SuggestFeatureImplementation(request);
    }

    private static void Validate(string[] projectPaths, UserAnswers answers)
    {
        if (projectPaths is null || projectPaths.Length == 0)
            throw new ArgumentException("projectPaths deve conter ao menos 1 path.");

        if (answers is null)
            throw new ArgumentException("answers é obrigatório.");

        if (string.IsNullOrWhiteSpace(answers.ControllerRoutes) ||
            string.IsNullOrWhiteSpace(answers.Database) ||
            string.IsNullOrWhiteSpace(answers.Events) ||
            string.IsNullOrWhiteSpace(answers.Consumers) ||
            string.IsNullOrWhiteSpace(answers.ExternalClients))
        {
            throw new ArgumentException("answers deve conter todas as 5 respostas (controllerRoutes, database, events, consumers, externalClients).");
        }

        // validação leve de paths (não falha cedo para permitir mix de válidos/ inválidos)
        foreach (var p in projectPaths)
        {
            if (string.IsNullOrWhiteSpace(p))
                throw new ArgumentException("projectPaths não pode conter valores vazios.");
        }
    }
}
