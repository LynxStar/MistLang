using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

[Trait("Tier", "2")]
public sealed class PackedWriteInferenceTests
{
    [Theory]
    [InlineData("property", false, "assign", false)]
    [InlineData("property", false, "increment", false)]
    [InlineData("property", true, "assign", false)]
    [InlineData("field", false, "assign", false)]
    [InlineData("field", true, "compound", false)]
    [InlineData("property-of-field", false, "assign", false)]
    [InlineData("property-of-field", true, "increment", false)]
    [InlineData("field-of-local", false, "assign", true)]
    [InlineData("property-of-local", false, "assign", true)]
    public void OnlyAWriteToPackedStorageKeepsAMethodFromBeingReadonly(string path, bool inherited, string operation, bool expected)
    {
        var built = new HandBuiltModel();
        var declaring = HandBuiltModel.Struct("Base");
        var owner = InheritedPackedStorageTests.Derived(declaring, packed: true);
        var part = HandBuiltModel.Struct("Part");
        var property = path.StartsWith("property", StringComparison.Ordinal);
        var target = path is "property" or "field"
            ? PackedOwnBodyTests.Implicit(InheritedPackedStorageTests.Stored(inherited ? declaring : owner, PackedOwnBodyTests.Primitive(), property), owner)
            : InheritedPackedStorageTests.Access(path.EndsWith("local", StringComparison.Ordinal)
                ? new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("copy", part))
                : PackedOwnBodyTests.Implicit(InheritedPackedStorageTests.Stored(inherited ? declaring : owner, part, property: false), owner),
                InheritedPackedStorageTests.Stored(part, PackedOwnBodyTests.Primitive(), property));
        Expression write = operation == "assign"
            ? new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(target.Type, 3L), target.Type)
            : new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, HandBuiltModel.Literal(target.Type, 1L),
                target.Type, null, operation == "increment" ? IncrementForm.Postfix : IncrementForm.None);
        var method = new Method("Change", built.Type("Void"), [], default)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ExpressionStatement(write)),
        };

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs()).IsReadonly(method));
    }
}