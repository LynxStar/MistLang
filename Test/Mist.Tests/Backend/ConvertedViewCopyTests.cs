using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed partial class ConvertedViewCopyTests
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

    [Fact]
    public void ABaseCopiedPerClosingIsListedForWithholdingAndTheClassItIsClosedOverIsNot()
    {
        _ = Chain(parent, "tuple");
        HoldAnother(another: true);

        var copied = UnionSpecialization.Copied(slots.Refinements.Built.Model);

        Assert.Contains(parent, copied);
        Assert.DoesNotContain(box, copied);
    }

    [Theory]
    [InlineData("function answering it", true)]
    [InlineData("function answering a tuple of it", true)]
    [InlineData("function taking one that takes it", true)]
    [InlineData("function taking it", false)]
    [InlineData("group answering it", true)]
    [InlineData("group through a view", true)]
    [InlineData("group taking it", false)]
    [InlineData("group answering a parameter", false)]
    [InlineData("group answering a parameter closed with the view", true)]
    [InlineData("group answering its own parameter closed with the view", true)]
    [InlineData("function answering a fixed view", false)]
    [InlineData("group answering a fixed view", false)]
    [InlineData("function that is void", false)]
    [InlineData("function that is a default", false)]
    public void ABaseConstructorHandedADelegateIsCopiedWhereCSharpHasNoConversionToTheClosing(string handed, bool copied)
    {
        _ = Chain(parent, handed);

        Assert.Equal(copied, Copied(parent));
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
    [InlineData("hands its parameter to itself", true)]
    [InlineData("adds its parameter to a list", false)]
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
            "hands its parameter to itself" => Call(null, Method(parent, "Take", element), held),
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
    [InlineData("converts to its own class", false)]
    [InlineData("converts to another class", false)]
    [InlineData("casts to another class", false)]
    [InlineData("calls an extension of a number", true)]
    [InlineData("calls an extension of its parameter", false)]
    [InlineData("calls an extension of itself", false)]
    [InlineData("names an extension of its parameter", false)]
    [InlineData("reads an extension property of its parameter", false)]
    [InlineData("hands an extension an overloaded argument", false)]
    [InlineData("adds an overloaded element", false)]
    [InlineData("calls a method a number keys", true)]
    [InlineData("calls a method its parameter keys", false)]
    [InlineData("names itself", false)]
    [InlineData("states itself to a method", false)]
    public void ABaseStaysGenericWhereItsBodyReachesAnotherDeclarationThroughItsParameter(string body, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        var element = parent.TypeParametersList[0];
        var held = HandBuiltRefinements.Local(element, "k");
        var self = new ThisExpression(HandBuiltModel.Node(), slots.Closed(parent, element));
        var number = HandBuiltModel.Literal(slots.Int, 1L);
        var tool = HandBuiltModel.Class("Tool");

        Runs(parent, body switch
        {
            "converts to its own class" => new ImplicitConversionExpression(HandBuiltModel.Node(), held, slots.Closed(parent, element), [Converting(parent, element)]),
            "converts to another class" => new ImplicitConversionExpression(HandBuiltModel.Node(), held, slots.Closed(Generic("Wrap<>"), element), [Converting(Generic("Wrap<>"), element)]),
            "casts to another class" => new CastExpression(HandBuiltModel.Node(), held, slots.Closed(Generic("Wrap<>"), element), [Converting(Generic("Wrap<>"), element)], slots.Closed(Generic("Wrap<>"), element)),
            "calls an extension of a number" => Call(number, Extending(slots.Int)),
            "calls an extension of its parameter" => Call(held, Extending(element)),
            "calls an extension of itself" => Call(self, Extending(self.Type)),
            "names an extension of its parameter" => new FunctionReferenceExpression(HandBuiltModel.Node(), held, Extending(element), new FunctionType([], slots.Int)),
            "reads an extension property of its parameter" => Tagged(held),
            "hands an extension an overloaded argument" => Call(number, Extending(slots.Int, UnknownType.Instance, HandBuiltModel.Class("Y", view)), held),
            "adds an overloaded element" => new NewExpression(HandBuiltModel.Node(), tool, [], constructor: null,
                [new ObjectInitializerAssignment(HandBuiltModel.Node(), null, held, UnknownType.Instance, Overloaded(tool, UnknownType.Instance, HandBuiltModel.Class("Y", view)))], parameterTypes: null),
            "calls a method a number keys" => Call(null, Keyed(slots.Int)),
            "calls a method its parameter keys" => Call(null, Keyed(element)),
            "names itself" => new TypeLiteralExpression(HandBuiltModel.Node(), self.Type, slots.Int),
            _ => new MethodReferenceExpression(HandBuiltModel.Node(), Inferring(tool), [self.Type]),
        });

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("reads a field", true)]
    [InlineData("compares a field", true)]
    [InlineData("tests a type", true)]
    [InlineData("writes it in text", true)]
    [InlineData("reads a field of its parameter", false)]
    [InlineData("reads a member of an abstract", false)]
    [InlineData("writes a field", false)]
    [InlineData("tests a field", false)]
    [InlineData("calls a method", false)]
    [InlineData("reads an element", false)]
    [InlineData("walks it", false)]
    [InlineData("joins it to text", false)]
    [InlineData("appends it to text", false)]
    [InlineData("applies an operator", false)]
    [InlineData("lends it", false)]
    public void ABaseStaysGenericWhereCSharpWouldBindAnOperationByTheObjectsOwnClass(string body, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        var element = parent.TypeParametersList[0];
        var held = HandBuiltRefinements.Local(element, "k");
        var part = HandBuiltRefinements.Local(slots.Closed(box, element), "b");
        var count = new Field("N", slots.Int, default, default) { DeclaringType = box };
        var one = HandBuiltModel.Literal(slots.Int, 1L);

        Runs(parent, body switch
        {
            "reads a field" => Read(part, count),
            "compares a field" => new BinaryExpression(HandBuiltModel.Node(), Read(part, count), BinaryOperatorKind.LessThan, one, slots.Int),
            "tests a type" => new IsPatternExpression(HandBuiltModel.Node(), held, PatternFragments.Test(HandBuiltModel.Class("Y", view)), slots.Int),
            "writes it in text" => new InterpolatedStringExpression(HandBuiltModel.Node(), [new InterpolatedStringHole(held)], slots.Refinements.String),
            "reads a field of its parameter" => Read(held, count),
            "reads a member of an abstract" => Read(part, new Field("N", slots.Int, default, default) { DeclaringType = Sight() }),
            "writes a field" => HandBuiltRefinements.Assign(Read(part, count), one),
            "tests a field" => new IsPatternExpression(HandBuiltModel.Node(), part, PatternFragments.Members(part.Type, null, PatternFragments.On(count, part.Type, PatternFragments.Any(slots.Int))), slots.Int),
            "calls a method" => Call(part, Method(box, "Go")),
            "reads an element" => new IndexExpression(HandBuiltModel.Node(), part, one, slots.Int),
            "joins it to text" => new BinaryExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(slots.Refinements.String, "a"), BinaryOperatorKind.Add, held, slots.Refinements.String),
            "appends it to text" => new CompoundAssignmentExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(slots.Refinements.String, "r"), BinaryOperatorKind.Add, held, slots.Refinements.String, @operator: null, IncrementForm.None),
            "applies an operator" => new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, held, slots.Int),
            "lends it" => Call(null, Lending(element), held),
            _ => one,
        });

        if(body == "walks it")
        {
            Does(parent, new ForEachStatement(new LocalVariable("each", slots.Int), part, HandBuiltModel.Block()));
        }

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("nothing", true)]
    [InlineData("an overload of its own", false)]
    [InlineData("a conversion", false)]
    public void ABaseStaysGenericWhereADerivedClassOffersTheBinderAnotherOverload(string offered, bool copied)
    {
        var derived = Chain(parent, "tuple");
        HoldAnother(true);
        var own = Named("Y", view);
        var text = HandBuiltModel.Class("Text");
        (text.Assembly, text.Modifiers) = (new MistAssembly("System.Runtime", MistAssemblyKind.Ambient), new MemberModifiers { IsSealed = true });

        if(offered == "a conversion")
        {
            own.CastOperatorsList.Add(HandBuiltModel.Conversion(own, own, text));
        }

        Runs(parent, Call(null, Overloaded(parent, parent.TypeParametersList[0], text), HandBuiltRefinements.Local(parent.TypeParametersList[0], "k")));

        if(offered == "an overload of its own")
        {
            _ = Method(derived, "Pick", own);
        }

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("its parameter", true)]
    [InlineData("a reference to its parameter", false)]
    [InlineData("a tuple", false)]
    [InlineData("a tuple as unknown", false)]
    [InlineData("a tuple it stores", true)]
    public void ABaseStaysGenericWhereItsBodyHandsAnotherGenericWhatACopyTypesDifferently(string handed, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        var element = parent.TypeParametersList[0];
        var shelf = Generic("Shelf<>");
        var pair = new TupleType([element, slots.Int]);
        var value = HandBuiltRefinements.Local(handed.StartsWith("a tuple", StringComparison.Ordinal) ? pair : element, "k");
        var taken = shelf.TypeParametersList[0];
        IMistType written = handed switch
        {
            "a tuple as unknown" => UnknownType.Instance,
            "a tuple" or "a tuple it stores" => new TupleType([taken, slots.Int]),
            _ => taken,
        };
        var parameter = new Parameter("x", written, handed == "a reference to its parameter" ? new ParameterModifier(false, true, default, ByRefDirection.Ref) : default);
        var owner = handed == "a tuple it stores" ? parent : shelf;
        var method = new Method("Put", slots.Int, [parameter], default) { DeclaringType = owner };
        owner.MethodsList.Add(method);
        var closed = written is TypeParameter ? element : handed == "a tuple as unknown" ? written : pair;

        Runs(parent, new InvocationExpression(HandBuiltModel.Node(),
            new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(HandBuiltModel.Class("Held", slots.Closed(owner, element)), "l"), "Put", slots.Int), [value], slots.Int, method, [closed]));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("its parameter", true)]
    [InlineData("a tuple", false)]
    [InlineData("a function", false)]
    [InlineData("a ref struct", false)]
    public void ABaseStaysGenericWhereAnotherGenericAnswersWhatACopyTypesDifferently(string answered, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        var element = parent.TypeParametersList[0];
        var shelf = Generic("Shelf<>");
        var window = GenericStruct();
        window.Modifiers = new MemberModifiers { IsRef = answered == "a ref struct" };
        IMistType type = answered switch
        {
            "a tuple" => new TupleType([element, slots.Int]),
            "a function" => new FunctionType([], element),
            "a ref struct" => slots.Closed(window, element),
            _ => element,
        };
        var method = new Method("Give", type, [], default) { DeclaringType = shelf };

        Runs(parent, new InvocationExpression(HandBuiltModel.Node(),
            new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(HandBuiltModel.Class("Held", slots.Closed(shelf, element)), "l"), "Give", type), [], type, method, []));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("a number", true)]
    [InlineData("its parameter", false)]
    [InlineData("itself", false)]
    public void ABaseStaysGenericWhereItsBodyKeysAContextByItsParameter(string key, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        var element = parent.TypeParametersList[0];
        var value = HandBuiltRefinements.Local(key switch { "a number" => slots.Int, "itself" => slots.Closed(parent, element), _ => element }, "k");
        parent.MethodsList.Add(new Method("Go", slots.Int, [], default) { DeclaringType = parent, Body = HandBuiltModel.Block(new WithBlockStatement(value, HandBuiltModel.Block())) });

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("a parameter", "itself", true)]
    [InlineData("a context", "itself", false)]
    [InlineData("a context", "a nested class", false)]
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
        else if(declared == "a context")
        {
            owner.MethodsList.Add(new Method("Use", slots.Int, [], default) { DeclaringType = owner, ContextBindingsList = { new ContextBinding(element, "c") } });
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
    [InlineData("a field of a value", true)]
    [InlineData("a value handed beside an overload", false)]
    [InlineData("a method of a value", false)]
    [InlineData("a value joined to text", false)]
    [InlineData("a list", false)]
    [InlineData("a tuple", false)]
    public void ABaseStaysGenericWhereCodeOutsideItWouldMeanAnotherThing(string read, bool copied)
    {
        var derived = Chain(parent, "tuple");
        HoldAnother(true);
        var element = parent.TypeParametersList[0];
        IMistType type = read switch { "a list" => slots.Closed(Generic("Shelf<>"), element), "a tuple" => new TupleType([element, slots.Int]), _ => element };
        var field = new Field("V", type, default, default) { DeclaringType = parent };
        parent.FieldsList.Add(field);
        var value = new FieldReferenceExpression(HandBuiltModel.Node(), field, TypeSubstitution.ForReceiver(slots.Closed(parent, view)).Apply(type, interner: null));

        Runs(derived, read switch
        {
            "a field of a value" => Read(value, new Field("N", slots.Int, default, default) { DeclaringType = box }),
            "a value handed beside an overload" => Call(null, Overloaded(derived, view, HandBuiltModel.Class("Y", view)), value),
            "a method of a value" => Call(value, Method(box, "Go")),
            "a value joined to text" => new BinaryExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(slots.Refinements.String, "a"), BinaryOperatorKind.Add, value, slots.Refinements.String),
            _ => value,
        });

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("a lambda", true)]
    [InlineData("a function held in a variable", false)]
    public void ABaseStaysGenericWhereCodeOutsideItHandsItAFunctionAlreadyMade(string handed, bool copied)
    {
        var derived = Chain(parent, "tuple");
        HoldAnother(true);
        var made = new FunctionType([view], slots.Int);
        var take = Method(parent, "Take", new FunctionType([parent.TypeParametersList[0]], slots.Int));

        Runs(derived, Call(null, take, handed == "a lambda" ? Lambda(HandBuiltModel.Literal(slots.Int, 1L), null) : HandBuiltRefinements.Local(made, "f")));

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
        var writer = new CSharpWriter();

        var name = InTheCopy(() => EnumEmitter.Emit(kind, writer, new DiagnosticBag()));

        Assert.Contains($"ReferenceEquals(this, Probe.{name}.Kind.A)", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ACopyClosedWithUnknownIsClonedAsItsOwnClass()
    {
        var self = "";

        var name = InTheCopy(() => self = DerivedCloneEmitter.SelfName(parent));

        Assert.Equal($"Probe.{name}", self);
    }

    [Theory]
    [InlineData("an extension method", true, "((Probe.Shelf<dynamic>)l).Same(")]
    [InlineData("a method", true, "((Probe.Shelf<dynamic>)l).Same(")]
    [InlineData("an extension method", false, "l.Same(")]
    public void ACopyNamesTheClassOfAReceiverItHandsALambda(string called, bool handsLambda, string expected)
    {
        var list = HandBuiltRefinements.Local(slots.Closed(Generic("Shelf<>"), parent.TypeParametersList[0]), "l");
        var written = "";

        _ = InTheCopy(() => written = BodyEmitter.Render(Projected(list, called, handsLambda), new DiagnosticBag()));

        Assert.StartsWith(expected, written, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACopyNamesTheClassOfAListHandedToWhatSuchACallAnswers(bool throughLocal)
    {
        var element = parent.TypeParametersList[0];
        var list = HandBuiltRefinements.Local(slots.Closed(Generic("Shelf<>"), element), "l");
        var sight = slots.Closed(Sight(), element);
        var joining = new Method("Join", sight, [new Parameter("k", sight)], new MemberModifiers { IsClrProjected = true })
        {
            DeclaringType = HandBuiltModel.Class("Tool"),
            ClrReceiver = default(ParameterModifier),
        };
        var answered = Projected(list, "an extension method", handsLambda: true, sight);
        var local = new LocalVariable("w", sight);
        var joined = Call(throughLocal ? new LocalReferenceExpression(HandBuiltModel.Node(), local) : answered, joining, list);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, answered));
        var written = "";
        var isDynamic = true;

        _ = InTheCopy(() =>
        {
            using var names = LocalNames.Enter(body, []);
            BodyEmitter.EmitBlock(body, [], new CSharpWriter(), new DiagnosticBag());
            (written, isDynamic) = (BodyEmitter.Render(joined, new DiagnosticBag()), DynamicOperands.Is(joined));
        });

        Assert.EndsWith(".Join((Probe.Shelf<dynamic>)(l))", written, StringComparison.Ordinal);
        Assert.False(isDynamic);
    }

    [Theory]
    [InlineData(true, "var w = ")]
    [InlineData(false, "Probe.ISight<Probe.Box<object>> w = ")]
    public void ALocalHoldingWhatSuchACallAnswersTakesItsTypeFromTheCall(bool handsLambda, string expected)
    {
        var element = parent.TypeParametersList[0];
        var list = HandBuiltRefinements.Local(slots.Closed(Generic("Shelf<>"), element), "l");
        var local = new LocalVariable("w", slots.Closed(Sight(), element));
        var writer = new CSharpWriter();

        _ = InTheCopy(() => BodyEmitter.EmitBlock(
            HandBuiltModel.Block(new LocalDeclarationStatement(local, Projected(list, "an extension method", handsLambda, local.Type))), [], writer, new DiagnosticBag()));

        Assert.Contains(expected, writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("the parameter", true, "dynamic")]
    [InlineData("the parameter", false, "dynamic")]
    [InlineData("an array", true, "dynamic[]")]
    [InlineData("an array of functions that answer", true, "System.Func<dynamic>[]")]
    [InlineData("a function that answers", true, "System.Func<dynamic>")]
    [InlineData("a sequence", true, "System.Collections.Generic.IEnumerable<Probe.Box<object>>")]
    [InlineData("a function that takes", false, null)]
    [InlineData("an array of functions that take", false, null)]
    [InlineData("a function that takes a function that takes", true, "System.Func<System.Action<dynamic>, int>")]
    [InlineData("a function that takes an array of functions that take", true, "System.Func<System.Action<dynamic>[], int>")]
    [InlineData("a function that takes a function that answers", false, null)]
    public void ACopyHandsASequenceExtensionTheElementsOfAListAsItHoldsThem(string held, bool handsLambda, string? expected)
    {
        var sequence = new AbstractType(WellKnownTypes.IEnumerable.Name, WellKnownTypes.IEnumerable.Namespace, new Scope(null), null, null);
        sequence.TypeParametersList.Add(new TypeParameter("T", 0, sequence.Scope, sequence));
        var block = new ExtensionBlock("self", "System.Linq", new Scope(null), null) { CarrierName = "Enumerable" };
        var source = new TypeParameter("TSource", 0, block.Scope, null);
        block.TypeParametersList.Add(source);
        block.ResolvedReceiverType = slots.Closed(sequence, source);
        var parameter = parent.TypeParametersList[0];
        IMistType element = held switch
        {
            "an array" => SizedSequenceTypes.ArrayOf(parameter, null),
            "an array of functions that answer" => SizedSequenceTypes.ArrayOf(new FunctionType([], parameter), null),
            "a function that answers" => new FunctionType([], parameter),
            "a sequence" => slots.Closed(sequence, parameter),
            "a function that takes" => new FunctionType([parameter], slots.Int),
            "an array of functions that take" => SizedSequenceTypes.ArrayOf(new FunctionType([parameter], slots.Int), null),
            "a function that takes a function that takes" => new FunctionType([new FunctionType([parameter], SizedSequenceTypes.VoidType)], slots.Int),
            "a function that takes an array of functions that take" => new FunctionType([SizedSequenceTypes.ArrayOf(new FunctionType([parameter], SizedSequenceTypes.VoidType), null)], slots.Int),
            "a function that takes a function that answers" => new FunctionType([new FunctionType([], parameter)], slots.Int),
            _ => parameter,
        };
        var list = HandBuiltRefinements.Local(slots.Closed(Generic("Shelf<>"), element), "l");
        var call = Projected(list, "an extension method", handsLambda, block: block, closing: TypeSubstitution.ForParameters([source], [element]));
        var written = "";

        _ = InTheCopy(() => written = BodyEmitter.Render(call, new DiagnosticBag()));

        Assert.StartsWith(expected is null ? "System.Linq.Enumerable.Same(l"
            : $"System.Linq.Enumerable.Same<{expected}>(System.Linq.Enumerable.Cast<{expected}>((System.Collections.IEnumerable)l)", written, StringComparison.Ordinal);
    }

    private InvocationExpression Projected(Expression receiver, string called, bool handsLambda, IMistType? answered = null, ExtensionBlock? block = null, TypeSubstitution? closing = null)
    {
        var taken = new FunctionType([], slots.Int);
        var method = new Method("Same", answered ?? slots.Int, handsLambda ? [new Parameter("f", taken)] : [], new MemberModifiers { IsClrProjected = true })
        {
            DeclaringType = HandBuiltModel.Class("Tool"),
            ClrReceiver = called == "a method" ? null : default(ParameterModifier),
            DeclaringBlock = block,
            ClosedBlock = block,
            BlockClosing = closing ?? TypeSubstitution.Empty,
        };
        return Call(receiver, method, handsLambda ? [Lambda(HandBuiltModel.Literal(slots.Int, 1L), null)] : []);
    }

    private string? InTheCopy(Action emit)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());
        var instance = Assert.Single(UnionSpecialization.InstancesOf(parent));
        using var copy = UnionSpecialization.For(instance);
        using var closed = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(instance));
        emit();
        return UnionSpecialization.NameOf(slots.Closed(parent, view));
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
            _ when handed.StartsWith("function", StringComparison.Ordinal) || handed.StartsWith("group", StringComparison.Ordinal)
                => (Delegate(handed, element), Delegate(handed, view), Handed(handed, Delegate(handed, view))),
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

    private FunctionType Delegate(string handed, IMistType over)
    {
        return handed switch
        {
            "function answering a tuple of it" => new FunctionType([], new TupleType([over, slots.Int])),
            "function taking one that takes it" => new FunctionType([new FunctionType([over], slots.Int)], slots.Int),
            "function taking it" or "group taking it" => new FunctionType([over], slots.Int),
            "function answering a fixed view" or "group answering a fixed view" => new FunctionType([over], view),
            _ => new FunctionType([], over),
        };
    }

    private Expression Handed(string handed, FunctionType type)
    {
        if(handed is "function that is void" or "function that is a default")
        {
            return handed == "function that is void" ? new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, type) : new DefaultExpression(HandBuiltModel.Node(), type);
        }

        var tool = Generic("Tool<>");
        var answering = new TypeParameter("U", 0, new Scope(null), null!);
        var own = handed == "group answering its own parameter closed with the view" ? answering
            : handed == "group through a view" || handed.StartsWith("group answering a parameter", StringComparison.Ordinal) ? tool.TypeParametersList[0] : type.ReturnType;
        var method = new Method("Make", own, [.. type.ParameterTypes.Select(taken => new Parameter("k", taken))],
            new MemberModifiers { IsStatic = handed != "group through a view" })
        {
            DeclaringType = tool,
        };
        if(own == answering)
        {
            method.TypeParametersList.Add(answering);
        }

        Expression? receiver = handed == "group through a view" ? HandBuiltRefinements.Local(slots.Closed(tool, view), "t")
            : handed == "group answering a parameter closed with the view" ? new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(tool, view)) : null;
        return handed.StartsWith("function", StringComparison.Ordinal) ? HandBuiltRefinements.Local(type, "f")
            : new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, method, type) { TypeArguments = own == answering ? [view] : [] };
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
        Does(owner, HandBuiltRefinements.Evaluate(value));
    }

    private static void Does(ClassType owner, Statement statement)
    {
        owner.MethodsList.Add(new Method($"Go{owner.MethodsList.Count}", UnknownType.Instance, [], default) { DeclaringType = owner, Body = HandBuiltModel.Block(statement) });
    }

    private static MemberAccessExpression Read(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, field.DeclaringType!, []));
    }

    private Method Lending(IMistType type)
    {
        return new Method("Lend", slots.Int, [new Parameter("k", type, new ParameterModifier(false, true, default, ByRefDirection.Ref))], default) { DeclaringType = parent };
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

    private static ConversionFunction Converting(ClassType owner, TypeParameter element)
    {
        var declared = owner.TypeParametersList[0];
        var closed = new ConstructedType(owner, [element]);
        return new ConversionFunction(HandBuiltModel.Conversion(owner, declared, new ConstructedType(owner, [declared])), element, closed) { Closing = TypeSubstitution.ForReceiver(closed) };
    }

    private Method Extending(IMistType receiver, params IMistType[] overloads)
    {
        var block = Block();
        var methods = overloads.DefaultIfEmpty(null).Select(taken => new Method("Same", slots.Int, taken is null ? [] : [new Parameter("o", taken)], default)
        {
            DeclaringBlock = block,
            BlockClosing = TypeSubstitution.Empty.With(block.TypeParametersList[0], receiver),
        }).ToList();
        block.MethodsList.AddRange(methods);
        return methods[0];
    }

    private ExtensionPropertyAccessExpression Tagged(LocalReferenceExpression receiver)
    {
        var block = Block();
        return new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), receiver, new Property("Tag", slots.Int, default), "Carrier", slots.Int)
        {
            Block = block,
            BlockClosing = TypeSubstitution.Empty.With(block.TypeParametersList[0], receiver.Type),
        };
    }

    private static ExtensionBlock Block()
    {
        var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode());
        block.TypeParametersList.Add(new TypeParameter("E", 0, new Scope(null), null!));
        block.ResolvedReceiverType = block.TypeParametersList[0];
        return block;
    }

    private Method Keyed(IMistType key)
    {
        return new Method("Use", slots.Int, [], default) { DeclaringType = HandBuiltModel.Class("Reader"), ContextBindingsList = { new ContextBinding(key, "c") } };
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
        return Named($"H{owner.Name[..^2]}", slots.Closed(owner, view));
    }

    private ClassType Named(string name, ConstructedType over)
    {
        var derived = HandBuiltModel.Class(name, over);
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