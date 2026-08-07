using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static partial class CatalogHarmonyTargetResolver
{
    private static CatalogHarmonyTarget ResolveParameter(
        SemanticModel model,
        IParameterSymbol parameter,
        ISet<string> visited,
        int depth)
    {
        IMethodSymbol owner = (IMethodSymbol)parameter.ContainingSymbol;
        string key = $"parameter:{CatalogSymbolHelpers.MethodSignature(owner)}:" +
            parameter.Ordinal;
        if (depth > 4 || !visited.Add(key))
            return CatalogHarmonyTarget.Empty;
        var targets = new List<CatalogHarmonyTarget>();
        foreach (SyntaxTree tree in model.Compilation.SyntaxTrees)
        {
            SemanticModel callerModel = model.Compilation.GetSemanticModel(tree);
            foreach (InvocationExpressionSyntax call in tree.GetRoot()
                         .DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                IMethodSymbol? method = CatalogSymbolHelpers.InvocationMethod(
                    callerModel, call);
                if (!SameMethod(method, owner))
                    continue;
                ArgumentSyntax? argument = ArgumentFor(call, parameter);
                if (argument is null)
                    continue;
                CatalogHarmonyTarget target = ResolveExpression(callerModel,
                    argument.Expression, visited, depth + 1);
                if (target.HasSignature)
                    targets.Add(target);
            }
        }
        visited.Remove(key);
        return CombineKnownTargets(targets, owner.Name);
    }

    private static ArgumentSyntax? ArgumentFor(
        InvocationExpressionSyntax call,
        IParameterSymbol parameter)
    {
        return call.ArgumentList.Arguments.FirstOrDefault(argument =>
                   argument.NameColon?.Name.Identifier.Text == parameter.Name) ??
            call.ArgumentList.Arguments.ElementAtOrDefault(parameter.Ordinal);
    }

    private static bool SameMethod(IMethodSymbol? first, IMethodSymbol second)
    {
        return first is not null &&
            SymbolEqualityComparer.Default.Equals(first.OriginalDefinition,
                second.OriginalDefinition);
    }

    private static CatalogHarmonyTarget CombineKnownTargets(
        IEnumerable<CatalogHarmonyTarget> targets,
        string fallbackMethodName)
    {
        CatalogHarmonyTarget[] resolved = targets.Where(target => target.HasSignature)
            .GroupBy(target => target.Signature, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(target => target.Signature, StringComparer.Ordinal)
            .ToArray();
        return resolved.Length == 0
            ? CatalogHarmonyTarget.Empty
            : new CatalogHarmonyTarget(
                fallbackMethodName,
                string.Join(" | ", resolved.Select(target => target.Signature)),
                string.Join(" | ", resolved.Select(target => target.Display)));
    }

    private static CatalogHarmonyTarget ResolveCatalogTarget(
        SemanticModel model,
        InvocationExpressionSyntax invocation)
    {
        string targetId = ConstantString(model,
            invocation.ArgumentList.Arguments.Select(argument => argument.Expression));
        if (targetId.Length == 0)
            return CatalogHarmonyTarget.Empty;
        foreach (SyntaxTree tree in model.Compilation.SyntaxTrees)
        {
            SemanticModel registrationModel =
                model.Compilation.GetSemanticModel(tree);
            foreach (InvocationExpressionSyntax registration in tree.GetRoot()
                         .DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                IMethodSymbol? method = CatalogSymbolHelpers.InvocationMethod(
                    registrationModel, registration);
                if (method is null || method.ContainingType.Name !=
                    "NativeHarmonyTargetCatalog" ||
                    !method.Name.StartsWith("Register", StringComparison.Ordinal) ||
                    registration.ArgumentList.Arguments.Count < 2)
                    continue;
                string registeredId = ConstantString(registrationModel,
                    registration.ArgumentList.Arguments.Take(1)
                        .Select(argument => argument.Expression));
                if (registeredId == targetId)
                    return ResolveSignatureExpression(registrationModel,
                        registration.ArgumentList.Arguments[1].Expression);
            }
        }
        return CatalogHarmonyTarget.Empty;
    }

    private static CatalogHarmonyTarget ResolveSignatureExpression(
        SemanticModel model,
        ExpressionSyntax expression)
    {
        if (expression is InvocationExpressionSyntax invocation)
        {
            IMethodSymbol? method = CatalogSymbolHelpers.InvocationMethod(
                model, invocation);
            if (method?.Name == "AsPropertySetter" &&
                invocation.Expression is MemberAccessExpressionSyntax access)
                return ResolveSignatureExpression(model, access.Expression,
                    propertySetter: true);
            if (method?.Name == "WithParameterNames" &&
                invocation.Expression is MemberAccessExpressionSyntax chained)
                return ResolveSignatureExpression(model, chained.Expression,
                    propertySetter: false);
        }
        return ResolveSignatureExpression(model, expression,
            propertySetter: false);
    }

    private static CatalogHarmonyTarget ResolveSignatureExpression(
        SemanticModel model,
        ExpressionSyntax expression,
        bool propertySetter)
    {
        if (expression is not InvocationExpressionSyntax invocation)
            return CatalogHarmonyTarget.Empty;
        IMethodSymbol? method = CatalogSymbolHelpers.InvocationMethod(
            model, invocation);
        if (method?.Name != "Signature")
            return CatalogHarmonyTarget.Empty;
        ArgumentSyntax[] arguments = invocation.ArgumentList.Arguments.ToArray();
        int offset = method.TypeArguments.Length == 1 ? 0 : 1;
        INamedTypeSymbol? declaringType = offset == 0
            ? method.TypeArguments[0] as INamedTypeSymbol
            : model.GetTypeInfo(arguments.FirstOrDefault()?.Expression!).Type
                as INamedTypeSymbol;
        if (declaringType is null || arguments.Length < offset + 3)
            return CatalogHarmonyTarget.Empty;
        string methodName = ConstantString(model,
            arguments.Skip(offset).Take(1).Select(argument => argument.Expression));
        TypeOfExpressionSyntax? returnType = arguments[offset + 1].Expression
            as TypeOfExpressionSyntax;
        TypeOfExpressionSyntax[] parameters = arguments.Skip(offset + 3)
            .Select(argument => argument.Expression)
            .OfType<TypeOfExpressionSyntax>().ToArray();
        if (returnType is null || methodName.Length == 0)
            return CatalogHarmonyTarget.Empty;
        IReadOnlyList<ITypeSymbol> parameterTypes = parameters
            .Select(parameter => model.GetTypeInfo(parameter.Type).Type)
            .Where(type => type is not null).Cast<ITypeSymbol>().ToArray();
        return ResolveMember(declaringType, methodName,
            propertySetter ? HarmonyMemberKind.Setter : HarmonyMemberKind.Method,
            parameterTypes);
    }
}
