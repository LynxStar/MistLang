using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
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

[Trait("Tier", "2")]
public sealed class ConvertedViewCopyTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly CompilationUnit unit = new() { SourcePath = "probe.mist" };
    private readonly ClassType box;
    private readonly ClassType parent;
    private readonly ConstructedType view;

    public ConvertedViewCopyTests()
    {
        slots.Refinements.Built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        box = Generic("Box<>");
        parent = Generic("Base<>");
        view = slots.Closed(box, UnknownType.Instance);
    }

    [Theory]
    [InlineData("tuple", true)]
    [InlineData("tuple", false)]
    [InlineData("lambda", true)]
    [InlineData("lambda", false)]
    [InlineData("block lambda", true)]
    [InlineData("lambda of a tuple", true)]
    public void ABaseConstructorHandedAConvertedViewIsCopiedWhereTheProgramHoldsAnotherClosing(string handed, bool another)
    {
        _ = Chain(parent, handed);
        HoldAnother(another);

        Assert.Equal(another, Copied(parent));
    }

    [Theory]
    [InlineData("own", "view", true, true)]
    [InlineData("own", "view", false, false)]
    [InlineData("variable", "view", true, true)]
    [InlineData("variable", "derived", true, false)]
    [InlineData("base", "view", true, false)]
    public void AnInheritedMethodHandedAViewCopiesItsBase(string receiver, string argument, bool another, bool copied)
    {
        var derived = Derived(parent);
        var look = Method(parent, "Look", parent.TypeParametersList[0]);
        var handed = HandBuiltRefinements.Local(argument == "view" ? view : HandBuiltModel.Class("Y", view), "k");
        Expression callee = receiver == "own" ? new MethodReferenceExpression(HandBuiltModel.Node(), look)
            : new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(receiver == "base" ? slots.Closed(parent, view) : derived, "h"), "Look", look.ReturnType);
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [handed], look.ReturnType, look, parameterTypes: null);
        derived.MethodsList.Add(new Method("Go", slots.Int, [], default) { DeclaringType = derived, Body = HandBuiltModel.Block(LifetimeFragments.Return(call)) });
        HoldAnother(another);

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("nothing", true)]
    [InlineData("an abstract over its parameter", false)]
    [InlineData("an abstract its derived class closes with unknown", false)]
    [InlineData("an extension over it", false)]
    [InlineData("an overload taking unknown", false)]
    [InlineData("an overload its derived class takes unknown with", false)]
    [InlineData("an overload taking another type", true)]
    public void ABaseStaysGenericWhereACopyCannotStandInForIt(string holding, bool copied)
    {
        var derived = Chain(parent, "tuple");
        HoldAnother(true);
        Hold(holding, derived);

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("adds its parameter to a list", true)]
    [InlineData("calls an extension on a list", false)]
    [InlineData("hands its parameter beside a lambda", false)]
    [InlineData("infers a type argument from its parameter", false)]
    [InlineData("calls an overload beside one taking a class", false)]
    [InlineData("calls an overload beside one taking a number", true)]
    [InlineData("reads a list as an abstract", false)]
    [InlineData("hands a list to another class", false)]
    public void ABaseStaysGenericWhereItsOwnBodyWouldMeanAnotherThingInACopy(string body, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        var element = parent.TypeParametersList[0];
        var shelf = Generic("Shelf<>");
        var held = HandBuiltRefinements.Local(element, "k");
        var list = HandBuiltRefinements.Local(slots.Closed(shelf, element), "l");
        var tool = HandBuiltModel.Class("Tool");
        var number = HandBuiltModel.Struct("Number");
        number.Assembly = new MistAssembly("System.Runtime", MistAssemblyKind.Ambient);

        Runs(parent, body switch
        {
            "adds its parameter to a list" => Call(list, Method(shelf, "Add", shelf.TypeParametersList[0]), held),
            "calls an extension on a list" => Call(list, new Method("Count", slots.Int, [], default) { DeclaringType = tool, ClrReceiver = default(ParameterModifier) }),
            "hands its parameter beside a lambda" => Call(null, Method(parent, "Run", element, new FunctionType([], slots.Int)), held, Lambda(HandBuiltModel.Literal(slots.Int, 1L), null)),
            "infers a type argument from its parameter" => Call(null, Inferring(tool), held),
            "calls an overload beside one taking a class" => Call(null, Overloaded(parent, element, HandBuiltModel.Class("Y", view)), held),
            "calls an overload beside one taking a number" => Call(null, Overloaded(parent, element, number), held),
            "reads a list as an abstract" => HandBuiltRefinements.Local(slots.Closed(Sight(), element), "s"),
            _ => Call(null, Method(tool, "Take", slots.Closed(shelf, element)), list),
        });

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("creates a class that is not generic", true)]
    [InlineData("reads its parameter's default", true)]
    [InlineData("creates a list", false)]
    [InlineData("writes an array", false)]
    [InlineData("reads a struct's default", false)]
    [InlineData("names its parameter", false)]
    [InlineData("reads a static member of a list", false)]
    [InlineData("states its parameter to a method", false)]
    [InlineData("states its parameter to a method group", false)]
    [InlineData("states another type to a method", true)]
    public void ABaseStaysGenericWhereItsBodyClosesAnotherGenericWithItsParameter(string body, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        var element = parent.TypeParametersList[0];
        var shelf = slots.Closed(Generic("Shelf<>"), element);
        var method = Inferring(HandBuiltModel.Class("Tool"));

        Runs(parent, body switch
        {
            "creates a class that is not generic" => Creation(HandBuiltModel.Class("Tool")),
            "reads its parameter's default" => new DefaultExpression(HandBuiltModel.Node(), element),
            "creates a list" => Creation(shelf),
            "writes an array" => new ArrayLiteralExpression(HandBuiltModel.Node(), element, [], shelf),
            "reads a struct's default" => new DefaultExpression(HandBuiltModel.Node(), slots.Closed(GenericStruct(), element)),
            "names its parameter" => new TypeLiteralExpression(HandBuiltModel.Node(), element, slots.Int),
            "reads a static member of a list" => new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), shelf), "Made", slots.Int),
            "states its parameter to a method group" => new FunctionReferenceExpression(HandBuiltModel.Node(), null, method, new FunctionType([], slots.Int)) { TypeArguments = [element] },
            _ => new MethodReferenceExpression(HandBuiltModel.Node(), method, [body == "states another type to a method" ? slots.Int : element]),
        });

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("a parameter", "itself", true)]
    [InlineData("a packed parameter", "itself", false)]
    [InlineData("a packed parameter", "a nested class", false)]
    [InlineData("a field", "itself", false)]
    [InlineData("a field", "a nested class", false)]
    public void ABaseStaysGenericWhereADeclarationClosesAnotherGenericWithItsParameter(string declared, string within, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        var element = parent.TypeParametersList[0];
        var owner = within == "itself" ? parent : new ClassType("Node", "Probe", new Scope(null), parent, null);

        if(within == "a nested class")
        {
            parent.NestedTypes.Add(owner);
        }

        if(declared == "a field")
        {
            owner.FieldsList.Add(new Field("F", slots.Closed(GenericStruct(), element), default, default) { DeclaringType = owner });
        }
        else
        {
            var taken = new Parameter("k", slots.Closed(Generic("Shelf<>"), element)) { IsFlattened = declared == "a packed parameter" };
            owner.MethodsList.Add(new Method("Many", slots.Int, [taken], default) { DeclaringType = owner });
        }

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("a value", true)]
    [InlineData("a value handed beside an overload", false)]
    [InlineData("a list", false)]
    public void ABaseStaysGenericWhereCodeOutsideItWouldMeanAnotherThing(string read, bool copied)
    {
        var derived = Chain(parent, "tuple");
        HoldAnother(true);
        var element = parent.TypeParametersList[0];
        var type = read == "a list" ? slots.Closed(Generic("Shelf<>"), element) : (IMistType)element;
        var field = new Field("V", type, default, default) { DeclaringType = parent };
        parent.FieldsList.Add(field);
        var value = new FieldReferenceExpression(HandBuiltModel.Node(), field, TypeSubstitution.ForReceiver(slots.Closed(parent, view)).Apply(type, interner: null));

        Runs(derived, read == "a value handed beside an overload" ? Call(null, Overloaded(derived, view, HandBuiltModel.Class("Y", view)), value) : value);

        Assert.Equal(copied, Copied(parent));
    }

    [Fact]
    public void ABaseReachedOnlyThroughARefusedCopyStaysGeneric()
    {
        var root = Generic("Root<>");
        var middle = Generic("Middle<>", root);
        var element = middle.TypeParametersList[0];
        _ = Chain(middle, "tuple");
        HoldAnother(true);
        Runs(middle, Call(null, Method(root, "Look", root.TypeParametersList[0]), HandBuiltRefinements.Local(element, "k")));
        Runs(middle, HandBuiltRefinements.Local(slots.Closed(Sight(), element), "s"));

        Assert.False(Copied(middle));
        Assert.False(Copied(root));
    }

    [Fact]
    public void ABaseThatCannotBeCopiedLeavesAnotherItsCopy()
    {
        var other = Generic("Other<>");
        Hold("an abstract over its parameter", Chain(parent, "tuple"));
        _ = Chain(other, "tuple");
        HoldAnother(true);

        Assert.False(Copied(parent));
        Assert.True(Copied(other));
    }

    [Fact]
    public void AnOperatorReachedThroughAClosingWithUnknownIsCalledOnTheClass()
    {
        var negate = new Operator(OperatorKind.Minus, slots.Int, [new Parameter("a", parent)], default) { DeclaringType = parent };

        Assert.StartsWith("Probe.Base<object>.", OperatorMethods.Call(negate, slots.Closed(parent, UnknownType.Instance), ["held"], diagnostics: null), StringComparison.Ordinal);
    }

    [Fact]
    public void AnEnumNestedInACopyClosedWithUnknownNamesTheClassForItsMembers()
    {
        var kind = new EnumType("Kind", "Probe", null, parent, null) { UnderlyingType = slots.Int, Assembly = new MistAssembly("Probe", MistAssemblyKind.Self) };
        kind.MembersList.Add(new EnumMember("A", isDefault: true, HandBuiltModel.Literal(slots.Int, 1L)));
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());
        var instance = Assert.Single(UnionSpecialization.InstancesOf(parent));
        using var copy = UnionSpecialization.For(instance);
        using var closed = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(instance));
        var writer = new CSharpWriter();

        EnumEmitter.Emit(kind, writer, new DiagnosticBag());

        Assert.Contains($"ReferenceEquals(this, Probe.{UnionSpecialization.NameOf(slots.Closed(parent, view))}.Kind.A)", writer.ToString(), StringComparison.Ordinal);
    }

    private void Hold(string holding, ClassType derived)
    {
        var element = parent.TypeParametersList[0];
        var sight = Sight();

        switch(holding)
        {
            case "an abstract over its parameter":
                parent.BaseAbstractTypes.Add(slots.Closed(sight, element));
                break;
            case "an abstract its derived class closes with unknown":
                derived.BaseAbstractTypes.Add(slots.Closed(sight, view));
                break;
            case "an extension over it":
                var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode());
                block.TypeParametersList.Add(new TypeParameter("E", 0, new Scope(null), null!));
                block.ResolvedReceiverType = slots.Closed(parent, block.TypeParametersList[0]);
                unit.Extensions.Add(block);
                break;
            case "an overload taking unknown":
                _ = Method(parent, "Look", element);
                _ = Method(parent, "Look", UnknownType.Instance);
                break;
            case "an overload its derived class takes unknown with":
                _ = Method(parent, "Look", element);
                _ = Method(derived, "Look", UnknownType.Instance);
                break;
            case "an overload taking another type":
                _ = Method(parent, "Look", element);
                _ = Method(parent, "Look", slots.Int);
                break;
        }
    }

    private void HoldAnother(bool another)
    {
        _ = another ? slots.Closed(box, slots.Int) : null;
    }

    private bool Copied(ClassType type)
    {
        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());
        return UnionSpecialization.Specializes(type);
    }

    private ClassType Chain(ClassType owner, string handed)
    {
        var element = owner.TypeParametersList[0];
        var pair = new TupleType([view, slots.Int]);
        var held = HandBuiltRefinements.Local(view, "k");
        var tuple = new TupleLiteralExpression(HandBuiltModel.Node(), [held, HandBuiltModel.Literal(slots.Int, 3L)], [null, null], pair);
        (IMistType Taken, IMistType Target, Expression Value) chained = handed switch
        {
            "tuple" => (new TupleType([element, slots.Int]), pair, tuple),
            "lambda of a tuple" => (new FunctionType([], new TupleType([element, slots.Int])), new FunctionType([], pair), Lambda(tuple, null)),
            "lambda" => (new FunctionType([], element), new FunctionType([], view), Lambda(held, null)),
            _ => (new FunctionType([], element), new FunctionType([], view), Lambda(null, held)),
        };
        var constructor = new Constructor(owner.Name, owner, [new Parameter("k", chained.Taken)], default) { DeclaringType = owner };
        owner.ConstructorsList.Add(constructor);
        var derived = Derived(owner);
        var chaining = new Constructor(derived.Name, derived, [], default)
        {
            DeclaringType = derived,
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = constructor,
            ChainParameterTypes = [chained.Target],
        };
        chaining.ChainArgumentsList.Add(chained.Value);
        derived.ConstructorsList.Add(chaining);
        return derived;
    }

    private static LambdaExpression Lambda(Expression? result, Expression? returned)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], result, returned is null ? null : HandBuiltModel.Block(LifetimeFragments.Return(returned)), false,
            new FunctionType([], (result ?? returned)!.Type));
    }

    private static AbstractType Sight()
    {
        var sight = new AbstractType("ISight<>", "Probe", new Scope(null), null, null);
        sight.TypeParametersList.Add(new TypeParameter("T", 0, sight.Scope, sight));
        return sight;
    }

    private static void Runs(ClassType owner, Expression value)
    {
        owner.MethodsList.Add(new Method($"Go{owner.MethodsList.Count}", UnknownType.Instance, [], default) { DeclaringType = owner, Body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(value)) });
    }

    private static InvocationExpression Call(Expression? receiver, Method method, params Expression[] arguments)
    {
        Expression callee = receiver is null ? new MethodReferenceExpression(HandBuiltModel.Node(), method)
            : new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(), callee, arguments, method.ReturnType, method, method.ParametersList.ConvertAll(parameter => parameter.Type));
    }

    private static NewExpression Creation(IMistType type)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], constructor: null, [], parameterTypes: null);
    }

    private static StructType GenericStruct()
    {
        var type = HandBuiltModel.Struct("Cell<>");
        type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        return type;
    }

    private Method Overloaded(ClassType owner, IMistType taken, IMistType other)
    {
        _ = Method(owner, "Pick", other);
        return Method(owner, "Pick", taken);
    }

    private Method Inferring(ClassType owner)
    {
        var item = new TypeParameter("U", 0, new Scope(null), null!);
        var method = new Method("Same", slots.Int, [new Parameter("u", item)], default) { DeclaringType = owner };
        method.TypeParametersList.Add(item);
        return method;
    }

    private Method Method(ClassType owner, string name, params IMistType[] taken)
    {
        var method = new Method(name, slots.Int, [.. taken.Select((type, i) => new Parameter($"k{i}", type))], default) { DeclaringType = owner };
        owner.MethodsList.Add(method);
        return method;
    }

    private ClassType Derived(ClassType owner)
    {
        var derived = HandBuiltModel.Class($"H{owner.Name[..^2]}", slots.Closed(owner, view));
        unit.Types.Add(derived);
        _ = slots.Refinements.Built.Model.RegisterType(derived);
        return derived;
    }

    private ClassType Generic(string name, ClassType? over = null)
    {
        var item = new TypeParameter("T", 0, new Scope(null), null!);
        var type = HandBuiltModel.Class(name, over is null ? null : slots.Closed(over, item));
        type.TypeParametersList.Add(over is null ? new TypeParameter("T", 0, type.Scope, type) : item);
        unit.Types.Add(type);
        _ = slots.Refinements.Built.Model.RegisterType(type);
        return type;
    }
}