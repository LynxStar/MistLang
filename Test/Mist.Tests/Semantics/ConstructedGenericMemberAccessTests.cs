// A nested type is carried UNDER the instantiation it is named through: `Box<int>.Wrapper` is a construction
// of the nested definition enclosed by `Box<int>`, distinct from `Box<string>.Wrapper`, with Box's T bound in
// its members, and the same type whether inferred from a member or written in a type position. Standard's
// combinators resolve at the instantiation named rather than at the alias's void.

using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class ConstructedGenericMemberAccessTests
{
    [Trait("Tier", "2")]
    [Fact]
    public void AStaticThroughAnInstantiationBindsToTheMember()
    {
        var call = new Fixture().Bind<InvocationExpression>("var described = Box<int>.Describe();");

        Assert.Equal("Describe", call.Method?.Name);
        Assert.Equal(WellKnownTypes.String.FullyQualifiedName, call.Type.FullyQualifiedName);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void TheInstantiationSubstitutesIntoTheMember()
    {
        var call = new Fixture().Bind<InvocationExpression>("var made = Box<int>.Make(3);");

        Assert.Equal("Make", call.Method?.Name);
        Assert.Equal(WellKnownTypes.Int32.FullyQualifiedName, call.Type.FullyQualifiedName);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void ANestedTypeThroughAnInstantiationIsCarriedUnderIt()
    {
        var call = new Fixture().Bind<InvocationExpression>("var info = Box<int>.Wrapper.Info();");

        Assert.Equal("Info", call.Method?.Name);
        Assert.Equal("Box<int>.Wrapper", TypeDisplay.Mist(ReceiverTypeOf(call)));
        Assert.Equal("Box<int>", TypeDisplay.Mist(ReceiverTypeOf(call).Enclosing!));
    }

    [Trait("Tier", "2")]
    [Fact]
    public void TheInstantiationSubstitutesIntoTheNestedTypesMembers()
    {
        var call = new Fixture().Bind<InvocationExpression>("var echoed = Box<int>.Wrapper.Echo(3);");

        Assert.Equal(WellKnownTypes.Int32.FullyQualifiedName, call.Type.FullyQualifiedName);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void ANestedTypeReturnedByAMemberIsCarriedUnderTheReceiver()
    {
        var call = new Fixture().Bind<InvocationExpression>("var made = Box<int>.Wrapper.Make();");

        Assert.Equal("Box<int>.Wrapper", TypeDisplay.Mist(call.Type));
        Assert.Same(ReceiverTypeOf(call), call.Type);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void TwoInstantiationsCarryTwoNestedTypes()
    {
        var f = new Fixture();
        var receivers = new[]
        {
            ReceiverTypeOf(f.Bind<InvocationExpression>("var a = Box<int>.Wrapper.Info();")),
            ReceiverTypeOf(f.Bind<InvocationExpression>("var b = Box<string>.Wrapper.Info();")),
            ReceiverTypeOf(f.Bind<InvocationExpression>("var c = Box<int>.Wrapper.Info();")),
        };

        Assert.NotSame(receivers[0], receivers[1]);
        Assert.Same(receivers[0], receivers[2]);
    }

    /// <summary>
    /// The nested type is found on a base, so the instantiation reaches it only through the base's
    /// own construction -- the same composition an inherited field's type needs.
    /// </summary>
    [Trait("Tier", "2")]
    [Fact]
    public void ANestedTypeDeclaredOnAGenericBaseIsCarriedThroughTheBase()
    {
        var call = new Fixture().Bind<InvocationExpression>("var picked = Derived<int>.Inner.Pick(4);");

        Assert.Equal(WellKnownTypes.Int32.FullyQualifiedName, call.Type.FullyQualifiedName);
        Assert.Equal("Base<int>.Inner", TypeDisplay.Mist(ReceiverTypeOf(call)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("TextBox.Wrapper.Echo(\"a\")", "Box<string>.Wrapper")]
    [InlineData("Swarm.Wrapper.Echo(\"a\")", "Box<string>.Wrapper")]
    [InlineData("TextBox.Wrapper.Info()", "Box<string>.Wrapper")]
    public void ANestedTypeReachedThroughANameOfAnInstantiationIsCarriedUnderIt(string call, string receiver)
    {
        var bound = new Fixture().Bind<InvocationExpression>($"var reached = {call};");

        Assert.Equal(receiver, TypeDisplay.Mist(ReceiverTypeOf(bound)));
        Assert.Equal(WellKnownTypes.String.FullyQualifiedName, bound.Type.FullyQualifiedName);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void ANestedTypeWrittenInTypePositionIsTheCarriedType()
    {
        var declaration = new Fixture().Types.Declare("Box<int>.Wrapper w = Box<int>.Wrapper.Make();");

        Assert.Equal("Box<int>.Wrapper", TypeDisplay.Mist(declaration.Local.Type));
        Assert.Same(declaration.Initializer!.Type, declaration.Local.Type);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void ANestedTypeInTypePositionTargetsANew()
    {
        var creation = new Fixture().Bind<NewExpression>("Box<string>.Wrapper w = new();");

        Assert.Equal("Box<string>.Wrapper", TypeDisplay.Mist(creation.Type));
    }

    [Trait("Tier", "2")]
    [Fact]
    public void ANestedTypeOnAGenericBaseIsNamedThroughTheDeriverInTypePosition()
    {
        var declaration = new Fixture().Types.Declare("Derived<int>.Inner i = new();");

        Assert.Equal("Base<int>.Inner", TypeDisplay.Mist(declaration.Local.Type));
        Assert.Same(declaration.Initializer!.Type, declaration.Local.Type);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void AGenericNestedTypeWrittenInTypePositionIsTheCarriedType()
    {
        var declaration = new Fixture().Types.Declare("Box<string>.Pair<int> p = new Box<string>().Paired();");
        var type = Assert.IsType<ConstructedType>(declaration.Local.Type);

        Assert.Equal("Box<string>.Pair<int>", TypeDisplay.Mist(type));
        Assert.Equal("Box<string>", TypeDisplay.Mist(type.Enclosing!));
        Assert.Same(declaration.Initializer!.Type, type);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void AGenericNestedTypeOnAGenericBaseIsNamedThroughTheDeriver()
    {
        var declaration = new Fixture().Types.Declare("Derived<int>.Held<string> h = new();");

        Assert.Equal("Base<int>.Held<string>", TypeDisplay.Mist(declaration.Local.Type));
    }

    [Trait("Tier", "2")]
    [Fact]
    public void AGenericNestedTypeNamedInADerivationIsCarriedUnderTheBase()
    {
        var f = new Fixture();
        var types = new[]
        {
            f.Types.Declare("var inherited = new Swarm().Made();").Local.Type,
            f.Types.Declare("var direct = new Box<string>().Paired();").Local.Type,
        };

        Assert.Equal("Box<string>.Pair<int>", TypeDisplay.Mist(types[0]));
        Assert.Same(types[1], types[0]);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void AStaticReadThroughAGenericNestedTypeInADerivationIsSubstituted()
    {
        var f = new Fixture();
        var body = new BindingContext(new BodyScope(new MethodScope(f.Swarm.Scope)), f.Types.Binding.Built.Type("Int32"));
        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("""var tagged = Pair<int>.Tag("s");"""), body, f.Types.Binding.Builder));

        _ = StatementBinder.BindStatement(ParsedSyntax.Statement("return tagged.Length;"), body, f.Types.Binding.Builder);

        Assert.Empty(f.Types.Binding.Diagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal(WellKnownTypes.String.FullyQualifiedName, declaration.Local.Type.FullyQualifiedName);
    }

    [Trait("Tier", "2")]
    [Theory]
    [InlineData("Box<int>.Wrapper? maybe = Box<int>.Wrapper.Make();", "Box<int>.Wrapper | void")]
    [InlineData("Box<int>.Wrapper[] many = [Box<int>.Wrapper.Make()];", "Box<int>.Wrapper[]")]
    public void ANestedTypeTakesTheSuffixesANamedOneTakes(string statement, string display)
    {
        Assert.Equal(display, TypeDisplay.Mist(new Fixture().Types.Declare(statement).Local.Type));
    }

    [Trait("Tier", "2")]
    [Fact]
    public void ANestedNameNothingDeclaresIsRefusedAsAType()
    {
        var f = new Fixture();

        _ = f.Types.Resolve("Box<int>.Missing");

        _ = Assert.Single(f.Types.Binding.Diagnostics.ToImmutableArray(), d => d.Number.Value == "MIST0298" && d.Severity == DiagnosticSeverity.Error);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("var n = Sized<7>.N;", 0)]
    [InlineData("var n = Seven.N;", 0)]
    [InlineData("var n = Fixed.N;", 1)]
    [InlineData("var n = Forwarding<3>.N;", 1)]
    public void ADependentValueIsReadThroughTheProjectionOfTheTypeDeclaringIt(string statement, int throughBases)
    {
        var access = new Fixture().Bind<MemberAccessExpression>(statement);
        var property = Assert.IsType<PropertyResult>(access.Member);

        Assert.Equal("N", property.Property.ProjectedParameter?.Name);
        Assert.Equal("Sized", TypeDisplay.Mist(property.Property.DeclaringType!));
        Assert.Equal(throughBases, property.BaseConstructions.Count);
        Assert.Equal(WellKnownTypes.Int32.FullyQualifiedName, access.Type.FullyQualifiedName);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADependentValueIsReadThroughAnInstanceAsTheParameterItself()
    {
        var f = new Fixture();
        _ = f.Types.Declare("var s = new Sized<7>();");
        var access = f.Bind<MemberAccessExpression>("var n = s.N;");

        Assert.Equal("N", Assert.IsType<TypeParameter>(Assert.IsType<TypeResult>(access.Member).Type).Name);
        Assert.Equal("Standard.Int32", access.Type.FullyQualifiedName);
        Assert.Equal(7L, Assert.IsType<LiftedType>(Assert.IsType<ConstructedType>(access.Receiver.Type).TypeArguments[0]).Value);
    }

    private static ConstructedType ReceiverTypeOf(InvocationExpression call)
    {
        var access = Assert.IsType<MemberAccessExpression>(call.Receiver);
        var reference = Assert.IsType<TypeReferenceExpression>(access.Receiver);

        return Assert.IsType<ConstructedType>(reference.ReferencedType);
    }

    private sealed class Fixture
    {
        public TypeResolutionFragments Types { get; } = new();

        public ClassType Swarm { get; }

        public Fixture()
        {
            var f = Types.Binding;
            var integer = f.Built.Type("Int32");
            var text = f.Built.Type("String");
            _ = Types.RegisterArray();
            ClosingFragments.AddProperty(text, "Length", integer, automatic: true, isStatic: false);

            var box = Types.Generic("Box", "T");
            var held = box.TypeParametersList[0];
            Constructor(box);
            Static(box, "Describe", text);
            Static(box, "Make", held, held);

            var wrapper = Nested(box, "Wrapper");
            var openBox = Close(box, [held]);
            var openWrapper = Close(wrapper, [], openBox);
            Static(wrapper, "Info", text);
            Static(wrapper, "Echo", held, held);
            Static(wrapper, "Make", openWrapper);

            var pair = Nested(box, "Pair<>");
            _ = DeclarationFragments.Parameter(pair, pair.Scope, "U");
            Static(pair, "Tag", held, held);
            _ = BindingFragments.Member(box, "Paired", Close(pair, [integer], openBox));

            var basis = Types.Generic("Base", "T");
            var baseSlot = basis.TypeParametersList[0];
            var inner = Nested(basis, "Inner");
            Static(inner, "Pick", baseSlot, baseSlot);
            var nestedHeld = Nested(basis, "Held<>");
            _ = DeclarationFragments.Parameter(nestedHeld, nestedHeld.Scope, "U");
            var derived = Types.Generic("Derived", "T");
            derived.BaseType = Close(basis, [derived.TypeParametersList[0]]);

            Swarm = new ClassType("Swarm", "Probe", f.Types, null, null) { BaseType = Close(box, [text]) };
            f.Register(Swarm);
            Constructor(Swarm);
            _ = BindingFragments.Member(Swarm, "Made", Close(pair, [integer], (ConstructedType)Swarm.BaseType));
            var textBox = Types.RegisterAlias("TextBox", "public type TextBox = Box<string>;");
            textBox.AliasedType = Swarm.BaseType;
            RegisterValueProjection();
        }

        public T Bind<T>(string statement) where T : Expression
        {
            return Assert.IsType<T>(Types.Declare(statement).Initializer);
        }

        private void RegisterValueProjection()
        {
            var f = Types.Binding;
            var integer = f.Built.Type("Int32");
            var sized = Types.Generic("Sized", "N");
            var n = sized.TypeParametersList[0];
            n.IsDependent = true;
            n.Domain = integer;
            n.ValueProperty = new Property("N", integer, DeclarationFragments.Public with { IsStatic = true })
            {
                DeclaringType = sized,
                Getter = new PropertyAccessor(),
                ProjectedParameter = n,
            };
            Constructor(sized);

            var closed = Close(sized, [new LiftedType(integer, 7L)]);
            var seven = Types.RegisterAlias("Seven", "type Seven = Sized<7>;");
            seven.AliasedType = closed;
            f.Register(new ClassType("Fixed", "Probe", f.Types, null, null) { BaseType = closed });
            var forwarding = Types.Generic("Forwarding", "M");
            var m = forwarding.TypeParametersList[0];
            m.IsDependent = true;
            m.Domain = f.Built.Type("Int16");
            forwarding.BaseType = Close(sized, [m]);
        }

        private ClassType Nested(ClassType parent, string name)
        {
            var nested = new ClassType(name, "Probe", parent.Scope, parent, null) { Modifiers = DeclarationFragments.Public };
            parent.NestedTypes.Add(nested);
            _ = Types.Binding.Built.Model.RegisterType(nested);
            Constructor(nested);
            return nested;
        }

        private ConstructedType Close(MistType definition, IMistType[] arguments, ConstructedType? enclosing = null)
        {
            return Types.Binding.Built.Interner.GetOrCreateConstructedType(definition, arguments, enclosing);
        }

        private static void Constructor(ClassType owner)
        {
            owner.ConstructorsList.Add(new Constructor(MistType.StripArity(owner.Name), owner, [], DeclarationFragments.Public)
            {
                DeclaringType = owner,
            });
        }

        private static void Static(ClassType owner, string name, IMistType result, params IMistType[] arguments)
        {
            owner.MethodsList.Add(new Method(name, result,
                arguments.Select((type, index) => new Parameter($"p{index}", type)).ToList(),
                DeclarationFragments.Public with { IsStatic = true })
            { DeclaringType = owner });
        }
    }

    [Trait("Tier", "4")]
    [Fact]
    public void AStandardCombinatorResolvesAtTheInstantiationNamed()
    {
        var model = StandardModelProbe.Build(
            "Task<int>[] pending = new Task<int>[0];\nvar all = Task<int>.WhenAll(pending);", out var diagnostics);
        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var run = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]).MethodsList.Single(m => m.Name == "Run");
        var declaration = run.Body!.Statements.OfType<LocalDeclarationStatement>().Last();
        var dropped = Assert.IsType<InvocationExpression>(declaration.Initializer);
        var call = Assert.IsType<InvocationExpression>(TaskResult.Dropped(dropped));

        Assert.Equal("WhenAll", call.Method?.Name);
        Assert.Equal("Task<int>[]", TypeDisplay.Mist(call.ParameterTypes![0]));
        Assert.Equal("int[]", TypeDisplay.Mist(dropped.Type));
    }
}