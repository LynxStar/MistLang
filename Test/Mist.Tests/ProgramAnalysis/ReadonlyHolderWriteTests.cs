using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyHolderWriteTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly StructType point;
    private readonly Field x;
    private readonly ClassType holder;
    private readonly Field fixedPoint;

    public ReadonlyHolderWriteTests()
    {
        point = new StructType("Pt", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        x = Hold(point, "X", f.Int32);
        holder = Class("Holder", default);
        fixedPoint = new Field("Fixed", point, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = holder };
        holder.FieldsList.Add(fixedPoint);
    }

    [Theory]
    [InlineData("assigned through a readonly ref local", "MIST0207")]
    [InlineData("compound-assigned through a readonly ref local", "MIST0207")]
    [InlineData("swapped through a readonly ref local", "MIST0207")]
    [InlineData("assigned through a readonly local", "MIST0207")]
    [InlineData("assigned through a readonly tuple element", "MIST0207")]
    [InlineData("assigned through a readonly field", "MIST0262")]
    [InlineData("assigned through a readonly field in its constructor", null)]
    [InlineData("assigned through a writable local", null)]
    public void AFieldOfAValueIsWrittenOnlyWhereItsHolderIsWritable(string shape, string? expected)
    {
        var view = new LocalVariable("r", point) { IsRef = true, IsReadonly = true };
        var other = new LocalVariable("q", point);
        var tuple = Tuple(point, f.Int32);
        Expression target = shape switch
        {
            "assigned through a readonly local" => Access(Ref(new LocalVariable("single", point) { IsReadonly = true }), x),
            "assigned through a readonly tuple element" => Access(Access(Ref(new LocalVariable("pair", tuple) { IsReadonly = true }), tuple.PositionalFields[0]), x),
            "assigned through a readonly field" or "assigned through a readonly field in its constructor" => Access(Access(new ThisExpression(HandBuiltModel.Node(), holder), fixedPoint), x),
            "assigned through a writable local" => Access(Ref(other), x),
            _ => Access(Ref(view), x),
        };
        var one = HandBuiltModel.Literal(f.Int32, 1L);
        Expression write = shape switch
        {
            "compound-assigned through a readonly ref local" => new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, one, f.Int32, null, IncrementForm.None),
            "swapped through a readonly ref local" => new SwapExpression(HandBuiltModel.Node(), target, Access(Ref(other), x), f.Int32),
            _ => Assign(target, one),
        };
        object member = shape == "assigned through a readonly field in its constructor"
            ? new Constructor("Holder", holder, [], DeclarationFragments.Public) { DeclaringType = holder }
            : new Method("M", f.Void, [], DeclarationFragments.Public) { DeclaringType = holder };

        var findings = f.Model.Analyze(new PositionAnalyzer(), Run(write), member: member);

        Assert.Equal(expected is null ? [] : [expected], findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed, true)]
    [InlineData(OwnershipKind.Unrestricted, false)]
    public void AReadonlyFieldOfATupleIsLentByLocationOnlyToALocalThatWritesBorrowed(OwnershipKind written, bool refused)
    {
        var tuple = Tuple(HandBuiltModel.OwnedStruct("Gauge"), f.Int32);
        var pair = new Field("Pair", tuple, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = holder };
        holder.FieldsList.Add(pair);
        var lease = new LocalVariable("lease", tuple) { Ownership = written };
        var member = new Method("M", f.Void, [], DeclarationFragments.Public) { DeclaringType = holder };

        var findings = f.Model.Analyze(new PositionAnalyzer(), HandBuiltModel.Block(new LocalDeclarationStatement(lease, Access(new ThisExpression(HandBuiltModel.Node(), holder), pair))), member: member);

        Assert.Equal(refused ? ["MIST0262"] : [], findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData("a ref argument", false)]
    [InlineData("a ref argument", true)]
    [InlineData("a field write", true)]
    public void AReadonlyFieldIsNotConstructedFromAFunctionNestedInTheConstructor(string use, bool nested)
    {
        var count = new Field("Count", f.Int32, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = holder };
        holder.FieldsList.Add(count);
        var slot = Access(new ThisExpression(HandBuiltModel.Node(), holder), count);
        var bump = Static("Bump", f.Void, new Parameter("slot", f.Int32, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref)));
        Statement statement = Run(use == "a field write" ? Assign(slot, HandBuiltModel.Literal(f.Int32, 9L)) : Call(bump, slot));
        if(nested)
        {
            var action = new FunctionType([], f.Void);
            statement = Run(new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(statement), false, action));
        }

        var constructor = new Constructor("Holder", holder, [], DeclarationFragments.Public) { DeclaringType = holder, Body = HandBuiltModel.Block(statement) };
        IProgramAnalyzer analyzer = use == "a field write" ? new ReadonlyAnalyzer() : new PositionAnalyzer();

        var findings = f.Model.Analyze(analyzer, constructor.Body, member: constructor);

        Assert.Equal(nested ? ["MIST0262"] : [], findings.Select(finding => finding.Number.Value));
    }
}