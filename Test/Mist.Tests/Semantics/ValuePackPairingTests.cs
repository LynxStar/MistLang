using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ValuePackPairingTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ClosingTheMiddleKeepsTheDeclaredSlotsAndParameterMetadata(int width)
    {
        var pack = new TypeParameter("T", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var modifier = new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In);
        var middle = new Parameter("xs", new TupleType([new SpreadType(pack)]), modifier)
        {
            IsFlattened = true,
            IsFailed = true,
            HasNativeDefault = true,
            ClrLeavesNull = true,
            RetainedOwnership = OwnershipKind.Borrowed,
        };
        Parameter[] declared = [new("head", built.Type("String")), middle, new("tail", built.Type("Boolean"))];
        IMistType[] types = [built.Type("Int32"), built.Type("Double")];
        var elements = types[..width];
        var closed = new LiftedType(built.Type("Type"), new TypePackValue(elements));
        var substitution = TypeSubstitution.ForParameters([pack], [closed]);
        Expression[] arguments = [HandBuiltModel.Literal(declared[0].Type), .. elements.Select(t => HandBuiltModel.Literal(t)), HandBuiltModel.Literal(declared[2].Type)];

        var form = CallForm.Close(declared, substitution, arguments, built.Interner);

        Assert.True(form.HasValuePack);
        Assert.Equal(width + 2, form.Arguments.Count);
        Assert.Same(declared[0], form.Arguments[0].Parameter);
        Assert.Same(declared[2], form.Arguments[^1].Parameter);
        Assert.Same(declared[2], form.Arguments[^1].Declared);
        Assert.Equal(2, form.Arguments[^1].OriginalSlot);
        for(var i = 0; i < width; i++)
        {
            var match = form.Arguments[i + 1];
            Assert.Equal(1, match.OriginalSlot);
            Assert.Same(middle, match.Declared);
            Assert.Same(elements[i], match.Target);
            Assert.Equal(width == 1 ? "xs" : $"xs{i + 1}", match.Parameter.Name);
            Assert.False(match.Parameter.IsFlattened);
            Assert.Equal(modifier, match.Parameter.Modifier);
            Assert.True(match.RequiresStorageIdentity);
            Assert.True(match.Parameter.IsFailed);
            Assert.True(match.Parameter.HasNativeDefault);
            Assert.True(match.Parameter.ClrLeavesNull);
            Assert.Equal(middle.RetainedOwnership, match.Parameter.RetainedOwnership);
        }
    }

    [Theory]
    [InlineData("Int32", true)]
    [InlineData("String", false)]
    public void InheritedAddUsesTheBaseClosing(string accepted, bool eligible)
    {
        var parent = HandBuiltModel.Class("Base<>");
        var item = new TypeParameter("T", 0, parent.Scope, parent);
        parent.TypeParametersList.Add(item);
        parent.MethodsList.Add(new Method("Add", built.Type("Void"), [new Parameter("item", item)], default) { DeclaringType = parent });
        var bag = HandBuiltModel.Class("Bag", built.Interner.GetOrCreateConstructedType(parent, [built.Type(accepted)]));
        var enumerable = new AbstractType("IEnumerable<>", "Standard", new Scope(null), null, null);
        var integer = built.Type("Int32");
        bag.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(enumerable, [integer]));

        Assert.Same(eligible ? integer : null, ParamsCollection.ElementOf(bag));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LoneCandidateRetargetsOnlyAnArrayLiteralAndLeavesTheTrialIntact(bool literal)
    {
        var integer = built.Type("Int32");
        var array = built.Interner.GetOrCreateConstructedType(built.Type("Array<,>"), [integer, built.Interner.GetOrCreateUnknownValue(integer)]);
        var parameter = new Parameter("items", array) { IsFlattened = true };
        var trial = new CallForm(true, 1, 0, array, [new ArgumentMatch(0, parameter, parameter, integer)]);
        Expression argument = literal ? new ArrayLiteralExpression(HandBuiltModel.Node(), integer, [], array) : HandBuiltModel.Literal(integer);

        var result = trial.ForLoneCandidate([argument], built.Interner);

        Assert.Equal(!literal, result.Expanded);
        Assert.Equal(!literal, result.UncheckedElement);
        Assert.Same(literal ? (IMistType)array : integer, Assert.Single(result.Arguments).Target);
        Assert.Same(integer, Assert.Single(trial.Arguments).Target);
        Assert.False(trial.UncheckedElement);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public void WholeArgumentProbeRunsOnlyWhenBothFormsArePossible(int count, int probes)
    {
        var integer = built.Type("Int32");
        var array = built.Interner.GetOrCreateConstructedType(built.Type("Array<,>"), [integer, built.Interner.GetOrCreateUnknownValue(integer)]);
        var parameter = new Parameter("items", array) { IsFlattened = true };
        var arguments = Enumerable.Repeat<Expression>(HandBuiltModel.Literal(integer), count).ToArray();
        var calls = 0;

        var form = CallForm.Close([parameter], TypeSubstitution.Empty, arguments, built.Interner, (_, _) => ++calls > 0);

        Assert.Equal(probes, calls);
        Assert.Equal(count != 1, form.Expanded);
    }
}