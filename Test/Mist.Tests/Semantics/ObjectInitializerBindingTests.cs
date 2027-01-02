using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ObjectInitializerBindingTests
{
    private readonly BindingFragments f = new();
    private readonly ClassType owner = HandBuiltModel.Class("Owner");

    private ClassType Integer => f.Built.Type("Int32");

    [Fact]
    public void AnAbsentBlockAndAnEmptyOneShareOneResult()
    {
        Assert.Same(
            ObjectInitializerBinder.Bind(null, owner, f.Binding, f.Builder),
            ObjectInitializerBinder.Bind(Block(""), owner, f.Binding, f.Builder));
    }

    [Fact]
    public void ATupleElementIsRecordedUnderItsFieldAndARefusedNameAsWritten()
    {
        var row = new TupleNewtype("Row", "Probe", null, null) { Shape = new TupleType([Integer]) };

        var bound = ObjectInitializerBinder.Bind(Block("Item1 = 1, Other = 2"), row, f.Binding, f.Builder);

        Assert.Equal([Assert.IsType<FieldResult>(bound[0].Member).Field.Name, "Other"], bound.Select(entry => entry.MemberName));
        Assert.NotEqual("Item1", bound[0].MemberName);
        Assert.Equal([false, true], bound.Select(entry => entry.IsTargetFailed));
        Assert.Equal("MIST0301", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void AnEntryRestoresTheContextAroundItsBlock()
    {
        owner.FieldsList.Add(Storage("Target", ErrorType.Instance, isFailed: true));

        using(f.Binding.PushTargetType(Integer))
        using(f.Binding.PushOperand(true))
        {
            _ = Assert.Single(ObjectInitializerBinder.Bind(Block("Target = x => x"), owner, f.Binding, f.Builder));

            Assert.Same(Integer, f.Binding.TargetType);
            Assert.False(f.Binding.TargetTypeIsFailed);
            Assert.True(f.Binding.IsOperand);
        }

        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Fact]
    public void ALiteralEntersTheNewtypeOfItsTarget()
    {
        var age = HandBuiltModel.Struct("Age");
        _ = NewtypeFragments.Copy(age, Integer, Integer, f.Built.Interner);
        f.Register(age);
        owner.FieldsList.Add(Storage("Years", age));

        var bound = Assert.Single(ObjectInitializerBinder.Bind(Block("Years = 19"), owner, f.Binding, f.Builder));

        Assert.Same(age, Assert.IsType<CastExpression>(bound.Value).Type);
        Assert.Same(age, bound.TargetType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AGenericAddIsClosedOverItsElement()
    {
        var add = BindingFragments.Member(owner, "Add", f.Built.Type("Void"));
        var item = new TypeParameter("T", 0, add.Scope, null);
        add.TypeParametersList.Add(item);
        add.ParametersList.Add(new Parameter("item", item));
        var block = Block("1");

        var bound = Assert.Single(ObjectInitializerBinder.Bind(block, owner, f.Binding, f.Builder));

        Assert.Same(add, bound.Add);
        Assert.Same(Integer, Assert.Single(bound.AddParameterTypes!));
        Assert.Same(Integer, Assert.Single(bound.AddForm!.Value.Arguments).Target);
        var closing = Assert.Single(f.Built.Model.ConstructorConstraintClosures.Closings);
        Assert.Same(Integer, closing.Argument);
        Assert.Same(block.Assignments!.PropertyAssignment, closing.Node);
    }

    [Fact]
    public void AnEnumElementIsReadAsItsNumberOnlyOutsideAnEnclosingTrial()
    {
        var colour = HandBuiltModel.Enum("Colour", Integer);
        var add = BindingFragments.Member(owner, "Add", f.Built.Type("Void"), Integer);
        _ = BindingFragments.Member(owner, "Add", f.Built.Type("Void"), f.Built.Type("String"));
        _ = f.Local("colour", colour);

        var (withheld, wanted) = f.Binding.Enums.Withhold(
            () => Assert.Single(ObjectInitializerBinder.Bind(Block("colour"), owner, f.Binding, f.Builder)));
        var refused = f.Diagnostics.ToImmutableArray().Length;
        var bound = Assert.Single(ObjectInitializerBinder.Bind(Block("colour"), owner, f.Binding, f.Builder));

        Assert.True(wanted);
        Assert.Null(withheld.Add);
        _ = Assert.IsType<ErrorExpression>(withheld.Value);
        Assert.Same(add, bound.Add);
        Assert.Equal(refused, f.Diagnostics.ToImmutableArray().Length);
    }

    private Field Storage(string name, IMistType type, bool isFailed = false)
    {
        return new Field(name, type, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = owner, TypeIsFailed = isFailed };
    }

    private static PropertyInitializerBlockNode Block(string entries)
    {
        return ParsedSyntax.Parse($"{{ {entries} }}", MistParser.WithPositions.ParsePropertyInitializerBlock);
    }
}