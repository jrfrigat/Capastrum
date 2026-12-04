using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Capastrum.Mcp.Tooling.Generator;

/// <summary>
/// Generates <c>AddGeneratedMcpTools</c> from methods marked with <c>McpServerToolAttribute</c>.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class McpToolGenerator : IIncrementalGenerator
{
    private const string ToolTypeAttributeName = "Capastrum.Mcp.Tooling.McpServerToolTypeAttribute";
    private const string ToolAttributeName = "Capastrum.Mcp.Tooling.McpServerToolAttribute";
    private const string DescriptionAttributeName = "System.ComponentModel.DescriptionAttribute";
    private const string McpResultTypeName = "Capastrum.Mcp.Protocol.McpResult";
    private const string RequestContextTypeName = "Capastrum.Mcp.AspNetCore.McpRequestContext";
    private const string CancellationTokenTypeName = "System.Threading.CancellationToken";

    private static readonly DiagnosticDescriptor UnsupportedParameter = new(
        id: "CAPMCP001",
        title: "Unsupported MCP tool parameter",
        messageFormat: "Parameter '{0}' of tool method '{1}' has an unsupported type: {2}",
        category: "Capastrum.Mcp.Tooling",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UnsupportedReturn = new(
        id: "CAPMCP002",
        title: "Unsupported MCP tool return type",
        messageFormat: "Tool method '{0}' has an unsupported return type: {1}",
        category: "Capastrum.Mcp.Tooling",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UnsupportedMethod = new(
        id: "CAPMCP003",
        title: "Unsupported MCP tool method",
        messageFormat: "Tool method '{0}' cannot be generated: {1}",
        category: "Capastrum.Mcp.Tooling",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UnsupportedToolType = new(
        id: "CAPMCP004",
        title: "Unsupported MCP tool type",
        messageFormat: "Tool type '{0}' cannot be generated: {1}",
        category: "Capastrum.Mcp.Tooling",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.FullyQualifiedFormat;

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var types = context.SyntaxProvider.ForAttributeWithMetadataName(
            ToolTypeAttributeName,
            static (node, _) => node is ClassDeclarationSyntax,
            static (attributeContext, _) => Transform(attributeContext));

        context.RegisterSourceOutput(types.Collect(), static (productionContext, models) => Emit(productionContext, models));
    }

    private static ToolTypeModel? Transform(GeneratorAttributeSyntaxContext context)
    {
        if (context.TargetSymbol is not INamedTypeSymbol type || type.TypeKind != TypeKind.Class)
        {
            return null;
        }

        var typeFullName = type.ToDisplayString(TypeFormat);
        var diagnostics = ImmutableArray.CreateBuilder<DiagnosticModel>();

        if (type.IsGenericType)
        {
            diagnostics.Add(CreateDiagnostic(
                UnsupportedToolType,
                type,
                type.ToDisplayString(),
                "generic tool types are not supported"));
            return new ToolTypeModel(typeFullName, HasInstanceMethods: false, ImmutableArray<MethodModel>.Empty, diagnostics.ToImmutable());
        }

        if (type.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal))
        {
            diagnostics.Add(CreateDiagnostic(
                UnsupportedToolType,
                type,
                type.ToDisplayString(),
                "the tool type must be public or internal"));
            return new ToolTypeModel(typeFullName, HasInstanceMethods: false, ImmutableArray<MethodModel>.Empty, diagnostics.ToImmutable());
        }

        var methods = ImmutableArray.CreateBuilder<MethodModel>();
        var hasInstanceMethods = false;

        foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
        {
            if (method.MethodKind != MethodKind.Ordinary)
            {
                continue;
            }

            var attribute = FindAttribute(method, ToolAttributeName);
            if (attribute is null)
            {
                continue;
            }

            var methodModel = TransformMethod(method, attribute, diagnostics);
            if (methodModel is null)
            {
                continue;
            }

            if (!methodModel.IsStatic)
            {
                hasInstanceMethods = true;
            }

            methods.Add(methodModel);
        }

        return new ToolTypeModel(typeFullName, hasInstanceMethods, methods.ToImmutable(), diagnostics.ToImmutable());
    }

    private static MethodModel? TransformMethod(
        IMethodSymbol method,
        AttributeData attribute,
        ImmutableArray<DiagnosticModel>.Builder typeDiagnostics)
    {
        if (method.IsGenericMethod)
        {
            typeDiagnostics.Add(CreateDiagnostic(UnsupportedMethod, method, method.Name, "generic methods are not supported"));
            return null;
        }

        if (method.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal))
        {
            typeDiagnostics.Add(CreateDiagnostic(UnsupportedMethod, method, method.Name, "the tool method must be public or internal"));
            return null;
        }

        if (method.ReturnsByRef || method.ReturnsByRefReadonly)
        {
            typeDiagnostics.Add(CreateDiagnostic(UnsupportedMethod, method, method.Name, "ref returns are not supported"));
            return null;
        }

        if (method.Parameters.Any(static parameter => parameter.RefKind != RefKind.None))
        {
            typeDiagnostics.Add(CreateDiagnostic(UnsupportedMethod, method, method.Name, "ref, in and out parameters are not supported"));
            return null;
        }

        var methodDiagnostics = ImmutableArray.CreateBuilder<DiagnosticModel>();
        var (awaitKind, payloadKind, payloadNullable, payloadType) = ClassifyReturn(method.ReturnType);

        if (payloadKind == PayloadKind.Unsupported)
        {
            methodDiagnostics.Add(CreateDiagnostic(UnsupportedReturn, method, method.Name, payloadType));
        }

        var parameters = ImmutableArray.CreateBuilder<ParameterModel>();
        foreach (var parameter in method.Parameters)
        {
            var parameterModel = ClassifyParameter(parameter, method.Name);
            if (parameterModel is null)
            {
                methodDiagnostics.Add(CreateDiagnostic(
                    UnsupportedParameter,
                    parameter,
                    parameter.Name,
                    method.Name,
                    parameter.Type.ToDisplayString()));
                continue;
            }

            parameters.Add(parameterModel);
        }

        var toolName = GetStringAttributeArgument(attribute, "Name") ?? method.Name;
        var title = GetStringAttributeArgument(attribute, "Title") ?? method.Name;
        var description = GetStringAttributeArgument(attribute, "Description") ?? GetDescription(method);

        return new MethodModel(
            method.Name,
            toolName,
            title,
            description,
            method.IsStatic,
            awaitKind,
            payloadKind,
            payloadNullable,
            parameters.ToImmutable(),
            methodDiagnostics.ToImmutable());
    }

    private static ParameterModel? ClassifyParameter(IParameterSymbol parameter, string methodName)
    {
        var typeName = parameter.Type.ToDisplayString();

        if (typeName == CancellationTokenTypeName)
        {
            return ParameterModel.Special(parameter.Name, ParameterKind.CancellationToken);
        }

        if (typeName == RequestContextTypeName)
        {
            return ParameterModel.Special(parameter.Name, ParameterKind.RequestContext);
        }

        var type = parameter.Type;
        var isNullable = false;

        if (type is INamedTypeSymbol namedType &&
            namedType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            isNullable = true;
            type = namedType.TypeArguments[0];
        }
        else if (type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated)
        {
            isNullable = true;
        }

        var kind = GetParameterKind(type);
        if (kind is null)
        {
            return null;
        }

        var hasDefault = parameter.HasExplicitDefaultValue;
        var isRequired = !hasDefault && !isNullable;

        var enumType = type.TypeKind == TypeKind.Enum
            ? type.ToDisplayString(TypeFormat)
            : string.Empty;
        var enumMembers = type.TypeKind == TypeKind.Enum
            ? GetEnumMembers(type)
            : ImmutableArray<string>.Empty;

        if (enumMembers.Length == 0 && kind == ParameterKind.Enum)
        {
            return null;
        }

        var defaultExpression = hasDefault
            ? FormatDefault(parameter, type, isNullable, kind.Value)
            : isNullable
                ? "null"
                : string.Empty;

        return new ParameterModel(
            parameter.Name,
            kind.Value,
            isNullable,
            isRequired,
            hasDefault,
            defaultExpression,
            enumType,
            enumMembers);
    }

    private static ParameterKind? GetParameterKind(ITypeSymbol type)
    {
        if (type.SpecialType == SpecialType.System_String)
        {
            return ParameterKind.String;
        }

        if (type.SpecialType == SpecialType.System_Boolean)
        {
            return ParameterKind.Boolean;
        }

        if (type.SpecialType == SpecialType.System_Int32)
        {
            return ParameterKind.Int32;
        }

        if (type.SpecialType == SpecialType.System_Int64)
        {
            return ParameterKind.Int64;
        }

        if (type.SpecialType == SpecialType.System_Double)
        {
            return ParameterKind.Double;
        }

        if (type.SpecialType == SpecialType.System_Decimal)
        {
            return ParameterKind.Decimal;
        }

        if (type.TypeKind == TypeKind.Enum)
        {
            return ParameterKind.Enum;
        }

        var name = type.ToDisplayString();
        if (name == "System.Guid")
        {
            return ParameterKind.Guid;
        }

        if (name == "System.DateTime")
        {
            return ParameterKind.DateTime;
        }

        if (name == "System.Text.Json.JsonElement")
        {
            return ParameterKind.JsonElement;
        }

        return null;
    }

    private static (AwaitKind Await, PayloadKind Payload, bool Nullable, string PayloadTypeName) ClassifyReturn(
        ITypeSymbol returnType)
    {
        if (returnType.SpecialType == SpecialType.System_Void)
        {
            return (AwaitKind.None, PayloadKind.Void, false, string.Empty);
        }

        var awaitKind = AwaitKind.None;
        var payloadType = returnType;

        if (returnType is INamedTypeSymbol namedType)
        {
            var definition = namedType.OriginalDefinition.ToDisplayString();
            if (definition == "System.Threading.Tasks.Task<TResult>")
            {
                awaitKind = AwaitKind.Task;
                payloadType = namedType.TypeArguments[0];
            }
            else if (definition == "System.Threading.Tasks.ValueTask<TResult>")
            {
                awaitKind = AwaitKind.ValueTask;
                payloadType = namedType.TypeArguments[0];
            }
            else if (definition == "System.Threading.Tasks.Task")
            {
                return (AwaitKind.Task, PayloadKind.Void, false, string.Empty);
            }
            else if (definition == "System.Threading.Tasks.ValueTask")
            {
                return (AwaitKind.ValueTask, PayloadKind.Void, false, string.Empty);
            }
        }

        var isNullable = false;
        if (payloadType is INamedTypeSymbol nullableType &&
            nullableType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            isNullable = true;
            payloadType = nullableType.TypeArguments[0];
        }

        var payloadKind = GetPayloadKind(payloadType);
        return (awaitKind, payloadKind, isNullable, payloadType.ToDisplayString());
    }

    private static PayloadKind GetPayloadKind(ITypeSymbol type)
    {
        if (IsMcpResult(type))
        {
            return PayloadKind.McpResult;
        }

        if (type.SpecialType == SpecialType.System_String)
        {
            return PayloadKind.String;
        }

        if (type.SpecialType == SpecialType.System_Boolean)
        {
            return PayloadKind.Boolean;
        }

        if (type.SpecialType == SpecialType.System_Int32)
        {
            return PayloadKind.Int32;
        }

        if (type.SpecialType == SpecialType.System_Int64)
        {
            return PayloadKind.Int64;
        }

        if (type.SpecialType == SpecialType.System_Double)
        {
            return PayloadKind.Double;
        }

        if (type.SpecialType == SpecialType.System_Decimal)
        {
            return PayloadKind.Decimal;
        }

        var name = type.ToDisplayString();
        if (name == "System.Guid")
        {
            return PayloadKind.Guid;
        }

        if (name == "System.DateTime")
        {
            return PayloadKind.DateTime;
        }

        if (name == "System.Text.Json.JsonElement")
        {
            return PayloadKind.JsonElement;
        }

        return PayloadKind.Unsupported;
    }

    private static bool IsMcpResult(ITypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.ToDisplayString() == McpResultTypeName)
            {
                return true;
            }
        }

        return false;
    }

    private static ImmutableArray<string> GetEnumMembers(ITypeSymbol type) =>
        type.GetMembers()
            .OfType<IFieldSymbol>()
            .Where(static field => field.HasConstantValue && field.DeclaredAccessibility == Accessibility.Public)
            .Select(static field => field.Name)
            .ToImmutableArray();

    private static string FormatDefault(
        IParameterSymbol parameter,
        ITypeSymbol type,
        bool isNullable,
        ParameterKind kind)
    {
        var value = parameter.ExplicitDefaultValue;

        if (value is null)
        {
            return isNullable ? "null" : "default";
        }

        if (kind == ParameterKind.Enum)
        {
            var member = type.GetMembers()
                .OfType<IFieldSymbol>()
                .FirstOrDefault(field => field.HasConstantValue && Equals(field.ConstantValue, value));

            return member is null
                ? $"default({type.ToDisplayString(TypeFormat)})"
                : $"{type.ToDisplayString(TypeFormat)}.{member.Name}";
        }

        return kind switch
        {
            ParameterKind.String => CSharpLiteral((string)value),
            ParameterKind.Boolean => (bool)value ? "true" : "false",
            ParameterKind.Int32 => ((int)value).ToString(CultureInfo.InvariantCulture),
            ParameterKind.Int64 => ((long)value).ToString(CultureInfo.InvariantCulture) + "L",
            ParameterKind.Double => FormatDouble((double)value),
            ParameterKind.Decimal => ((decimal)value).ToString(CultureInfo.InvariantCulture) + "M",
            _ => "default",
        };
    }

    private static string FormatDouble(double value)
    {
        if (double.IsNaN(value))
        {
            return "double.NaN";
        }

        if (double.IsPositiveInfinity(value))
        {
            return "double.PositiveInfinity";
        }

        if (double.IsNegativeInfinity(value))
        {
            return "double.NegativeInfinity";
        }

        return value.ToString("R", CultureInfo.InvariantCulture) + "D";
    }

    private static AttributeData? FindAttribute(ISymbol symbol, string typeName)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() == typeName)
            {
                return attribute;
            }
        }

        return null;
    }

    private static string? GetStringAttributeArgument(AttributeData attribute, string name)
    {
        foreach (var argument in attribute.NamedArguments)
        {
            if (argument.Key == name && argument.Value.Value is string text)
            {
                return text;
            }
        }

        return null;
    }

    private static string? GetDescription(ISymbol symbol)
    {
        var attribute = FindAttribute(symbol, DescriptionAttributeName);
        return attribute?.ConstructorArguments.Length == 1 &&
            attribute.ConstructorArguments[0].Value is string description
            ? description
            : null;
    }

    private static DiagnosticModel CreateDiagnostic(
        DiagnosticDescriptor descriptor,
        ISymbol symbol,
        params object[] arguments) =>
        new(descriptor, symbol.Locations.FirstOrDefault() ?? Location.None, arguments);

    private static void Emit(SourceProductionContext context, ImmutableArray<ToolTypeModel?> models)
    {
        var toolTypes = new List<ToolTypeModel>();

        foreach (var model in models)
        {
            if (model is null)
            {
                continue;
            }

            foreach (var diagnostic in model.Diagnostics)
            {
                context.ReportDiagnostic(Diagnostic.Create(diagnostic.Descriptor, diagnostic.Location, diagnostic.Arguments));
            }

            if (model.Methods.Any(static method => method.Diagnostics.Length == 0))
            {
                toolTypes.Add(model);
            }
        }

        if (toolTypes.Count == 0)
        {
            return;
        }

        toolTypes.Sort(static (left, right) => string.CompareOrdinal(left.TypeFullName, right.TypeFullName));

        var builder = new StringBuilder(16 * 1024);
        builder.AppendLine("// <auto-generated/>");
        builder.AppendLine("#nullable enable");
        builder.AppendLine("using Capastrum.Mcp.AspNetCore;");
        builder.AppendLine("using Microsoft.Extensions.DependencyInjection.Extensions;");
        builder.AppendLine();
        builder.AppendLine("namespace Capastrum.Mcp.Tooling;");
        builder.AppendLine();
        builder.AppendLine("/// <summary>Registers the tools discovered by the MCP tool generator.</summary>");
        builder.AppendLine("public static class GeneratedMcpServerBuilderExtensions");
        builder.AppendLine("{");
        builder.AppendLine("    /// <summary>Registers every generated MCP tool in this assembly.</summary>");
        builder.AppendLine("    /// <param name=\"builder\">The server builder.</param>");
        builder.AppendLine("    /// <returns>The same builder.</returns>");
        builder.AppendLine("    public static global::Capastrum.Mcp.AspNetCore.IMcpServerBuilder AddGeneratedMcpTools(");
        builder.AppendLine("        this global::Capastrum.Mcp.AspNetCore.IMcpServerBuilder builder)");
        builder.AppendLine("    {");
        builder.AppendLine("        global::System.ArgumentNullException.ThrowIfNull(builder);");

        foreach (var toolType in toolTypes.Where(static type => type.HasInstanceMethods))
        {
            builder.Append("        builder.Services.TryAddScoped<");
            builder.Append(toolType.TypeFullName);
            builder.AppendLine(">();");
        }

        foreach (var toolType in toolTypes)
        {
            foreach (var method in toolType.Methods.Where(static method => method.Diagnostics.Length == 0))
            {
                EmitTool(builder, toolType, method);
            }
        }

        builder.AppendLine();
        builder.AppendLine("        return builder;");
        builder.AppendLine("    }");
        builder.AppendLine("}");

        context.AddSource("GeneratedMcpServerBuilderExtensions.g.cs", builder.ToString());
    }

    private static void EmitTool(StringBuilder builder, ToolTypeModel toolType, MethodModel method)
    {
        var needsRequestContext = !method.IsStatic ||
            method.Parameters.Any(static parameter => parameter.Kind == ParameterKind.RequestContext);

        builder.AppendLine("        builder.AddTool(");
        builder.AppendLine("            new global::Capastrum.Mcp.Protocol.McpTool");
        builder.AppendLine("            {");
        builder.Append("                Name = ");
        builder.Append(CSharpLiteral(method.ToolName));
        builder.AppendLine(",");
        builder.Append("                Title = ");
        builder.Append(CSharpLiteral(method.Title));
        builder.AppendLine(",");

        if (method.Description is not null)
        {
            builder.Append("                Description = ");
            builder.Append(CSharpLiteral(method.Description));
            builder.AppendLine(",");
        }

        builder.Append("                InputSchema = global::System.Text.Json.JsonElement.Parse(");
        builder.Append(CSharpLiteral(BuildSchema(method.Parameters)));
        builder.AppendLine("),");
        builder.AppendLine("            },");
        builder.AppendLine("            static async (context, cancellationToken) =>");
        builder.AppendLine("            {");

        if (needsRequestContext)
        {
            builder.AppendLine("                var requestContext = global::Capastrum.Mcp.AspNetCore.McpRequestContextAccessor.CurrentContext;");
            builder.AppendLine("                if (requestContext is null)");
            builder.AppendLine("                {");
            builder.AppendLine("                    return global::Capastrum.Mcp.McpToolResult.Error(\"The tool requires an ASP.NET Core request.\");");
            builder.AppendLine("                }");
            builder.AppendLine();
        }

        if (!method.IsStatic)
        {
            builder.Append("                var target = global::Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<");
            builder.Append(toolType.TypeFullName);
            builder.AppendLine(">(requestContext.RequestServices);");
        }

        foreach (var parameter in method.Parameters)
        {
            EmitParameterRead(builder, parameter);
        }

        EmitInvocation(builder, toolType, method);
        builder.AppendLine("            });");
    }

    private static void EmitParameterRead(StringBuilder builder, ParameterModel parameter)
    {
        if (parameter.Kind is ParameterKind.CancellationToken or ParameterKind.RequestContext)
        {
            return;
        }

        var variable = "__arg_" + parameter.Name;

        if (parameter.Kind == ParameterKind.Enum)
        {
            EmitEnumRead(builder, parameter, variable);
            return;
        }

        if (parameter.IsRequired)
        {
            builder.Append("                if (!global::Capastrum.Mcp.Tooling.McpToolArguments.");
            builder.Append(GetRequiredMethod(parameter.Kind));
            builder.Append("(context.Arguments, ");
            builder.Append(CSharpLiteral(parameter.Name));
            builder.Append(", out var ");
            builder.Append(variable);
            builder.AppendLine("))");
            builder.AppendLine("                {");
            builder.Append("                    return global::Capastrum.Mcp.McpToolResult.Error(");
            builder.Append(CSharpLiteral($"Missing or invalid required argument '{parameter.Name}'."));
            builder.AppendLine(");");
            builder.AppendLine("                }");
            return;
        }

        if (parameter.IsNullable && !parameter.HasDefault)
        {
            builder.Append("                var ");
            builder.Append(variable);
            builder.Append(" = global::Capastrum.Mcp.Tooling.McpToolArguments.");
            builder.Append(GetOptionalMethod(parameter.Kind));
            builder.Append("(context.Arguments, ");
            builder.Append(CSharpLiteral(parameter.Name));
            builder.AppendLine(");");
            return;
        }

        if (parameter.Kind == ParameterKind.String)
        {
            builder.Append("                var ");
            builder.Append(variable);
            builder.Append(" = global::Capastrum.Mcp.Tooling.McpToolArguments.GetOptionalString(context.Arguments, ");
            builder.Append(CSharpLiteral(parameter.Name));
            builder.Append(')');
            if (parameter.HasDefault && parameter.DefaultExpression != "null")
            {
                builder.Append(" ?? ");
                builder.Append(parameter.DefaultExpression);
            }

            builder.AppendLine(";");
            return;
        }

        builder.Append("                var ");
        builder.Append(variable);
        builder.Append(" = global::Capastrum.Mcp.Tooling.McpToolArguments.");
        builder.Append(GetOptionalMethod(parameter.Kind));
        builder.Append("(context.Arguments, ");
        builder.Append(CSharpLiteral(parameter.Name));
        builder.Append(')');
        if (parameter.DefaultExpression != "null")
        {
            builder.Append(" ?? ");
            builder.Append(parameter.DefaultExpression);
        }

        builder.AppendLine(";");
    }

    private static void EmitEnumRead(StringBuilder builder, ParameterModel parameter, string variable)
    {
        var enumType = parameter.EnumTypeFull;

        if (parameter.IsRequired)
        {
            builder.Append("                if (!global::Capastrum.Mcp.Tooling.McpToolArguments.TryGetRequiredString(context.Arguments, ");
            builder.Append(CSharpLiteral(parameter.Name));
            builder.Append(", out var ");
            builder.Append(variable);
            builder.AppendLine("Text))");
            builder.AppendLine("                {");
            builder.Append("                    return global::Capastrum.Mcp.McpToolResult.Error(");
            builder.Append(CSharpLiteral($"Missing or invalid required argument '{parameter.Name}'."));
            builder.AppendLine(");");
            builder.AppendLine("                }");
            builder.Append("                ");
            builder.Append(enumType);
            builder.Append(' ');
            builder.Append(variable);
            builder.AppendLine(";");
            builder.Append("                switch (");
            builder.Append(variable);
            builder.AppendLine("Text)");
            EmitEnumCases(builder, parameter, variable, unknownIsError: true);
            return;
        }

        if (parameter.IsNullable)
        {
            builder.Append("                var ");
            builder.Append(variable);
            builder.Append("Text = global::Capastrum.Mcp.Tooling.McpToolArguments.GetOptionalString(context.Arguments, ");
            builder.Append(CSharpLiteral(parameter.Name));
            builder.AppendLine(");");
            builder.Append("                ");
            builder.Append(enumType);
            builder.Append("? ");
            builder.Append(variable);
            builder.AppendLine(" = null;");
            builder.Append("                switch (");
            builder.Append(variable);
            builder.AppendLine("Text)");
            EmitEnumCases(builder, parameter, variable, unknownIsError: false);
            return;
        }

        builder.Append("                var ");
        builder.Append(variable);
        builder.Append("Text = global::Capastrum.Mcp.Tooling.McpToolArguments.GetOptionalString(context.Arguments, ");
        builder.Append(CSharpLiteral(parameter.Name));
        builder.AppendLine(");");
        builder.Append("                ");
        builder.Append(enumType);
        builder.Append(' ');
        builder.Append(variable);
        builder.Append(" = ");
        builder.Append(parameter.DefaultExpression);
        builder.AppendLine(";");
        builder.Append("                switch (");
        builder.Append(variable);
        builder.AppendLine("Text)");
        EmitEnumCases(builder, parameter, variable, unknownIsError: false);
    }

    private static void EmitEnumCases(StringBuilder builder, ParameterModel parameter, string variable, bool unknownIsError)
    {
        builder.AppendLine("                {");
        foreach (var member in parameter.EnumMembers)
        {
            builder.Append("                    case ");
            builder.Append(CSharpLiteral(member));
            builder.Append(": ");
            builder.Append(variable);
            builder.Append(" = ");
            builder.Append(parameter.EnumTypeFull);
            builder.Append('.');
            builder.Append(member);
            builder.AppendLine("; break;");
        }

        if (unknownIsError)
        {
            builder.AppendLine("                    default:");
            builder.Append("                        return global::Capastrum.Mcp.McpToolResult.Error(");
            builder.Append(CSharpLiteral($"Unknown value for argument '{parameter.Name}'."));
            builder.AppendLine(");");
        }

        builder.AppendLine("                }");
    }

    private static void EmitInvocation(StringBuilder builder, ToolTypeModel toolType, MethodModel method)
    {
        var arguments = new List<string>(method.Parameters.Length);
        foreach (var parameter in method.Parameters)
        {
            var argument = parameter.Kind switch
            {
                ParameterKind.CancellationToken => "cancellationToken",
                ParameterKind.RequestContext => "requestContext",
                _ => "__arg_" + parameter.Name,
            };
            arguments.Add(argument);
        }

        var target = method.IsStatic ? toolType.TypeFullName : "target";
        var invocation = new StringBuilder();
        invocation.Append(target);
        invocation.Append('.');
        invocation.Append(method.Name);
        invocation.Append('(');
        invocation.Append(string.Join(", ", arguments));
        invocation.Append(')');

        if (method.Await != AwaitKind.None)
        {
            invocation.Append(".ConfigureAwait(false)");
        }

        if (method.Payload == PayloadKind.Void)
        {
            builder.Append("                ");
            if (method.Await != AwaitKind.None)
            {
                builder.Append("await ");
            }

            builder.Append(invocation);
            builder.AppendLine(";");
            builder.AppendLine("                return global::Capastrum.Mcp.McpToolResult.Text(string.Empty);");
            return;
        }

        builder.Append("                var result = ");
        if (method.Await != AwaitKind.None)
        {
            builder.Append("await ");
        }

        builder.Append(invocation);
        builder.AppendLine(";");
        EmitReturn(builder, method);
    }

    private static void EmitReturn(StringBuilder builder, MethodModel method)
    {
        const string indent = "                ";

        if (method.PayloadNullable)
        {
            builder.Append(indent);
            builder.AppendLine("if (result is not { } value)");
            builder.Append(indent);
            builder.AppendLine("{");
            builder.Append(indent);
            builder.AppendLine("    return global::Capastrum.Mcp.McpToolResult.Text(string.Empty);");
            builder.Append(indent);
            builder.AppendLine("}");
            builder.Append(indent);
            EmitReturnValue(builder, method.Payload, "value", method);
            return;
        }

        builder.Append(indent);
        EmitReturnValue(builder, method.Payload, "result", method);
    }

    private static void EmitReturnValue(StringBuilder builder, PayloadKind payload, string value, MethodModel method)
    {
        switch (payload)
        {
            case PayloadKind.McpResult:
                builder.Append("return ");
                builder.Append(value);
                builder.AppendLine(";");
                break;
            case PayloadKind.String:
                builder.Append("return global::Capastrum.Mcp.McpToolResult.Text(");
                builder.Append(value);
                builder.AppendLine(");");
                break;
            case PayloadKind.Boolean:
                builder.Append("return global::Capastrum.Mcp.McpToolResult.Text(");
                builder.Append(value);
                builder.AppendLine(" ? \"true\" : \"false\");");
                break;
            case PayloadKind.Int32:
            case PayloadKind.Int64:
            case PayloadKind.Double:
            case PayloadKind.Decimal:
                builder.Append("return global::Capastrum.Mcp.McpToolResult.Text(");
                builder.Append(value);
                builder.AppendLine(".ToString(global::System.Globalization.CultureInfo.InvariantCulture));");
                break;
            case PayloadKind.Guid:
                builder.Append("return global::Capastrum.Mcp.McpToolResult.Text(");
                builder.Append(value);
                builder.AppendLine(".ToString());");
                break;
            case PayloadKind.DateTime:
                builder.Append("return global::Capastrum.Mcp.McpToolResult.Text(");
                builder.Append(value);
                builder.AppendLine(".ToString(\"O\", global::System.Globalization.CultureInfo.InvariantCulture));");
                break;
            case PayloadKind.JsonElement:
                builder.Append("return new global::Capastrum.Mcp.Protocol.McpCallToolResult");
                builder.AppendLine();
                builder.AppendLine("                {");
                builder.AppendLine("                    Content = new global::Capastrum.Mcp.Protocol.McpContentBlock[]");
                builder.AppendLine("                    {");
                builder.AppendLine("                        new global::Capastrum.Mcp.Protocol.McpTextContent { Text = ");
                builder.Append(value);
                builder.AppendLine(".GetRawText() },");
                builder.AppendLine("                    },");
                builder.AppendLine("                    StructuredContent = ");
                builder.Append(value);
                builder.AppendLine(",");
                builder.AppendLine("                };");
                break;
            default:
                builder.Append("return global::Capastrum.Mcp.McpToolResult.Text(string.Empty);");
                builder.AppendLine();
                break;
        }
    }

    private static string GetRequiredMethod(ParameterKind kind) => kind switch
    {
        ParameterKind.String => "TryGetRequiredString",
        ParameterKind.Boolean => "TryGetRequiredBoolean",
        ParameterKind.Int32 => "TryGetRequiredInt32",
        ParameterKind.Int64 => "TryGetRequiredInt64",
        ParameterKind.Double => "TryGetRequiredDouble",
        ParameterKind.Decimal => "TryGetRequiredDecimal",
        ParameterKind.Guid => "TryGetRequiredGuid",
        ParameterKind.DateTime => "TryGetRequiredDateTime",
        ParameterKind.JsonElement => "TryGetRequiredElement",
        _ => "TryGetRequiredString",
    };

    private static string GetOptionalMethod(ParameterKind kind) => kind switch
    {
        ParameterKind.String => "GetOptionalString",
        ParameterKind.Boolean => "GetOptionalBoolean",
        ParameterKind.Int32 => "GetOptionalInt32",
        ParameterKind.Int64 => "GetOptionalInt64",
        ParameterKind.Double => "GetOptionalDouble",
        ParameterKind.Decimal => "GetOptionalDecimal",
        ParameterKind.Guid => "GetOptionalGuid",
        ParameterKind.DateTime => "GetOptionalDateTime",
        ParameterKind.JsonElement => "GetOptionalElement",
        _ => "GetOptionalString",
    };

    private static string BuildSchema(ImmutableArray<ParameterModel> parameters)
    {
        var schema = new StringBuilder();
        schema.Append("{\"type\":\"object\"");

        var arguments = parameters
            .Where(static parameter => parameter.Kind is not (ParameterKind.CancellationToken or ParameterKind.RequestContext))
            .ToImmutableArray();

        if (arguments.Length > 0)
        {
            schema.Append(",\"properties\":{");
            for (var index = 0; index < arguments.Length; index++)
            {
                if (index > 0)
                {
                    schema.Append(',');
                }

                var parameter = arguments[index];
                schema.Append('"');
                schema.Append(JsonEscape(parameter.Name));
                schema.Append("\":{");

                var hasType = parameter.Kind != ParameterKind.JsonElement;
                if (hasType)
                {
                    schema.Append("\"type\":");
                    if (parameter.IsNullable)
                    {
                        schema.Append("[\"");
                        schema.Append(GetJsonType(parameter.Kind));
                        schema.Append("\",\"null\"]");
                    }
                    else
                    {
                        schema.Append('"');
                        schema.Append(GetJsonType(parameter.Kind));
                        schema.Append('"');
                    }
                }

                if (parameter.Kind == ParameterKind.Guid)
                {
                    schema.Append(hasType ? ",\"format\":\"uuid\"" : "\"format\":\"uuid\"");
                }
                else if (parameter.Kind == ParameterKind.DateTime)
                {
                    schema.Append(hasType ? ",\"format\":\"date-time\"" : "\"format\":\"date-time\"");
                }

                if (parameter.Kind == ParameterKind.Enum)
                {
                    schema.Append(hasType ? ",\"enum\":[" : "\"enum\":[");
                    for (var memberIndex = 0; memberIndex < parameter.EnumMembers.Length; memberIndex++)
                    {
                        if (memberIndex > 0)
                        {
                            schema.Append(',');
                        }

                        schema.Append('"');
                        schema.Append(JsonEscape(parameter.EnumMembers[memberIndex]));
                        schema.Append('"');
                    }

                    schema.Append(']');
                }

                schema.Append('}');
            }

            schema.Append('}');

            var required = arguments.Where(static parameter => parameter.IsRequired).ToArray();
            if (required.Length > 0)
            {
                schema.Append(",\"required\":[");
                for (var index = 0; index < required.Length; index++)
                {
                    if (index > 0)
                    {
                        schema.Append(',');
                    }

                    schema.Append('"');
                    schema.Append(JsonEscape(required[index].Name));
                    schema.Append('"');
                }

                schema.Append(']');
            }
        }

        schema.Append(",\"additionalProperties\":false}");
        return schema.ToString();
    }

    private static string GetJsonType(ParameterKind kind) => kind switch
    {
        ParameterKind.Boolean => "boolean",
        ParameterKind.Int32 or ParameterKind.Int64 => "integer",
        ParameterKind.Double or ParameterKind.Decimal => "number",
        _ => "string",
    };

    private static string CSharpLiteral(string value)
    {
        var literal = new StringBuilder(value.Length + 2);
        literal.Append('"');

        foreach (var character in value)
        {
            switch (character)
            {
                case '\\':
                    literal.Append("\\\\");
                    break;
                case '"':
                    literal.Append("\\\"");
                    break;
                case '\n':
                    literal.Append("\\n");
                    break;
                case '\r':
                    literal.Append("\\r");
                    break;
                case '\t':
                    literal.Append("\\t");
                    break;
                case '\0':
                    literal.Append("\\0");
                    break;
                default:
                    if (character < ' ')
                    {
                        literal.Append("\\u");
                        literal.Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        literal.Append(character);
                    }

                    break;
            }
        }

        literal.Append('"');
        return literal.ToString();
    }

    private static string JsonEscape(string value)
    {
        var escaped = new StringBuilder(value.Length);

        foreach (var character in value)
        {
            switch (character)
            {
                case '\\':
                    escaped.Append("\\\\");
                    break;
                case '"':
                    escaped.Append("\\\"");
                    break;
                case '\n':
                    escaped.Append("\\n");
                    break;
                case '\r':
                    escaped.Append("\\r");
                    break;
                case '\t':
                    escaped.Append("\\t");
                    break;
                default:
                    if (character < ' ')
                    {
                        escaped.Append("\\u");
                        escaped.Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        escaped.Append(character);
                    }

                    break;
            }
        }

        return escaped.ToString();
    }

    private enum ParameterKind
    {
        CancellationToken,
        RequestContext,
        String,
        Boolean,
        Int32,
        Int64,
        Double,
        Decimal,
        Guid,
        DateTime,
        JsonElement,
        Enum,
    }

    private enum AwaitKind
    {
        None,
        Task,
        ValueTask,
    }

    private enum PayloadKind
    {
        Unsupported,
        Void,
        McpResult,
        String,
        Boolean,
        Int32,
        Int64,
        Double,
        Decimal,
        Guid,
        DateTime,
        JsonElement,
    }

    private sealed record DiagnosticModel(
        DiagnosticDescriptor Descriptor,
        Location Location,
        object[] Arguments);

    private sealed record ParameterModel(
        string Name,
        ParameterKind Kind,
        bool IsNullable,
        bool IsRequired,
        bool HasDefault,
        string DefaultExpression,
        string EnumTypeFull,
        ImmutableArray<string> EnumMembers)
    {
        public static ParameterModel Special(string name, ParameterKind kind) =>
            new(name, kind, false, false, false, string.Empty, string.Empty, ImmutableArray<string>.Empty);
    }

    private sealed record MethodModel(
        string Name,
        string ToolName,
        string Title,
        string? Description,
        bool IsStatic,
        AwaitKind Await,
        PayloadKind Payload,
        bool PayloadNullable,
        ImmutableArray<ParameterModel> Parameters,
        ImmutableArray<DiagnosticModel> Diagnostics);

    private sealed record ToolTypeModel(
        string TypeFullName,
        bool HasInstanceMethods,
        ImmutableArray<MethodModel> Methods,
        ImmutableArray<DiagnosticModel> Diagnostics);
}
