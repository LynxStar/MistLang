using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class HiddenSlotCallDecisionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel built = new();
    private readonly AbstractType parent = new("IParent", "Probe", new Scope(null), null, null);
    private readonly AbstractType child = new("IChild", "Probe", new Scope(null), null, null);
    private readonly TypeParameter bounded = new("T", 0, new Scope(null), declaringType: null);

    public HiddenSlotCallDecisionTests()
    {
        child.BaseAbstractTypes.Add(parent);
        bounded.ConstraintsList.Add(new TypeConstraint(child));
    }

    [Theory]
    [InlineData("Add", "Int64", true)]
    [InlineData("Add", "String", false)]
    [InlineData("Add", "Int64,Int64", false)]
    [InlineData("Add", "", false)]
    [InlineData("Other", "Int64", false)]
    public void ACallOnATypeParameterNamesTheParentOnlyWhereANearerMethodCouldTakeTheArguments(string name, string nearer, bool hidden)
    {
        var selected = Method(parent, "Add", "Int32");
        _ = Method(child, name, nearer);

        Assert.Same(hidden ? parent : null, HiddenSlot.Closing(Call(selected, bounded, conditional: false)));
        Assert.Same(hidden ? parent : null, HiddenSlot.Closing(Call(selected, new UnionType([bounded, built.Type("Void")]), conditional: true)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConstantMayNarrowToANearerMethodWhereAValueKnownAtRunTimeDoesNot(bool constant)
    {
        var selected = Method(parent, "Add", "Int32");
        _ = Method(child, "Add", "Byte");
        Expression argument = constant ? HandBuiltModel.Literal(built.Type("Int32"), 1L) : Held(built.Type("Int32"));

        Assert.Same(constant ? parent : null, HiddenSlot.Closing(Call(selected, bounded, conditional: false, argument)));
    }

    [Fact]
    public void AMethodGroupIsMatchedByItsOwnParameters()
    {
        var selected = Method(parent, "Add", "Int32");
        _ = Method(child, "Add", "Int64");
        var function = new FunctionType([built.Type("Int32")], built.Type("Int32"));

        Assert.Same(parent, HiddenSlot.Closing(new FunctionReferenceExpression(HandBuiltModel.Node(), Held(bounded), selected, function)));
    }

    [Fact]
    public void AMethodTheNearerAbstractDeclaresIsCalledAsItIs()
    {
        _ = Method(parent, "Add", "Int32");
        var selected = Method(child, "Add", "Int64");

        Assert.Null(HiddenSlot.Closing(Call(selected, bounded, conditional: false)));
    }

    [Theory]
    [InlineData(false, false, "Add", "Int64", true)]
    [InlineData(false, false, "Add", "String", false)]
    [InlineData(false, false, "Other", "Int64", false)]
    [InlineData(false, true, "Add", "Int64", true)]
    [InlineData(true, false, "Add", "Int64", true)]
    [InlineData(true, false, "Add", "String", false)]
    public void ACopyNamesTheClosingWhereItsArgumentDeclaresAnotherMethodThatCouldTakeTheArguments(
        bool structure, bool derived, string name, string rival, bool hidden)
    {
        var selected = Method(parent, "Add", "Int32");
        ConcreteType conformer = structure ? HandBuiltModel.Struct("Value") : HandBuiltModel.Class("Value");
        conformer.BaseAbstractTypes.Add(child);
        _ = Method(conformer, "Add", "Int32");
        var argument = derived ? HandBuiltModel.Class("Derived", conformer) : conformer;
        _ = Method(argument, name, rival);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([bounded], [argument]));

        Assert.Same(hidden ? parent : null, HiddenSlot.Closing(Call(selected, bounded, conditional: false)));
        Assert.Null(HiddenSlot.Closing(Call(selected, argument, conditional: false)));
    }

    [Theory]
    [InlineData("Go", "Int32", true)]
    [InlineData("Go", "String", false)]
    [InlineData("Other", "Int32", false)]
    public void ACopyNamesTheClassThatBoundsTheParameterWhereItsArgumentDeclaresANearerOverload(string name, string nearer, bool hidden)
    {
        var bound = HandBuiltModel.Class("Bound");
        var selected = Method(bound, "Go", "Int64");
        var argument = HandBuiltModel.Class("Derived", bound);
        _ = Method(argument, name, nearer);
        var parameter = new TypeParameter("T", 0, new Scope(null), declaringType: null);
        parameter.ConstraintsList.Add(new TypeConstraint(bound));

        Assert.Null(HiddenSlot.Closing(Call(selected, parameter, conditional: false)));
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([parameter], [argument]));

        Assert.Same(hidden ? bound : null, HiddenSlot.Closing(Call(selected, parameter, conditional: false)));
        Assert.Same(hidden ? bound : null, HiddenSlot.Closing(Call(selected, new UnionType([parameter, built.Type("Void")]), conditional: true)));
        Assert.Null(HiddenSlot.Closing(Call(selected, argument, conditional: false)));
    }

    [Fact]
    public void ACopyNamesTheClosingWhereItsArgumentDeclaresAMethodOfADefaultsName()
    {
        var selected = new Method("Add", built.Type("Int32"), [new Parameter("p0", built.Type("Int32"))], Public) { DeclaringType = parent, Body = HandBuiltModel.Block() };
        parent.MethodsList.Add(selected);
        var conformer = HandBuiltModel.Class("Value");
        conformer.BaseAbstractTypes.Add(child);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([bounded], [conformer]));

        Assert.Null(HiddenSlot.Closing(Call(selected, bounded, conditional: false)));
        _ = Method(conformer, "Add", "Int64");
        Assert.Same(parent, HiddenSlot.Closing(Call(selected, bounded, conditional: false)));
    }

    [Theory]
    [InlineData("Put", "Int64", true)]
    [InlineData("Put", "String", false)]
    [InlineData("Other", "Int64", false)]
    public void ACopyNamesTheClosingWhereItsArgumentOverloadsTheMethodThatAWithBlockMaps(string name, string rival, bool hidden)
    {
        var selected = Method(parent, "Add", "Int32");
        var argument = HandBuiltModel.Struct("Value");
        argument.BaseAbstractTypes.Add(child);
        var mapped = new MethodMapping(Method(argument, "Put", "Int32"), selected, parent);
        argument.ConformancesList.Add(new ConformanceDeclaration(argument, parent, "Probe", [mapped], [], HandBuiltModel.Node()));
        _ = Method(argument, name, rival);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([bounded], [argument]));

        Assert.Same(hidden ? parent : null, HiddenSlot.Closing(Call(selected, bounded, conditional: false)));
    }

    private static LocalReferenceExpression Held(IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", type));
    }

    private Method Method(MemberType owner, string name, string parameters)
    {
        var types = parameters.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var method = new Method(name, built.Type("Int32"), [.. types.Select((type, i) => new Parameter($"p{i}", built.Type(type)))], Public) { DeclaringType = owner };
        owner.MethodsList.Add(method);
        return method;
    }

    private InvocationExpression Call(Method selected, IMistType receiver, bool conditional, Expression? argument = null)
    {
        var access = new MemberAccessExpression(HandBuiltModel.Node(), Held(receiver), selected.Name, selected.ReturnType, isConditional: conditional);
        return new InvocationExpression(HandBuiltModel.Node(), access, [argument ?? HandBuiltModel.Literal(built.Type("Int32"), 1L)], selected.ReturnType, selected, null);
    }
}