using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Aiursoft.Dotlang.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class StaticLocalizationKeyAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DL0001";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "Localization key must be a static string literal",
        messageFormat: "Localizer key '{0}' is not a direct string literal and will not be extracted by Dotlang. Use a direct string literal such as Localizer[\"Text\"] or Localizer[\"Text {{0}}\", arg].",
        category: "Localization",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Dotlang statically extracts localization keys from direct string literals inside Localizer[\"...\"]. Dynamic expressions, interpolations, concatenations, variables, and constant identifiers are not extracted.");

    private static readonly ImmutableHashSet<string> LocalizerTypeNames = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "Microsoft.Extensions.Localization.IStringLocalizer",
        "Microsoft.Extensions.Localization.IStringLocalizer`1",
        "Microsoft.AspNetCore.Mvc.Localization.IViewLocalizer",
        "Microsoft.AspNetCore.Mvc.Localization.IHtmlLocalizer",
        "Microsoft.AspNetCore.Mvc.Localization.IHtmlLocalizer`1");

    private static readonly ImmutableHashSet<string> StandardLocalizerNames = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "Localizer",
        "localizer",
        "_localizer");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(
            GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(AnalyzePropertyReference, OperationKind.PropertyReference);
    }

    private static void AnalyzePropertyReference(OperationAnalysisContext context)
    {
        if (context.Operation is not IPropertyReferenceOperation { Property.IsIndexer: true } propRef)
        {
            return;
        }

        if (propRef.Arguments.Length == 0 ||
            !IsLocalizerType(propRef.Property.ContainingType) ||
            !IsStandardLocalizerReceiver(propRef.Instance))
        {
            return;
        }

        var keyArg = propRef.Arguments[0];
        var keyExpr = UnwrapConversion(keyArg.Value);
        if (IsDirectStringLiteral(keyExpr.Syntax))
        {
            return;
        }

        var location = keyArg.Syntax.GetLocation();
        if (IsNonRazorGeneratedFile(location))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Rule, location, keyArg.Syntax.ToString()));
    }

    private static bool IsStandardLocalizerReceiver(IOperation? instance)
    {
        if (instance is null)
        {
            return false;
        }

        var unwrapped = UnwrapConversion(instance);
        var receiverName = unwrapped switch
        {
            IParameterReferenceOperation p => p.Parameter.Name,
            ILocalReferenceOperation l => l.Local.Name,
            IFieldReferenceOperation f => f.Field.Name,
            IPropertyReferenceOperation prop => prop.Property.Name,
            _ => null
        };

        return receiverName is not null && StandardLocalizerNames.Contains(receiverName);
    }

    private static bool IsLocalizerType(INamedTypeSymbol? type)
    {
        if (type is null)
        {
            return false;
        }

        if (LocalizerTypeNames.Contains(GetFullMetadataName(type)))
        {
            return true;
        }

        foreach (var iface in type.AllInterfaces)
        {
            if (LocalizerTypeNames.Contains(GetFullMetadataName(iface)))
            {
                return true;
            }
        }

        return false;
    }

    private static string GetFullMetadataName(INamedTypeSymbol type)
    {
        var original = type.OriginalDefinition;
        var ns = original.ContainingNamespace;
        return ns is null || ns.IsGlobalNamespace
            ? original.MetadataName
            : $"{ns.ToDisplayString()}.{original.MetadataName}";
    }

    private static IOperation UnwrapConversion(IOperation operation)
    {
        while (operation is IConversionOperation { IsImplicit: true } conversion)
        {
            operation = conversion.Operand;
        }

        return operation;
    }

    private static bool IsDirectStringLiteral(SyntaxNode syntax)
    {
        while (syntax is ParenthesizedExpressionSyntax parenthesized)
        {
            syntax = parenthesized.Expression;
        }

        return syntax is LiteralExpressionSyntax literal &&
               literal.IsKind(SyntaxKind.StringLiteralExpression);
    }

    private static bool IsNonRazorGeneratedFile(Location location)
    {
        var treePath = location.SourceTree?.FilePath;
        if (string.IsNullOrEmpty(treePath))
        {
            return false;
        }

        var isGenerated = treePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ||
                          treePath.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase);
        if (!isGenerated)
        {
            return false;
        }

        var mappedPath = location.GetMappedLineSpan().Path;
        return !(mappedPath.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase) ||
                 mappedPath.EndsWith(".razor", StringComparison.OrdinalIgnoreCase));
    }
}
