using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static partial class CatalogHarmonyTargetResolver
{
    // Bind only literal/typeof reflection arguments. A helper with any unknown
    // caller stays unresolved; collecting its known subset would hide a target.
    private sealed record BoundArgument(SemanticModel Model, ExpressionSyntax Expression);
    private sealed record ReflectionBinding(IMethodSymbol Owner, SemanticModel CallerModel, InvocationExpressionSyntax Call);

    private static bool TryResolveForwardedReflection(SemanticModel callerModel,
        InvocationExpressionSyntax call, IMethodSymbol provider, out CatalogHarmonyTarget target)
    {
        target = CatalogHarmonyTarget.Empty;
        MethodDeclarationSyntax? declaration = provider.DeclaringSyntaxReferences.Select(r => r.GetSyntax())
            .OfType<MethodDeclarationSyntax>().SingleOrDefault();
        ExpressionSyntax? expression = declaration?.ExpressionBody?.Expression;
        if (expression is null && declaration?.Body?.Statements.Count == 1
            && declaration.Body.Statements[0] is ReturnStatementSyntax statement)
            expression = statement.Expression;
        if (expression is BinaryExpressionSyntax binary && binary.IsKind(SyntaxKind.CoalesceExpression)
            && binary.Right is ThrowExpressionSyntax) expression = binary.Left;
        if (expression is not InvocationExpressionSyntax reflection) return false;
        SemanticModel model = callerModel.Compilation.GetSemanticModel(reflection.SyntaxTree);
        IMethodSymbol? reflected = CatalogSymbolHelpers.InvocationMethod(model, reflection);
        if (reflected?.ContainingType.Name != "AccessTools" || reflected.Name is not ("Method" or "DeclaredMethod"))
            return false;
        target = ResolveReflectionArguments(model, reflection, reflected.Name, new ReflectionBinding(provider, callerModel, call));
        return true;
    }

    private static CatalogHarmonyTarget ResolveBoundAccessTools(SemanticModel model,
        InvocationExpressionSyntax invocation, string resolverName)
    {
        CatalogHarmonyTarget direct = ResolveReflectionArguments(model, invocation, resolverName, null);
        if (direct.HasSignature) return direct;
        if (model.GetEnclosingSymbol(invocation.SpanStart) is not IMethodSymbol owner
            || owner.DeclaringSyntaxReferences.Length == 0) return direct;
        bool hasParameter = invocation.ArgumentList.Arguments.Any(argument =>
            model.GetSymbolInfo(argument.Expression).Symbol is IParameterSymbol parameter
            && SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, owner));
        if (!hasParameter) return direct;
        var targets = new List<CatalogHarmonyTarget>();
        foreach (SyntaxTree tree in model.Compilation.SyntaxTrees)
        {
            SemanticModel caller = model.Compilation.GetSemanticModel(tree);
            foreach (InvocationExpressionSyntax call in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (!SameMethod(CatalogSymbolHelpers.InvocationMethod(caller, call), owner)) continue;
                CatalogHarmonyTarget resolved = ResolveReflectionArguments(model, invocation, resolverName,
                    new ReflectionBinding(owner, caller, call));
                if (!resolved.HasSignature) return CatalogHarmonyTarget.Empty;
                targets.Add(resolved);
            }
        }
        return CombineKnownTargets(targets, owner.Name);
    }

    private static CatalogHarmonyTarget ResolveReflectionArguments(SemanticModel model,
        InvocationExpressionSyntax invocation, string resolverName, ReflectionBinding? binding)
    {
        SeparatedSyntaxList<ArgumentSyntax> arguments = invocation.ArgumentList.Arguments;
        if (arguments.Count < 2) return CatalogHarmonyTarget.Empty;
        BoundArgument typeArgument = Bind(model, arguments[0].Expression, binding);
        INamedTypeSymbol? type = ResolveDeclaredType(typeArgument.Model, typeArgument.Expression);
        BoundArgument nameArgument = Bind(model, arguments[1].Expression, binding);
        string[] names = LiteralNames(nameArgument.Model, nameArgument.Expression);
        if (type is null || names.Length == 0) return CatalogHarmonyTarget.Empty;
        IReadOnlyList<ITypeSymbol> parameters = Array.Empty<ITypeSymbol>();
        IReadOnlyList<bool>? byReference = null;
        bool requireParameters = false;
        if (arguments.Count >= 3)
        {
            BoundArgument signature = Bind(model, arguments[2].Expression, binding);
            if (!TryParameterTypes(signature, out parameters, out requireParameters, out byReference)) return CatalogHarmonyTarget.Empty;
        }
        var targets = names.Select(name => ResolveMember(type, name, HarmonyMemberKind.Method, parameters,
            requireParameters, declaredOnly: resolverName == "DeclaredMethod", byReference: byReference)).ToArray();
        if (targets.Any(target => !target.HasSignature)) return CatalogHarmonyTarget.Empty;
        return CombineKnownTargets(targets, resolverName);
    }

    private static BoundArgument Bind(SemanticModel model, ExpressionSyntax expression, ReflectionBinding? binding)
    {
        if (binding is not null && model.GetSymbolInfo(expression).Symbol is IParameterSymbol parameter
            && SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol.OriginalDefinition, binding.Owner.OriginalDefinition))
        {
            ArgumentSyntax? value = ArgumentFor(binding.Call, parameter);
            if (value is not null) return new BoundArgument(binding.CallerModel, value.Expression);
        }
        return new BoundArgument(model, expression);
    }

    private static string[] LiteralNames(SemanticModel model, ExpressionSyntax expression)
    {
        Optional<object?> value = model.GetConstantValue(expression);
        if (value.HasValue && value.Value is string name && name.Length != 0) return new[] { name };
        SyntaxNode? declaration = model.GetSymbolInfo(expression).Symbol?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
        if (declaration is not ForEachStatementSyntax loop) return Array.Empty<string>();
        InitializerExpressionSyntax? initializer = loop.Expression switch {
            ArrayCreationExpressionSyntax array => array.Initializer,
            ImplicitArrayCreationExpressionSyntax array => array.Initializer,
            _ => null
        };
        if (initializer is null) return Array.Empty<string>();
        var names = new List<string>();
        foreach (ExpressionSyntax item in initializer.Expressions)
        {
            Optional<object?> constant = model.GetConstantValue(item);
            if (!constant.HasValue || constant.Value is not string literal || literal.Length == 0) return Array.Empty<string>();
            names.Add(literal);
        }
        return names.ToArray();
    }

    private static bool TryParameterTypes(BoundArgument argument, out IReadOnlyList<ITypeSymbol> types, out bool specified, out IReadOnlyList<bool>? byReference)
    {
        types = Array.Empty<ITypeSymbol>(); specified = false; byReference = null;
        if (argument.Expression.IsKind(SyntaxKind.NullLiteralExpression)) return true;
        if (argument.Model.GetSymbolInfo(argument.Expression).Symbol is IFieldSymbol field
            && field.Name == "EmptyTypes" && field.ContainingType.ToDisplayString() == "System.Type")
        { specified = true; return true; }
        InitializerExpressionSyntax? initializer = argument.Expression switch {
            ArrayCreationExpressionSyntax array => array.Initializer,
            ImplicitArrayCreationExpressionSyntax array => array.Initializer,
            _ => null
        };
        if (initializer is null) return false;
        var result = new List<ITypeSymbol>();
        var refs = new List<bool>();
        foreach (ExpressionSyntax item in initializer.Expressions)
        {
            TypeOfExpressionSyntax? typeOf = item as TypeOfExpressionSyntax;
            bool isRef = false;
            if (typeOf is null && item is InvocationExpressionSyntax call && call.ArgumentList.Arguments.Count == 0
                && call.Expression is MemberAccessExpressionSyntax member && member.Expression is TypeOfExpressionSyntax receiver
                && CatalogSymbolHelpers.InvocationMethod(argument.Model, call) is IMethodSymbol method
                && method.Name == "MakeByRefType" && method.ContainingType.ToDisplayString() == "System.Type")
            { typeOf = receiver; isRef = true; }
            if (typeOf is null || argument.Model.GetTypeInfo(typeOf.Type).Type is not ITypeSymbol type)
                return false;
            result.Add(type); refs.Add(isRef);
        }
        types = result; byReference = refs; specified = true; return true;
    }
}
