// Feature: stack-only-types, Property 2: Stackalloc parsing structure and round-trip
// **Validates: Requirements 3.2, 3.6**

using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Mist.Generated;
using Mist.Parsing;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class StackallocRoundTripPropertyTests
{
    public static Arbitrary<StackallocSourceScenario> ArbitraryStackallocSourceScenario()
    {
        return MistStackallocGenerator.GenStackallocSource().ToArbitrary();
    }

    private static List<StackallocExpressionPrimaryNode> CollectStackallocNodes(SyntaxNode node)
    {
        var found = new List<StackallocExpressionPrimaryNode>();
        walk(node);
        return found;

        void walk(SyntaxNode current)
        {
            if(current is StackallocExpressionPrimaryNode stackallocNode)
            {
                found.Add(stackallocNode);
            }

            foreach(var child in current.Children())
            {
                if(child is not null)
                {
                    walk(child);
                }
            }
        }
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(StackallocRoundTripPropertyTests) })]
    public Property Stackalloc_ParsesToSingleNodeWithTypeAndSizeChildren(StackallocSourceScenario scenario)
    {
        var ast1 = ParsedSyntax.ParseFileOrFail(scenario.Source, "test.mist");

        var stackallocs = CollectStackallocNodes(ast1);
        if(stackallocs.Count != 1)
        {
            return false.ToProperty().Label(
                $"Expected exactly one StackallocExpression node, found {stackallocs.Count}.\nScenario: {scenario.Description}\nSource:\n{scenario.Source}");
        }

        var node = stackallocs[0];

        var children = node.Children().ToList();
        var hasOneTypeChild = node.Type is not null;
        var hasOneSizeChild = node.Size is not null;
        var exactlyTwoChildren = children.Count == 2;

        return (hasOneTypeChild && hasOneSizeChild && exactlyTwoChildren).ToProperty().Label(
            $"Stackalloc node structure mismatch (typeChild={hasOneTypeChild}, sizeChild={hasOneSizeChild}, childCount={children.Count}).\n" +
            $"Scenario: {scenario.Description}\nSource:\n{scenario.Source}");
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(StackallocRoundTripPropertyTests) })]
    public Property Stackalloc_ParsePrintParsePreservesStructure(StackallocSourceScenario scenario)
    {
        var ast1 = ParsedSyntax.ParseFileOrFail(scenario.Source, "test.mist");

        var printed1 = MistPrettyPrinter.Print(ast1, scenario.Source);
        if(string.IsNullOrWhiteSpace(printed1))
        {
            return false.ToProperty().Label($"printed1 was empty.\nSource:\n{scenario.Source}");
        }

        if(!printed1.Contains("stackalloc "))
        {
            return false.ToProperty().Label($"Pretty-printed output dropped the stackalloc keyword:\n{printed1}");
        }

        var ast2 = ParsedSyntax.ParseFileOrFail(printed1, "test.mist");

        var printed2 = MistPrettyPrinter.Print(ast2, printed1);

        var stackallocs2 = CollectStackallocNodes(ast2);
        var structurePreserved =
            stackallocs2.Count == 1 &&
            stackallocs2[0].Type is not null &&
            stackallocs2[0].Size is not null;

        return (structurePreserved && printed1 == printed2).ToProperty().Label(
            $"Round-trip structure/stability mismatch (nodes={stackallocs2.Count}, stable={printed1 == printed2}).\n" +
            $"Scenario: {scenario.Description}\nSource:\n{scenario.Source}\nPrinted1:\n{printed1}\nPrinted2:\n{printed2}");
    }
}