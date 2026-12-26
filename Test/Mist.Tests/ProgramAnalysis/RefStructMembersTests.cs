using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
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

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefStructMembersTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly AbstractType contract;
    private readonly StructType root;
    private readonly StructType leaf;

    public RefStructMembersTests()
    {
        contract = fragment.Abstract("IDef");
        root = Structure("Root", isRef: false);
        root.BaseAbstractTypes.Add(contract);
        leaf = Structure("Leaf", isRef: true);
        leaf.BaseType = root;
    }

    private MistType Integer => fragment.Built.Type("Int32");

    private ThisExpression This => new(HandBuiltModel.Node(), root);

    [Theory]
    [InlineData("stored")]
    [InlineData("optional")]
    [InlineData("union")]
    [InlineData("tuple")]
    [InlineData("cast")]
    [InlineData("type test that binds")]
    [InlineData("negated type test")]
    [InlineData("type test beside a pattern")]
    [InlineData("type test with members")]
    [InlineData("type test in a switch")]
    [InlineData("group")]
    public void AnInheritedBodyUsingThisAsAnAbstract_IsRefusedAtTheCallAndCopiedWithoutTheBody(string use)
    {
        var inherited = Inherit("M", Using(use));

        AssertRefused(Call(inherited), refused: true);
        AssertRefused(HandBuiltModel.Block(), refused: false);
        Assert.Contains("throw new System.Diagnostics.UnreachableException();", Emitted(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("base")]
    [InlineData("union with the base")]
    [InlineData("type test")]
    [InlineData("static group")]
    public void AnInheritedBodyThatTakesACopyOfTheBase_StaysCallable(string use)
    {
        var inherited = Inherit("M", Using(use));

        AssertRefused(Call(inherited), refused: false);
        Assert.DoesNotContain("UnreachableException", Emitted(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheBaseItselfAndAStructDerivingFromIt_KeepTheMember()
    {
        var inherited = Inherit("M", Using("stored"));
        leaf.Modifiers = DeclarationFragments.Public;

        AssertRefused(Call(inherited), refused: false);
        Assert.DoesNotContain("UnreachableException", Emitted(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnInheritedBodyCallingSuchAMember_IsRefusedToo()
    {
        var node = HandBuiltModel.Node();
        var inner = Inherit("Inner", Using("stored"));
        var outer = Inherit("Outer", HandBuiltModel.Block(LifetimeFragments.Run(
            new InvocationExpression(node, new MethodReferenceExpression(node, inner), [], Integer, inner, []))));

        AssertRefused(Call(outer), refused: true);
    }

    [Theory]
    [InlineData("nothing")]
    [InlineData("a member")]
    [InlineData("a mapping")]
    public void AnInheritedBodyCallingADefaultThatBoxes_IsRefusedWhateverTheRefStructAnswersTheDefaultWith(string answer)
    {
        var outer = Inherit("Outer", Calling(Member(contract, "D", HoldingThis())));
        Answer(leaf, "D", answer);

        AssertRefused(HandBuiltModel.Block(Call(outer), Call(outer, root)), refused: true);
    }

    [Theory]
    [InlineData("nothing")]
    [InlineData("a member")]
    [InlineData("a mapping")]
    public void AnInheritedBodyCallingADefaultThatKeepsThisToItself_StaysCallableWhateverTheRefStructAnswersTheDefaultWith(string answer)
    {
        var outer = Inherit("Outer", Calling(Member(contract, "D", HandBuiltModel.Block())));
        Answer(leaf, "D", answer);

        AssertRefused(Call(outer), refused: false);
        Assert.DoesNotContain("UnreachableException", Emitted(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Outer", "a member", true)]
    [InlineData("Again", "a member", false)]
    [InlineData("Outer", "a mapping", true)]
    [InlineData("Again", "a mapping", true)]
    public void AnInheritedBody_RunsWhatTheNameMeansToTheStructThatWroteIt(string called, string answer, bool refused)
    {
        var boxing = Member(contract, "D", HoldingThis());
        var middle = Structure("Middle", isRef: false);
        middle.BaseType = root;
        leaf.BaseType = middle;
        Answer(middle, "D", answer);
        Method[] inherited = [Inherit("Outer", Calling(boxing)), Member(middle, "Again", Calling(boxing))];

        AssertRefused(Call(inherited.Single(method => method.Name == called)), refused);
    }

    [Fact]
    public void AnInheritedAccessorCallingADefaultThatBoxes_IsRefusedWhereTheRefStructAnswersTheDefault()
    {
        var property = new Property("P", Integer, DeclarationFragments.Public)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { Body = Calling(Member(contract, "D", HoldingThis())) },
        };
        root.PropertiesList.Add(property);
        Answer(leaf, "D", "a member");
        var node = HandBuiltModel.Node(37);

        AssertRefused(LifetimeFragments.Run(new MemberAccessExpression(node, HandBuiltModel.Literal(leaf), "P", Integer, member: new PropertyResult(property, root, []))), refused: true);
    }

    [Fact]
    public void ADefaultCallingASlotSuchAMemberFills_IsRefused()
    {
        var node = HandBuiltModel.Node();
        var slot = DeclarationFragments.Method(contract, "M", Integer);
        var called = Member(contract, "D", HandBuiltModel.Block(LifetimeFragments.Run(
            new InvocationExpression(node, new MethodReferenceExpression(node, slot), [], Integer, slot, []))));
        _ = Inherit("M", Using("stored"));

        AssertRefused(Call(called), refused: true);
    }

    [Theory]
    [InlineData("read", true, false, true)]
    [InlineData("read", false, true, false)]
    [InlineData("write", true, false, false)]
    [InlineData("write", false, true, true)]
    [InlineData("initializer", false, true, true)]
    [InlineData("initializer", true, false, false)]
    [InlineData("subpattern", true, false, true)]
    [InlineData("subpattern", false, true, false)]
    public void AUseOfAnInheritedProperty_IsRefusedWhereItRunsTheAccessorThatBoxes(string use, bool getterBoxes, bool setterBoxes, bool refused)
    {
        var property = new Property("P", Integer, DeclarationFragments.Public)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { Body = getterBoxes ? Using("stored") : HandBuiltModel.Block() },
            Setter = new PropertyAccessor { Body = setterBoxes ? Using("stored") : HandBuiltModel.Block() },
        };
        root.PropertiesList.Add(property);
        var node = HandBuiltModel.Node(37);
        var member = new PropertyResult(property, root, []);
        var access = new MemberAccessExpression(node, HandBuiltModel.Literal(leaf), "P", Integer, member: member);
        var value = HandBuiltModel.Literal(Integer, 1);

        AssertRefused(LifetimeFragments.Run(use switch
        {
            "read" => access,
            "write" => new AssignmentExpression(node, access, value, Integer),
            "initializer" => new NewExpression(HandBuiltModel.Node(), leaf, [], null, [new ObjectInitializerAssignment(node, "P", value, Integer, member: member)], null),
            _ => new IsPatternExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(leaf), new PropertyPattern(HandBuiltModel.Node(), leaf,
                [new PropertySubpattern(node, "P", new CatchAllPattern(HandBuiltModel.Node(), Integer, null), Integer, member)]), fragment.Built.Type("Boolean")),
        }), refused);
    }

    [Theory]
    [InlineData("property", "this", true)]
    [InlineData("property", "this in a tuple", true)]
    [InlineData("property", "this from every arm", true)]
    [InlineData("property", "another", false)]
    [InlineData("property", "another in a tuple", false)]
    [InlineData("property", "this or another", false)]
    [InlineData("property", "a member of this", false)]
    [InlineData("list", "this", true)]
    [InlineData("list", "this in a tuple", true)]
    [InlineData("list", "this from every arm", true)]
    [InlineData("list", "another", false)]
    [InlineData("list", "another in a tuple", false)]
    [InlineData("list", "this or another", false)]
    [InlineData("list", "a member of this", false)]
    public void AnInheritedBodyMatchingAPatternThatBoxes_IsRefusedWhereItMatchesThis(string kind, string matched, bool refused)
    {
        var pattern = Reading(kind, Boxing(root, "P"), root);

        foreach(var isSwitch in new[] { false, true })
        {
            foreach(var tested in new Pattern[] { pattern, new NegatedPattern(HandBuiltModel.Node(), root, pattern) })
            {
                var inherited = Inherit($"M{root.MethodsList.Count}", Matching(matched, tested, isSwitch));

                AssertRefused(Call(inherited), refused);
                Assert.Equal(refused, RefStructMembers.Boxed(leaf, inherited) is not null);
            }
        }
    }

    [Theory]
    [InlineData("property")]
    [InlineData("list")]
    public void ADefaultMatchingThisOnASlotSuchAMemberFills_IsRefused(string kind)
    {
        var slot = new Property("P", Integer, DeclarationFragments.Public) { DeclaringType = contract, Getter = new PropertyAccessor() };
        contract.PropertiesList.Add(slot);
        _ = Boxing(root, "P");
        var node = HandBuiltModel.Node();
        var called = Member(contract, "D", HandBuiltModel.Block(LifetimeFragments.Run(
            new IsPatternExpression(node, new ThisExpression(node, contract), Reading(kind, slot, contract), fragment.Built.Type("Boolean")))));

        AssertRefused(Call(called), refused: true);
    }

    [Theory]
    [InlineData("var", true, true)]
    [InlineData("members", true, true)]
    [InlineData("conjunction", true, true)]
    [InlineData("nothing", true, false)]
    [InlineData("var", false, false)]
    public void AnInheritedBodyBindingThisByAPattern_HoldsACopyOfTheBaseInARefStruct(string binding, bool isRef, bool copied)
    {
        var node = HandBuiltModel.Node();
        var bound = new LocalVariable("r", root);
        var property = Boxing(root, "P");
        leaf.Modifiers = leaf.Modifiers with { IsRef = isRef };

        foreach(var scrutinee in new Expression[] { This, Chosen(This, This) })
        {
            Expression[] tests =
            [
                new IsPatternExpression(node, scrutinee, Binding(binding, bound), fragment.Built.Type("Boolean")),
                new SwitchExpression(node, scrutinee, [new SwitchArm(node, Binding(binding, bound), null, HandBuiltModel.Literal(Integer, 1))], Integer),
                new SwitchExpression(node, scrutinee, [new SwitchArm(node, Binding(binding, bound), null, TakingNothing())], Integer),
            ];
            foreach(var test in tests)
            {
                var inherited = Inherit($"M{root.MethodsList.Count}", HandBuiltModel.Block(LifetimeFragments.Run(test), LifetimeFragments.Run(Read(property, new LocalReferenceExpression(node, bound)))));
                var emitted = Emitted();
                root.MethodsList.Clear();

                AssertRefused(Call(inherited), refused: false);
                Assert.Equal(copied, emitted.Contains("((Root)this)", StringComparison.Ordinal));
            }
        }
    }

    [Theory]
    [InlineData("slot", false)]
    [InlineData("slot of a second name", false)]
    [InlineData("filled slot", true)]
    [InlineData("filled slot of a second name", true)]
    [InlineData("matched filled slot", true)]
    [InlineData("stored", true)]
    [InlineData("assigned", true)]
    [InlineData("group", true)]
    [InlineData("lambda", true)]
    [InlineData("default", true)]
    public void ADefaultBindingThisByAPattern_IsRefusedWhereTheNameIsUsedAsThisCannotBe(string use, bool refused)
    {
        var node = HandBuiltModel.Node();
        var boolean = fragment.Built.Type("Boolean");
        var (bound, second) = (new LocalVariable("r", contract), new LocalVariable("s", contract));
        var (plain, filled) = (Slot("Q"), Slot("P"));
        root.PropertiesList.Add(new Property("Q", Integer, DeclarationFragments.Public) { DeclaringType = root, Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } });
        _ = Boxing(root, "P");
        var boxing = Member(contract, "B", HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("s", contract), new ThisExpression(node, contract))));
        Expression name = new LocalReferenceExpression(node, use.EndsWith("second name", StringComparison.Ordinal) ? second : bound);

        Statement used = use switch
        {
            "slot" or "slot of a second name" => LifetimeFragments.Run(Read(plain, name)),
            "filled slot" or "filled slot of a second name" => LifetimeFragments.Run(Read(filled, name)),
            "matched filled slot" => LifetimeFragments.Run(new IsPatternExpression(node, name, Reading("property", filled, contract), boolean)),
            "stored" => new LocalDeclarationStatement(new LocalVariable("t", contract), name),
            "assigned" => LifetimeFragments.Run(new AssignmentExpression(node, name, HandBuiltModel.Literal(contract), contract)),
            "group" => LifetimeFragments.Run(new FunctionReferenceExpression(node, name, DeclarationFragments.Method(contract, "G", Integer), new FunctionType([], Integer))),
            "lambda" => LifetimeFragments.Run(new LambdaExpression(node, [], Read(plain, name), null, false, new FunctionType([], Integer))),
            _ => LifetimeFragments.Run(new InvocationExpression(node, new MemberAccessExpression(node, name, "B", Integer), [], Integer, boxing, [])),
        };
        var called = Member(contract, "D", HandBuiltModel.Block(
            LifetimeFragments.Run(new IsPatternExpression(node, new ThisExpression(node, contract), Binding("var", bound), boolean)),
            LifetimeFragments.Run(new IsPatternExpression(node, new LocalReferenceExpression(node, bound), Binding("var", second), boolean)),
            used));

        AssertRefused(Call(called), refused);
    }

    [Theory]
    [InlineData("lambda", "Q", false)]
    [InlineData("lambda", "P", true)]
    [InlineData("local function", "Q", false)]
    [InlineData("local function", "P", true)]
    [InlineData("selection", "Q", false)]
    [InlineData("selection", "P", true)]
    [InlineData("name of a selection", "Q", false)]
    [InlineData("name of a selection", "P", true)]
    [InlineData("selection in a lambda", "Q", false)]
    [InlineData("selection captured by a lambda", "Q", true)]
    [InlineData("stored selection", "Q", true)]
    [InlineData("selection with this", "Q", true)]
    public void ADefaultBindingThisInAFunctionOrChoosingBoundNames_IsRefusedOnlyWhereThisCannotBeUsed(string shape, string slot, bool refused)
    {
        var node = HandBuiltModel.Node();
        var boolean = fragment.Built.Type("Boolean");
        var self = new ThisExpression(node, contract);
        var (bound, second) = (new LocalVariable("r", contract), new LocalVariable("s", contract));
        var (name, other) = (new LocalReferenceExpression(node, bound), new LocalReferenceExpression(node, second));
        var read = new[] { "Q", "P" }.ToDictionary(each => each, Slot)[slot];
        root.PropertiesList.Add(new Property("Q", Integer, DeclarationFragments.Public) { DeclaringType = root, Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } });
        _ = Boxing(root, "P");

        var binding = LifetimeFragments.Run(new IsPatternExpression(node, self, Binding("var", bound), boolean));
        var chosen = new SwitchExpression(node, self, [new SwitchArm(node, Binding("var", bound), null, name)], contract);
        Statement[] body = shape switch
        {
            "lambda" => [lambda(new SwitchExpression(node, self, [new SwitchArm(node, Binding("var", bound), null, Read(read, name))], Integer))],
            "local function" => [new LocalFunctionStatement(new Method("f", Integer, [], DeclarationFragments.Public) { Body = HandBuiltModel.Block(binding, LifetimeFragments.Run(Read(read, name))) }, [])],
            "selection" => [LifetimeFragments.Run(Read(read, chosen))],
            "name of a selection" => [LifetimeFragments.Run(new IsPatternExpression(node, chosen, Binding("var", second), boolean)), LifetimeFragments.Run(Read(read, other))],
            "selection in a lambda" => [lambda(Read(read, chosen))],
            "selection captured by a lambda" => [binding, lambda(Read(read, Chosen(name, name)))],
            "stored selection" => [new LocalDeclarationStatement(new LocalVariable("t", contract), chosen)],
            _ => [binding, LifetimeFragments.Run(Read(read, Chosen(name, self)))],
        };

        AssertRefused(Call(Member(contract, "D", HandBuiltModel.Block(body))), refused);

        Statement lambda(Expression result)
        {
            return LifetimeFragments.Run(new LambdaExpression(node, [], result, null, false, new FunctionType([], Integer)));
        }
    }

    [Theory]
    [InlineData("Drop", true)]
    [InlineData("Clone", true)]
    [InlineData("Other", false)]
    public void AMemberThatRunsWithoutACall_IsRefusedAtTheDeclaration(string name, bool refused)
    {
        _ = Inherit(name, Using("stored"));

        AssertRefused(HandBuiltModel.Block(), refused, at: 11);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConstructorChainingToABaseConstructorThatBoxes_IsRefused(bool boxes)
    {
        var chained = new Constructor("Root", fragment.Built.Type("Void"), [], DeclarationFragments.Public) { DeclaringType = root, Body = boxes ? Using("stored") : HandBuiltModel.Block() };
        root.ConstructorsList.Add(chained);
        leaf.ConstructorsList.Add(new Constructor("Leaf", fragment.Built.Type("Void"), [], DeclarationFragments.Public)
        {
            DeclaringType = leaf,
            DeclarationNode = HandBuiltModel.Node(37),
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = chained,
            Body = HandBuiltModel.Block(),
        });

        AssertRefused(HandBuiltModel.Block(), boxes);
    }

    private Block Using(string use)
    {
        var node = HandBuiltModel.Node();
        var tested = new TypeTestPattern(node, contract, use == "type test that binds" ? new LocalVariable("t", contract) : null);
        Pattern compound = use switch
        {
            "negated type test" => new NegatedPattern(node, root, tested),
            "type test beside a pattern" => new ConjunctionPattern(node, contract, [tested, new CatchAllPattern(node, contract, null)]),
            "type test with members" => new PropertyPattern(node, contract, [], typeTest: tested),
            _ => tested,
        };
        var called = new Method("Held", Integer, [], DeclarationFragments.Public with { IsStatic = use == "static group" }) { DeclaringType = root };

        return use switch
        {
            "stored" => Stored(contract),
            "optional" => Stored(new UnionType([contract, fragment.Built.Type("Void")])),
            "union" => Stored(new UnionType([contract, Integer])),
            "union with the base" => Stored(new UnionType([root, contract])),
            "unknown" => Stored(UnknownType.Instance),
            "base" => Stored(root),
            "tuple" => HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("s", new TupleType([contract, Integer])),
                new TupleLiteralExpression(node, [This, HandBuiltModel.Literal(Integer, 1)], [null, null], new TupleType([root, Integer])))),
            "cast" => HandBuiltModel.Block(LifetimeFragments.Run(new CastExpression(node, This, contract, [], contract))),
            "group" or "static group" => HandBuiltModel.Block(LifetimeFragments.Run(new FunctionReferenceExpression(node, null, called, new FunctionType([], Integer)))),
            "type test in a switch" => HandBuiltModel.Block(LifetimeFragments.Run(new SwitchExpression(node, This,
                [new SwitchArm(node, new TypeTestPattern(node, contract, null), null, HandBuiltModel.Literal(Integer, 1))], Integer))),
            _ => HandBuiltModel.Block(LifetimeFragments.Run(new IsPatternExpression(node, This, compound, fragment.Built.Type("Boolean")))),
        };
    }

    private Property Boxing(MemberType owner, string name)
    {
        var property = new Property(name, Integer, DeclarationFragments.Public) { DeclaringType = owner, Getter = new PropertyAccessor { Body = Using("stored") } };
        owner.PropertiesList.Add(property);
        return property;
    }

    private InvocationExpression TakingNothing()
    {
        var node = HandBuiltModel.Node();
        var nothing = fragment.Built.Type("Void");
        var given = new Method("Nothing", nothing, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = root };
        var taking = new Method("Take", Integer, [new Parameter("u", nothing)], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = root };
        return new InvocationExpression(node, new MethodReferenceExpression(node, taking),
            [new InvocationExpression(node, new MethodReferenceExpression(node, given), [], nothing, given, [])], Integer, taking, [nothing]);
    }

    private Property Slot(string name)
    {
        var slot = new Property(name, Integer, DeclarationFragments.Public) { DeclaringType = contract, Getter = new PropertyAccessor() };
        contract.PropertiesList.Add(slot);
        return slot;
    }

    private static MemberAccessExpression Read(Property property, Expression receiver)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, property.Type, member: new PropertyResult(property, property.DeclaringType!, []));
    }

    private static Pattern Binding(string kind, LocalVariable bound)
    {
        var node = HandBuiltModel.Node();
        return kind switch
        {
            "members" => new PropertyPattern(node, bound.Type, [], bound),
            "conjunction" => new ConjunctionPattern(node, bound.Type, [new PropertyPattern(node, bound.Type, []), new CatchAllPattern(node, bound.Type, bound)]),
            _ => new CatchAllPattern(node, bound.Type, kind == "nothing" ? null : bound),
        };
    }

    private Pattern Reading(string kind, Property property, MemberType type)
    {
        var node = HandBuiltModel.Node();
        var member = new PropertyResult(property, type, []);
        return kind == "list" ? new ListPattern(node, [], type) { CountMember = member }
            : new PropertyPattern(node, type, [new PropertySubpattern(node, property.Name, new CatchAllPattern(node, Integer, null), Integer, member)]);
    }

    private Block Matching(string matched, Pattern pattern, bool isSwitch)
    {
        var node = HandBuiltModel.Node();
        var another = HandBuiltModel.Literal(root);
        Expression one = matched.StartsWith("this", StringComparison.Ordinal) ? This : another;
        var pair = new TupleType([root, Integer]);
        var inner = new Property("Inner", root, DeclarationFragments.Public) { DeclaringType = root, Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } };
        var (value, tested) = matched switch
        {
            "this in a tuple" or "another in a tuple" => (new TupleLiteralExpression(node, [one, HandBuiltModel.Literal(Integer, 1)], [null, null], pair),
                new TuplePattern(node, [pattern, new CatchAllPattern(node, Integer, null)], pair, null, null)),
            "this from every arm" => (Chosen(This, This), pattern),
            "this or another" => (Chosen(This, another), pattern),
            "a member of this" => (This, new PropertyPattern(node, root, [new PropertySubpattern(node, "Inner", pattern, root, new PropertyResult(inner, root, []))])),
            _ => (one, pattern),
        };

        return HandBuiltModel.Block(LifetimeFragments.Run(isSwitch
            ? new SwitchExpression(node, value, [new SwitchArm(node, tested, null, HandBuiltModel.Literal(Integer, 1))], Integer)
            : new IsPatternExpression(node, value, tested, fragment.Built.Type("Boolean"))));
    }

    private SwitchExpression Chosen(params Expression[] results)
    {
        var node = HandBuiltModel.Node();
        return new SwitchExpression(node, HandBuiltModel.Literal(Integer, 1),
            [.. results.Select(result => new SwitchArm(node, new CatchAllPattern(node, Integer, null), null, result))], root);
    }

    private Block Stored(IMistType type)
    {
        return HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("s", type), This));
    }

    private Method Inherit(string name, Block body)
    {
        return Member(root, name, body);
    }

    private Method Member(MemberType owner, string name, Block body)
    {
        var method = new Method(name, Integer, [], DeclarationFragments.Public)
        {
            DeclarationNode = HandBuiltModel.Node(25),
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
            Body = body,
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private StructType Structure(string name, bool isRef)
    {
        var type = new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsRef = isRef },
        };
        fragment.Types.Add(type);
        return type;
    }

    private Statement Call(Method method, StructType? on = null)
    {
        var node = HandBuiltModel.Node(on is null ? 37 : 61);
        return LifetimeFragments.Run(new InvocationExpression(node, new MemberAccessExpression(node, HandBuiltModel.Literal(on ?? leaf), method.Name, Integer), [], Integer, method, []));
    }

    private Block Calling(Method called)
    {
        var node = HandBuiltModel.Node();
        return HandBuiltModel.Block(LifetimeFragments.Run(new InvocationExpression(node, new MethodReferenceExpression(node, called), [], Integer, called, [])));
    }

    private Block HoldingThis()
    {
        return HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("s", contract), new ThisExpression(HandBuiltModel.Node(), contract)));
    }

    private void Answer(StructType type, string slot, string with)
    {
        if(with == "nothing")
        {
            return;
        }

        var own = DeclarationFragments.Method(type, with == "a member" ? slot : "Own", Integer);
        if(with == "a mapping")
        {
            type.ConformancesList.Add(new ConformanceDeclaration(type, contract, "Probe",
                [new MethodMapping(own, contract.MethodsList.Find(method => method.Name == slot)!, contract)], [], HandBuiltModel.Node()));
        }
    }

    private string Emitted()
    {
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(leaf, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());
        return writer.ToString();
    }

    private void AssertRefused(object body, bool refused, int at = 38)
    {
        var diagnostics = fragment.Built.Analyze(new RefStructPositionAnalyzer(), body, fragment.Types);

        Assert.Equal(refused ? [("MIST0250", at)] : [], diagnostics.Select(diagnostic => (diagnostic.Number.Value, diagnostic.Position().Start.Column)));
        Assert.All(diagnostics, diagnostic => Assert.Contains("'Leaf' cannot be converted to ", diagnostic.Message, StringComparison.Ordinal));
    }
}