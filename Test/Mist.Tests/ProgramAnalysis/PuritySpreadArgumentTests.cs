using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

// Tier 2: PurityJudge over a hand-built call whose frozen slots a spread field fills. The spread's source and its read
// stand for the tuple, so each refusal names the element (purity Requirement 10.1) and answers for the field's own read.
[Trait("Tier", "2")]
public sealed class PuritySpreadArgumentTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MemberModifiers Pure = Public with { IsPure = true, IsReadonly = true };
    private static readonly MemberModifiers LocalReadonly = Public with { IsLocal = true, IsReadonly = true };

    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;
    private readonly ClassType item = HandBuiltModel.OwnedClass("Item");
    private readonly ClassType hold = HandBuiltModel.OwnedClass("Hold");
    private readonly Field pair;

    public PuritySpreadArgumentTests()
    {
        integer = model.Type("Int32");
        integer.Modifiers = Public with { IsReadonly = true, IsIntrinsic = true };
        pair = new Field("R", new TupleType([item, item]), OwnershipKind.Unrestricted, Public) { DeclaringType = hold };
        hold.FieldsList.Add(pair);
    }

    [Fact]
    public void APureMethodSpreadingItsOwnMutableField_IsRefusedOnceForEachElementByName()
    {
        var findings = Analyze(new FieldReferenceExpression(HandBuiltModel.Node(), pair), Pure);

        AssertRefused("MIST0138", ["'R.Item1'", "'R.Item2'"], findings);
    }

    [Fact]
    public void ALocalMethodSpreadingAnArgumentsField_IsRefusedAsAReadThroughThatArgument()
    {
        var holder = new LocalVariable("h", hold) { Parameter = new Parameter("h", hold) };
        var field = new MemberAccessExpression(
            HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), holder), pair.Name, pair.Type, member: new FieldResult(pair, hold, []));

        var findings = Analyze(field, LocalReadonly, holder.Parameter);

        AssertRefused("MIST0140", ["'h.R.Item1'", "'h.R.Item2'"], findings);
    }

    private static void AssertRefused(string number, string[] named, IReadOnlyList<Diagnostic> findings)
    {
        Assert.Equal(named.Length, findings.Count);
        Assert.All(findings.Zip(named), refusal =>
        {
            Assert.Equal(number, refusal.First.Number.Value);
            Assert.Contains(refusal.Second, refusal.First.Message, StringComparison.Ordinal);
        });
    }

    private IReadOnlyList<Diagnostic> Analyze(Expression operand, MemberModifiers scope, params Parameter[] parameters)
    {
        var frozen = new ParameterModifier(false, false, OwnershipKind.Frozen);
        var read = new Method("Read", integer, [new Parameter("a", item, frozen), new Parameter("b", item, frozen)], Pure with { IsStatic = true })
        {
            DeclaringType = hold,
        };
        var source = new SpreadSourceExpression(HandBuiltModel.Node(), operand);
        var call = new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), read),
            [
                new MemberAccessExpression(HandBuiltModel.Node(), source, "Item1", item),
                new MemberAccessExpression(HandBuiltModel.Node(), new SpreadSourceReadExpression(HandBuiltModel.Node(), source), "Item2", item),
            ],
            integer, read, [item, item]);
        var method = new Method("M", integer, [.. parameters], scope)
        {
            DeclaringType = hold,
            Body = HandBuiltModel.Block(new ReturnStatement(call, integer)),
        };
        hold.MethodsList.Add(method);

        return model.Analyze(new PurityAnalyzer(), method.Body, [], hold, method);
    }
}