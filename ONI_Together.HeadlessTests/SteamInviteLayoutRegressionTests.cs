using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class SteamInviteLayoutRegressionTests
{
    internal static void Verify(string source)
    {
        SyntaxNode root = CSharpSyntaxTree.ParseText(source).GetRoot();
        MethodDeclarationSyntax bound = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .SingleOrDefault(method => method.Identifier.ValueText == "ConstrainText")
            ?? throw new InvalidOperationException(
                "invite labels have no bounded text layout callback");
        VerifyNativeText(bound);
        VerifyWidthAndHeight(bound);
        VerifyRealization(root, "Invitation");
        VerifyRealization(root, "Failure");
        Require(Constant(root, "ContentWidth") > 0
                && Constant(root, "ContentWidth") <= 420,
            "invite content must fit inside the 460-unit dialog's margins");
        Require(Constant(root, "TextLayoutPriority") > 1,
            "the explicit text width must outrank PLib's preferred layout");
    }

    private static void VerifyNativeText(MethodDeclarationSyntax bound)
    {
        Require(Assigns(bound, "textWrappingMode", "TMPro.TextWrappingModes.Normal"),
            "long invitation text must wrap instead of widening the dialog");
        Require(Assigns(bound, "richText", "false"),
            "Steam names must remain literal text rather than layout markup");
        Require(bound.DescendantNodes().OfType<GenericNameSyntax>()
                .Any(name => name.TypeArgumentList.Arguments.Any(
                    type => type.ToString() == "RelativeLayoutGroup"))
                && Assigns(bound, "enabled", "false"),
            "PLib's relative layout must not restore the natural text width");
        InvocationExpressionSyntax measure = bound.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .SingleOrDefault(call => call.Expression.ToString()
                .EndsWith(".GetPreferredValues", StringComparison.Ordinal))
            ?? throw new InvalidOperationException("wrapped text is not measured");
        string measuredWidth = measure.ArgumentList.Arguments[1].ToString();
        string widthExpression = bound.DescendantNodes()
            .OfType<VariableDeclaratorSyntax>()
            .FirstOrDefault(variable => variable.Identifier.ValueText == measuredWidth)
            ?.Initializer?.Value.ToString() ?? measuredWidth;
        Require(measure.ArgumentList.Arguments.Count == 3
                && widthExpression.Contains("ContentWidth", StringComparison.Ordinal)
                && widthExpression.Contains("inset", StringComparison.Ordinal),
            "text height must be measured at the bounded available width");
    }

    private static void VerifyWidthAndHeight(MethodDeclarationSyntax bound)
    {
        foreach (string property in new[] { "minWidth", "preferredWidth" })
            Require(Assigns(bound, property, "ContentWidth"),
                "the root label must publish its fixed " + property);
        Require(Assigns(bound, "flexibleWidth", "0"),
            "labels must not request flexible horizontal growth");
        Require(Assigns(bound, "layoutPriority", "TextLayoutPriority"),
            "the fixed dimensions must override existing layout providers");
        foreach (string property in new[] { "minHeight", "preferredHeight" })
            Require(Assigns(bound, property),
                "wrapped text must reserve vertical space: " + property);
        foreach (string property in new[]
                 { "anchorMin", "anchorMax", "offsetMin", "offsetMax" })
            Require(Assigns(bound, property),
                "the native text rectangle must fit its bounded parent: " + property);
    }

    private static void VerifyRealization(SyntaxNode root, string label)
    {
        ObjectCreationExpressionSyntax creation = root.DescendantNodes()
            .OfType<ObjectCreationExpressionSyntax>()
            .Single(node => node.Type.ToString() == "PLabel"
                && node.ArgumentList?.Arguments.FirstOrDefault()?.ToString()
                    == "\"" + label + "\"");
        InvocationExpressionSyntax callback = creation.Ancestors()
            .OfType<InvocationExpressionSyntax>()
            .FirstOrDefault(call => call.Expression is MemberAccessExpressionSyntax member
                && member.Name.Identifier.ValueText == "AddOnRealize")
            ?? throw new InvalidOperationException(label + " lacks a layout callback");
        Require(callback.ArgumentList.DescendantNodes()
                .OfType<InvocationExpressionSyntax>().Any(call =>
                    call.Expression.ToString() == "ConstrainText"),
            label + " does not apply the bounded text layout");
    }

    private static bool Assigns(SyntaxNode root, string property, string? value = null)
        => root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(node =>
            node.Left is MemberAccessExpressionSyntax member
            && member.Name.Identifier.ValueText == property
            && (value is null || AssignedValue(node.Right) == value));

    private static string AssignedValue(ExpressionSyntax expression)
    {
        while (expression is AssignmentExpressionSyntax chained)
            expression = chained.Right;
        if (expression is LiteralExpressionSyntax literal)
            return Convert.ToString(literal.Token.Value,
                System.Globalization.CultureInfo.InvariantCulture)!
                .ToLowerInvariant();
        return expression.ToString();
    }

    private static float Constant(SyntaxNode root, string name)
        => Convert.ToSingle(root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Single(node => node.Identifier.ValueText == name).Initializer?.Value
            is LiteralExpressionSyntax literal ? literal.Token.Value : null);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
