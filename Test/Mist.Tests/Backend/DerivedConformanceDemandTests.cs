using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DerivedConformanceDemandTests
{
    private readonly CloneFragments fragments = new();
    private readonly SyntaxNode node = HandBuiltModel.Node();
    private readonly StructType integer = new("Int32", "Standard", new Scope(null), null, null);

    [Theory]
    [InlineData("argument")]
    [InlineData("optional")]
    [InlineData("tuple")]
    [InlineData("operand")]
    [InlineData("compound")]
    [InlineData("cast")]
    [InlineData("as")]
    [InlineData("test")]
    [InlineData("as from unknown")]
    [InlineData("union test")]
    [InlineData("array test")]
    [InlineData("constrained")]
    [InlineData("constrained through another")]
    [InlineData("receiver")]
    [InlineData("optional receiver")]
    [InlineData("array receiver")]
    [InlineData("receiver of a group")]
    [InlineData("receiver of a property")]
    public void AValueReachingItsOwnClosingNeedsTheConformance(string site)
    {
        var point = HandBuiltModel.Struct("Point");
        var other = HandBuiltModel.Struct("Other");
        var closing = Closing(point);
        var value = Value("value", point);
        using var demand = Demand(Site(site, value, closing), point, other);

        Assert.True(DerivedCloneEmitter.IsEmitted(point));
        Assert.False(DerivedCloneEmitter.IsEmitted(other));
    }

    [Theory]
    [InlineData("sequence", true)]
    [InlineData("sequence of sequences", true)]
    [InlineData("list", true)]
    [InlineData("list of lists", true)]
    [InlineData("list of arrays", true)]
    [InlineData("Standard sequence", true)]
    [InlineData("function", true)]
    [InlineData("invariant", false)]
    [InlineData("other closing", false)]
    public void AValueWhoseElementsReachTheirOwnClosingNeedsTheConformance(string site, bool needed)
    {
        var point = HandBuiltModel.Class("Point");
        var other = HandBuiltModel.Class("Other");
        var sequence = Holder("Sequence", covariant: true);
        var bag = Holder("Bag", covariant: false);
        var standard = Holder("IEnumerable<>", covariant: false, "Standard");
        var list = HandBuiltModel.Class("List");
        list.BaseAbstractTypes.Add(new ConstructedType(sequence, [Parameter("T", list)]));
        var closing = Closing(point);
        var (from, to) = site switch
        {
            "sequence" => (Of(sequence, point), Of(sequence, closing)),
            "sequence of sequences" => (Of(sequence, Of(sequence, point)), Of(sequence, Of(sequence, closing))),
            "list" => (Of(list, point), Of(sequence, closing)),
            "list of lists" => (Of(list, Of(list, point)), Of(sequence, Of(sequence, closing))),
            "list of arrays" => (Of(list, Array(point)), Of(sequence, Array(closing))),
            "Standard sequence" => (Of(standard, Of(standard, point)), Of(standard, Of(standard, closing))),
            "function" => (new FunctionType([], point), new FunctionType([], closing)),
            "invariant" => (Of(bag, point), Of(bag, closing)),
            _ => ((IMistType)Of(list, Of(list, other)), (IMistType)Of(sequence, Of(sequence, closing))),
        };
        using var demand = Demand(Site("argument", Value("value", from), to), point, other);

        Assert.Equal(needed, DerivedCloneEmitter.IsEmitted(point));
        Assert.False(DerivedCloneEmitter.IsEmitted(other));
    }

    [Fact]
    public void AGenericTypeAndASubclassReachTheClosingOfTheTypeThatDerivesIt()
    {
        var box = HandBuiltModel.Class("Box");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var closed = new ConstructedType(box, [integer]);
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        using var demand = Demand(
            [.. Site("argument", Value("box", closed), Closing(closed)), .. Site("argument", Value("dog", dog), Closing(animal))], box, animal, dog);

        Assert.True(DerivedCloneEmitter.IsEmitted(box));
        Assert.True(DerivedCloneEmitter.IsEmitted(animal));
        Assert.True(DerivedCloneEmitter.IsEmitted(dog));
    }

    [Fact]
    public void AValueAlreadyHeldAsTheClosingOrConvertedToAnotherTypeNeedsNothing()
    {
        var point = HandBuiltModel.Class("Point");
        var shape = new AbstractType("Shape", "Probe", new Scope(null), null, null);
        point.BaseAbstractTypes.Add(shape);
        using var demand = Demand(
            [.. Site("argument", Value("held", Closing(point)), Closing(point)), .. Site("argument", Value("point", point), shape)], point);

        Assert.False(DerivedCloneEmitter.IsEmitted(point));
    }

    [Fact]
    public void AClosingOfAnotherTypeTheSourceDeclaresDoesNotReachThatTypesClone()
    {
        var target = HandBuiltModel.Class("Target");
        var maker = HandBuiltModel.Class("Maker");
        maker.BaseAbstractTypes.Add(Closing(target));
        using var demand = Demand(Site("argument", Value("maker", maker), Closing(target)), target);

        Assert.False(DerivedCloneEmitter.IsEmitted(target));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADeclaredAbstractThatExtendsTheClosingNeedsTheConformance(bool onItself)
    {
        var part = new AbstractType("Part", "Probe", new Scope(null), null, null);
        var parameter = new TypeParameter("T", 0, part.Scope, part);
        part.TypeParametersList.Add(parameter);
        part.BaseAbstractTypes.Add(Closing(parameter));
        var wheel = HandBuiltModel.Class("Wheel");
        wheel.BaseAbstractTypes.Add(new ConstructedType(part, [onItself ? wheel : integer]));
        using var demand = Demand([], wheel);

        Assert.Equal(onItself, DerivedCloneEmitter.IsEmitted(wheel));
    }

    [Fact]
    public void AStoredInitializerReachingTheClosingNeedsTheConformance()
    {
        var point = HandBuiltModel.Class("Point");
        var holder = HandBuiltModel.Class("Holder");
        holder.FieldsList.Add(new Field("Held", Closing(point), OwnershipKind.Unrestricted, CloneFragments.Public) { DeclaringType = holder, Initializer = Value("value", point) });
        using var demand = Demand([], [point], holder);

        Assert.True(DerivedCloneEmitter.IsEmitted(point));
    }

    [Fact]
    public void AStaticExtensionCallConvertsNoReceiver()
    {
        var point = HandBuiltModel.Struct("Point");
        var (block, closing) = Extension(point, array: false);
        var called = Extended(block, closing, CloneFragments.Public with { IsStatic = true });
        using var demand = Demand([new ExpressionStatement(CloneFragments.Call(called, Value("value", point), 1))], point);

        Assert.False(DerivedCloneEmitter.IsEmitted(point));
    }

    [Theory]
    [InlineData("written")]
    [InlineData("forwarded")]
    [InlineData("member")]
    [InlineData("untested")]
    public void AnOpenTestNeedsTheConformanceOfTheTypesThatCloseItsParameter(string closed)
    {
        var point = HandBuiltModel.Struct("Point");
        var holder = HandBuiltModel.Class("Holder");
        var outer = HandBuiltModel.Class("Outer");
        var tested = Parameter("T", holder);
        var other = Parameter("U", outer);
        var closures = fragments.Model.Model.ConstructorConstraintClosures;
        switch(closed)
        {
            case "written":
                closures.RecordType(holder, [point], node);
                break;
            case "forwarded":
                closures.RecordType(holder, [other], node);
                closures.RecordType(outer, [point], node);
                break;
            case "member":
                closures.RecordMember(holder.Scope, TypeSubstitution.ForParameters([tested], [point]), node, null);
                break;
            default:
                closures.RecordType(outer, [point], node);
                break;
        }

        using var demand = Demand(Site("test", Value("value", tested), Closing(tested)), point);

        Assert.Equal(closed != "untested", DerivedCloneEmitter.IsEmitted(point));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOpenTestInAMethodThatAnswersASlotNeedsTheTypesThatCloseTheSlot(bool answers)
    {
        var point = HandBuiltModel.Struct("Point");
        var shape = new AbstractType("Shape", "Probe", new Scope(null), null, null);
        var holder = new ClassType("Holder", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode());
        var slot = Generic(shape);
        var answer = Generic(holder);
        if(answers)
        {
            holder.BaseAbstractTypes.Add(shape);
        }

        _ = fragments.Model.Model.RegisterType(holder);
        fragments.Model.Model.ConstructorConstraintClosures.RecordMethod(
            slot, [point], TypeSubstitution.ForParameters(slot.TypeParametersList, [point]), node);
        var tested = answer.TypeParametersList[0];
        using var demand = Demand(Site("test", Value("value", UnknownType.Instance), Closing(tested)), [point], holder);

        Assert.Equal(answers, DerivedCloneEmitter.IsEmitted(point));
    }

    private Method Generic(MemberType owner)
    {
        var method = new Method("Holds", integer, [new Parameter("value", UnknownType.Instance)], CloneFragments.Public) { DeclaringType = owner };
        method.TypeParametersList.Add(new TypeParameter("T", 0, new Scope(null), null) { DeclaringMethod = method });
        owner.MethodsList.Add(method);
        return method;
    }

    private static AbstractType Holder(string name, bool covariant, string space = "Probe")
    {
        var holder = new AbstractType(name, space, new Scope(null), null, null);
        holder.TypeParametersList.Add(new TypeParameter("T", 0, holder.Scope, holder) { ClrDeclaresOut = covariant });
        return holder;
    }

    private static ConstructedType Of(MemberType definition, IMistType argument)
    {
        return new ConstructedType(definition, [argument]);
    }

    private static TypeParameter Parameter(string name, ClassType owner)
    {
        var parameter = new TypeParameter(name, 0, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }

    private static TypeParameter Constrained(IMistType bound)
    {
        var parameter = new TypeParameter("U", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(bound));
        return parameter;
    }

    private ConstructedType Array(IMistType element)
    {
        return new ConstructedType(fragments.Model.Type("Array<,>"), [element, fragments.Model.Interner.GetOrCreateUnknownValue(integer)]);
    }

    private (ExtensionBlock Block, TypeSubstitution Closing) Extension(IMistType self, bool array)
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null);
        var parameter = new TypeParameter("T", 0, block.Scope, null);
        block.TypeParametersList.Add(parameter);
        block.ResolvedReceiverType = array ? Array(Closing(parameter)) : Closing(parameter);
        return (block, TypeSubstitution.ForParameters([parameter], [self]));
    }

    private Method Extended(ExtensionBlock block, TypeSubstitution closing, MemberModifiers modifiers)
    {
        return new Method("Count", integer, [], modifiers) { DeclaringBlock = block, ClosedBlock = block, BlockClosing = closing };
    }

    private Expression Received(string site, Expression value, IMistType self)
    {
        var none = fragments.Model.Type("Void");
        var receiver = site switch
        {
            "optional receiver" => Value("held", new UnionType([value.Type, none])),
            "array receiver" => Value("held", Array(value.Type)),
            _ => value,
        };
        var (block, closing) = Extension(self, site == "array receiver");
        var called = Extended(block, closing, CloneFragments.Public);
        return site switch
        {
            "receiver of a group" => new FunctionReferenceExpression(node, receiver, called, integer),
            "receiver of a property" => new ExtensionPropertyAccessExpression(node, receiver, new Property("One", integer, CloneFragments.Public), "Carrier", integer)
            {
                Block = block,
                BlockClosing = closing,
            },
            _ => CloneFragments.Call(called, receiver, 1),
        };
    }

    private Statement[] Site(string site, Expression value, IMistType closing)
    {
        var none = fragments.Model.Type("Void");
        var expression = site switch
        {
            "argument" => Call(value, closing),
            "optional" => Call(value, new UnionType([closing, none])),
            "tuple" => Call(Value("pair", new TupleType([value.Type, integer])), new TupleType([closing, integer])),
            "operand" => new BinaryExpression(node, Value("left", integer), BinaryOperatorKind.Add, value, integer) { ParameterTypes = [integer, closing] },
            "compound" => new CompoundAssignmentExpression(node, Value("left", integer), BinaryOperatorKind.Add, value, integer, null, IncrementForm.None) { ParameterTypes = [integer, closing] },
            "cast" => new CastExpression(node, value, closing, [], closing),
            "as" => new AsExpression(node, value, closing, AsConversionKind.Widening, null, closing),
            "test" => new IsPatternExpression(node, value, new TypeTestPattern(node, closing, null), integer),
            "as from unknown" => new AsExpression(node, Value("held", UnknownType.Instance), closing, AsConversionKind.Narrowing, null, closing),
            "union test" => new IsPatternExpression(node, value, new TypeTestPattern(node, new UnionType([closing, integer]), null), integer),
            "array test" => new IsPatternExpression(node, value, new TypeTestPattern(node, Array(closing), null), integer),
            "constrained" => Call(Value("held", Constrained(value.Type)), closing),
            "constrained through another" => Call(Value("held", Constrained(Constrained(value.Type))), closing),
            _ => Received(site, value, value.Type),
        };
        return [new ExpressionStatement(expression)];
    }

    private InvocationExpression Call(Expression argument, IMistType target)
    {
        return new InvocationExpression(node, Value("take", integer), [argument], integer, null, [target]);
    }

    private LocalReferenceExpression Value(string name, IMistType type)
    {
        return new LocalReferenceExpression(node, new LocalVariable(name, type));
    }

    private ConstructedType Closing(IMistType self)
    {
        return fragments.ClonableOf(self);
    }

    private IDisposable Demand(Statement[] body, params ConcreteType[] deriving)
    {
        return Demand(body, deriving, []);
    }

    private IDisposable Demand(Statement[] body, ConcreteType[] deriving, params ConcreteType[] declared)
    {
        var model = fragments.Model.Model;
        _ = model.RegisterType(fragments.Clonable);
        foreach(var type in deriving)
        {
            IMistType itself = type.TypeParametersList.Count == 0 ? type : new ConstructedType(type, type.TypeParametersList);
            type.DerivedClone = new Method("Clone", itself, [], CloneFragments.Public) { DeclaringType = type, IsDerivedClone = true };
            var conformance = Closing(itself);
            type.DerivedCloneConformance = conformance;
            type.BaseAbstractTypes.Add(conformance);
        }

        var unit = new CompilationUnit
        {
            SourcePath = "hand-built.mist",
            HasTopLevelStatements = true,
            TopLevelMethod = new Method("Run", fragments.Model.Type("Void"), [], CloneFragments.Public) { Body = new Block(new BlockNode()) { Statements = body } },
        };
        unit.Types.AddRange([.. deriving, .. declared]);
        model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        model.Clones = new CloneDerivation([.. deriving, .. declared]);
        return CloneDemand.Enter(model, _ => null);
    }
}