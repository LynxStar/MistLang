using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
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

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class EnumVariantPatternEmissionTests
{
    private readonly HandBuiltModel built = new();
    private readonly EnumType direction;

    public EnumVariantPatternEmissionTests()
    {
        direction = new EnumType("Direction", "Probe", null, null, null) { UnderlyingType = built.Type("Int32"), Assembly = new MistAssembly("Probe", MistAssemblyKind.Self) };
        direction.MembersList.Add(new EnumMember("North", true, HandBuiltModel.Literal(built.Type("Int32"), 0L)));
        direction.MembersList.Add(new EnumMember("South", true, HandBuiltModel.Literal(built.Type("Int32"), 1L)));
    }

    [Fact]
    public void AVariantTestedUnderAnEquality_StaysOneParenthesizedComparison()
    {
        var flag = Reference("flag", built.Type("Boolean"));
        var tested = Is(Reference("d", direction), Variant("North"));

        Assert.Equal("(d == Probe.Direction.North)", Emit(tested));
        Assert.Equal(
            "flag == (d == Probe.Direction.North)",
            Emit(new BinaryExpression(HandBuiltModel.Node(), flag, BinaryOperatorKind.Equal, tested, built.Type("Boolean"))));
    }

    [Fact]
    public void AVariantArm_BindsTheScrutineeAndComparesInAGuardAheadOfTheArmsOwn()
    {
        var boolean = built.Type("Boolean");
        var guard = new BinaryExpression(HandBuiltModel.Node(),
            Reference("a", boolean), BinaryOperatorKind.LogicalOr, Reference("b", boolean), boolean);
        var switched = new SwitchExpression(HandBuiltModel.Node(), Reference("d", direction),
        [
            new SwitchArm(HandBuiltModel.Node(), Variant("North"), guard, Number(1)),
            new SwitchArm(HandBuiltModel.Node(), Variant("South"), null, Number(2)),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), direction, null), null, Number(0)),
        ], built.Type("Int32"));

        Assert.Equal(
            "d switch { var __e1 when __e1 == Probe.Direction.North && (a || b) => 1, "
            + "var __e2 when __e2 == Probe.Direction.South => 2, var _ => 0 }",
            Emit(switched));
    }

    [Fact]
    public void AVariantOnlyTheStructItselfCompares_IsAskedOfAPresentValue()
    {
        var optional = new UnionType([built.NewtypeComparedWith(direction), built.Type("Void")]);
        var switched = new SwitchExpression(HandBuiltModel.Node(), Reference("q", optional),
        [
            new SwitchArm(HandBuiltModel.Node(), Variant("South", optional), null, Number(1)),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), optional, null), null, Number(0)),
        ], built.Type("Int32"));

        Assert.Equal("(q is { } __e1 && __e1 == Probe.Direction.North)", Emit(Is(Reference("q", optional), Variant("North", optional))));
        Assert.Equal("q switch { var __e1 when __e1 is { } __e2 && __e2 == Probe.Direction.South => 1, var _ => 0 }", Emit(switched));
    }

    [Fact]
    public void AVariantTheOptionalItselfCompares_StaysOneComparison()
    {
        var newtype = built.NewtypeComparedWith(direction);
        _ = HandBuiltModel.Conversion(newtype, newtype, direction);
        var optional = new UnionType([newtype, built.Type("Void")]);

        Assert.Equal("(q == Probe.Direction.North)", Emit(Is(Reference("q", optional), Variant("North", optional))));
    }

    [Theory]
    [InlineData("int", "Outer", "(x == ((int)((Probe.Direction)Probe.Outer.North)))")]
    [InlineData("int?", "Outer", "(x == ((int)((Probe.Direction)Probe.Outer.North)))")]
    [InlineData("long", "Outer", "(x == ((long)((Probe.Direction)Probe.Outer.North)))")]
    [InlineData("Direction?", "Outermost", "(x == ((Probe.Direction)((Probe.Outer)Probe.Outermost.North)))")]
    [InlineData("Outermost", "Direction", "(((Probe.Direction)((Probe.Outer)(x))) == Probe.Direction.North)")]
    [InlineData("Outermost?", "Direction", "(x is { } __e1 && ((Probe.Direction)((Probe.Outer)__e1)) == Probe.Direction.North)")]
    [InlineData("Outer?", "Direction", "(x is { } __e1 && __e1 == Probe.Direction.North)")]
    [InlineData("int", "Direction", "(x == Probe.Direction.North)")]
    [InlineData("Outer", "Direction", "(x == Probe.Direction.North)")]
    [InlineData("Direction?", "Outer", "(x == Probe.Outer.North)")]
    public void AVariantSeveralOperatorsAwayIsComparedThroughEachStep(string input, string constant, string expected)
    {
        var outer = new EnumType("Outer", "Probe", null, null, null) { UnderlyingType = direction, Assembly = direction.Assembly };
        var outermost = new EnumType("Outermost", "Probe", null, null, null) { UnderlyingType = outer, Assembly = direction.Assembly };
        var declared = new Dictionary<string, IMistType>
        {
            ["int"] = built.Type("Int32"),
            ["long"] = built.Type("Int64"),
            ["Direction"] = direction,
            ["Outer"] = outer,
            ["Outermost"] = outermost,
        };
        var compared = declared[input.TrimEnd('?')];
        var held = input.EndsWith('?') ? new UnionType([compared, built.Type("Void")]) : compared;
        var named = (EnumType)declared[constant];
        var member = new EnumMember("North", true, HandBuiltModel.Literal(built.Type("Int32"), 0L));
        var access = new MemberAccessExpression(HandBuiltModel.Node(),
            new TypeReferenceExpression(HandBuiltModel.Node(), named), "North", named, member: new EnumMemberResult(member, named));

        Assert.Equal(expected, Emit(Is(Reference("x", held), new ComparisonPattern(HandBuiltModel.Node(), held, ComparisonKind.Equal, access))));
    }

    [Theory]
    [InlineData("Point", "Points", "(object.Equals(x, (Probe.Point)Probe.Points.North))")]
    [InlineData("Point?", "Points", "(object.Equals(x, (Probe.Point)Probe.Points.North))")]
    [InlineData("Point", "MorePoints", "(object.Equals(x, (Probe.Point)(Probe.Points)Probe.MorePoints.North))")]
    [InlineData("IHas", "Points", "(object.Equals(x, (Probe.Point)Probe.Points.North))")]
    [InlineData("Nearer", "Points", "(object.Equals(x, (Probe.Point)Probe.Points.North))")]
    [InlineData("Size", "Sizes", "(object.Equals(x, (Probe.Size)Probe.Sizes.North))")]
    [InlineData("Money", "Monies", "(x == Probe.Monies.North)")]
    [InlineData("IHas", "Monies", "(x is Probe.Money __e1 && __e1 == ((Probe.Money)Probe.Monies.North))")]
    [InlineData("Points", "Points", "(x == Probe.Points.North)")]
    [InlineData("unknown", "Points", "((object)x is Probe.Points __e1 && __e1 == Probe.Points.North)")]
    [InlineData("Money", "Wallets", "(x == ((Probe.Money)((Probe.Wallet)Probe.Wallets.North)))")]
    [InlineData("Money?", "Wallets", "(x == ((Probe.Money)((Probe.Wallet)Probe.Wallets.North)))")]
    [InlineData("Money", "MoreWallets", "(x == ((Probe.Money)((Probe.Wallet)(Probe.Wallets)Probe.MoreWallets.North)))")]
    [InlineData("Size", "Extents", "(object.Equals(x, (Probe.Size)(Probe.Extent)Probe.Extents.North))")]
    [InlineData("Size?", "Extents", "(object.Equals(x, (Probe.Size)(Probe.Extent)Probe.Extents.North))")]
    [InlineData("IHas", "Wallets", "(object.Equals(x, (Probe.Wallet)Probe.Wallets.North))")]
    [InlineData("Size", "Mixes", "(object.Equals(x, ((Union_Int32_Money_Size)Probe.Mixes.North).Payload))")]
    [InlineData("Size?", "Mixes", "(object.Equals(x, ((Union_Int32_Money_Size)Probe.Mixes.North).Payload))")]
    [InlineData("Money", "Mixes", "(x is var __e1 && (((Union_Int32_Money_Size)Probe.Mixes.North).Payload is Probe.Money __e2 ? __e1 is Probe.Money __e3 && __e3 == __e2 : object.Equals(__e1, ((Union_Int32_Money_Size)Probe.Mixes.North).Payload)))")]
    public void AVariantHoldingAnObjectIsComparedByValue(string input, string constant, string expected)
    {
        var contract = new AbstractType("IHas", "Probe", null, null, null) { Assembly = direction.Assembly };
        var (point, nearer, size, money) = (HandBuiltModel.Class("Point"), HandBuiltModel.Class("Nearer"), HandBuiltModel.Struct("Size"), HandBuiltModel.Class("Money"));
        point.BaseAbstractTypes.Add(contract);
        money.BaseAbstractTypes.Add(contract);
        nearer.BaseType = point;
        (point.Assembly, nearer.Assembly, size.Assembly, money.Assembly) = (direction.Assembly, direction.Assembly, direction.Assembly, direction.Assembly);
        money.OperatorsList.Add(new Operator(
            OperatorKind.EqualEqual, built.Type("Boolean"), [new Parameter("left", money), new Parameter("right", money)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = money,
        });
        var points = over("Points", point);
        var (wallet, extent) = (HandBuiltModel.Class("Wallet"), HandBuiltModel.Struct("Extent"));
        (wallet.CloneSourceType, extent.CloneSourceType, wallet.Assembly, extent.Assembly) = (money, size, direction.Assembly, direction.Assembly);
        wallet.CastOperatorsList.Add(new CastOperator(money, new Parameter("value", wallet), isImplicit: true, new MemberModifiers { IsStatic = true }) { CopiesClone = true });
        extent.CastOperatorsList.Add(new CastOperator(size, new Parameter("value", extent), isImplicit: true, new MemberModifiers { IsStatic = true }) { CopiesClone = true });
        wallet.BaseAbstractTypes.Add(contract);
        var wallets = over("Wallets", wallet);
        var declared = new IMistType[] { contract, point, nearer, size, money, points, over("MorePoints", points), over("Sizes", size), over("Monies", money),
            wallets, over("MoreWallets", wallets), over("Extents", extent), over("Mixes", new UnionType([size, money, built.Type("Int32")])) }
            .ToDictionary(type => type.Name);
        declared["unknown"] = UnknownType.Instance;
        var compared = declared[input.TrimEnd('?')];
        var held = input.EndsWith('?') ? new UnionType([compared, built.Type("Void")]) : compared;
        var named = (EnumType)declared[constant];
        var member = new EnumMember("North", true, Number(0));
        var access = new MemberAccessExpression(HandBuiltModel.Node(),
            new TypeReferenceExpression(HandBuiltModel.Node(), named), "North", named, member: new EnumMemberResult(member, named));

        Assert.Equal(expected, Emit(Is(Reference("x", held), new ComparisonPattern(HandBuiltModel.Node(), held, ComparisonKind.Equal, access))));

        EnumType over(string name, IMistType underlying)
        {
            return new EnumType(name, "Probe", null, null, null) { UnderlyingType = underlying, Assembly = direction.Assembly };
        }
    }

    [Theory]
    [InlineData("Money", "IHas", "(x == ((Probe.Money)Probe.Monies.North))")]
    [InlineData("Money", "IHas?", "(x == ((Probe.Money)Probe.Monies.North))")]
    [InlineData("Money", "Money | int", "(x == ((Probe.Money)Probe.Monies.North))")]
    [InlineData("Money", "IHas | int", "(x == Union_IHas_Int32.FromIHas(((Probe.Money)Probe.Monies.North)))")]
    [InlineData("Money", "unknown", "(x == ((Probe.Money)Probe.Monies.North))")]
    [InlineData("Money", "Money", "(x == Probe.Monies.North)")]
    [InlineData("Money", "Money?", "(x == Probe.Monies.North)")]
    [InlineData("Money", "Monies", "(x == Probe.Monies.North)")]
    [InlineData("Money", "Monies | int", "(x == Probe.Monies.North)")]
    [InlineData("Money?", "IHas", "(x is Probe.Money __e1 && __e1 == ((Probe.Money)Probe.Monies.North))")]
    [InlineData("Money?", "Money", "(x == Probe.Monies.North)")]
    [InlineData("Dearer", "IHas", "(x == ((Probe.Money)Probe.Monies.North))")]
    [InlineData("IHas", "IHas | int", "(x is Probe.Money __e1 && __e1 == Union_IHas_Int32.FromIHas(((Probe.Money)Probe.Monies.North)))")]
    [InlineData("IHas", "Monies", "(x is Probe.Money __e1 && __e1 == Probe.Monies.North)")]
    [InlineData("Size", "IHas", "(x == ((Probe.Size)Probe.Sizes.North))")]
    [InlineData("Size?", "IHas", "(x is Probe.Size __e1 && __e1 == ((Probe.Size)Probe.Sizes.North))")]
    [InlineData("Size?", "Size?", "(x is Probe.Size __e1 && __e1 == ((Probe.Size)Probe.Sizes.North))")]
    [InlineData("Size?", "Size", "(x == Probe.Sizes.North)")]
    public void AVariantIsComparedAsTheOperandTheDeclaredEqualityTakes(string input, string parameter, string expected)
    {
        Assert.Equal(expected, Compared(input, input.StartsWith("Size", StringComparison.Ordinal) ? "Sizes" : "Monies", parameter));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Wallet", "Wallets", "IHas", "(x == ((Probe.Wallet)Probe.Wallets.North))")]
    [InlineData("Wallet", "Monies", "IHas", "(x == ((Probe.Money)Probe.Monies.North))")]
    [InlineData("Wallet?", "Wallets", "IHas", "(x is Probe.Wallet __e1 && __e1 == ((Probe.Wallet)Probe.Wallets.North))")]
    [InlineData("Wallet?", "Monies", "unknown", "(x is Probe.Wallet __e1 && __e1 == ((Probe.Money)Probe.Monies.North))")]
    [InlineData("Wallet", "Wallets", "Wallet", "(x == Probe.Wallets.North)")]
    [InlineData("Wallet", "MoreMonies", "unknown", "(x == ((Probe.Money)(Probe.Monies)Probe.MoreMonies.North))")]
    [InlineData("Wallet", "Mixes", "unknown", "(x is var __e1 && (((Union_Int32_Money)Probe.Mixes.North).Payload is Probe.Money __e2 ? __e1 is Probe.Wallet __e3 && __e3 == __e2 : object.Equals(__e1, ((Union_Int32_Money)Probe.Mixes.North).Payload)))")]
    [InlineData("Purse", "Purses", "IHas", "(x == ((Probe.Purse)Probe.Purses.North))")]
    [InlineData("Purse", "Wallets", "IHas", "(x == ((Probe.Wallet)Probe.Wallets.North))")]
    [InlineData("Purse", "Monies", "IHas", "(x == ((Probe.Money)Probe.Monies.North))")]
    [InlineData("Extent", "Extents", "IHas", "(x == ((Probe.Extent)Probe.Extents.North))")]
    [InlineData("Extent", "Sizes", "IHas", "(x == ((Probe.Size)Probe.Sizes.North))")]
    [InlineData("Extent?", "Extents", "IHas", "(x is Probe.Extent __e1 && __e1 == ((Probe.Extent)Probe.Extents.North))")]
    [InlineData("Extent?", "Sizes", "IHas", "(x is Probe.Extent __e1 && __e1 == ((Probe.Size)Probe.Sizes.North))")]
    [InlineData("Extent?", "Extents", "Extent", "(x == Probe.Extents.North)")]
    [InlineData("Money", "Mixes", "Money | int", "(x == Probe.Mixes.North)")]
    [InlineData("Money", "Mixes", "Money | int | string", "(x == ((Union_Int32_Money)Probe.Mixes.North))")]
    public void ANewtypeOrAUnionIsComparedAsTheOperandTheDeclaredEqualityTakes(string input, string constant, string parameter, string expected)
    {
        Assert.Equal(expected, Compared(input, constant, parameter));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Money", "Mixes", "Money")]
    [InlineData("Money", "Mixes", "unknown")]
    [InlineData("Money?", "Mixes", "unknown")]
    [InlineData("Wallet", "Mixes", "unknown")]
    [InlineData("Money", "Monies", "IHas")]
    [InlineData("Money?", "Monies", "IHas")]
    [InlineData("Wallet?", "Wallets", "unknown")]
    public void AValueThatDeclaresAVariableIsWrittenOnce(string input, string constant, string parameter)
    {
        var emitted = Compared(input, constant, parameter, type => new InvocationExpression(HandBuiltModel.Node(), Reference("pick", type),
            [Is(Reference("o", UnknownType.Instance), new TypeTestPattern(HandBuiltModel.Node(), built.Type("String"), new LocalVariable("named", built.Type("String"))))],
            type, null, null));

        Assert.Equal(2, emitted.Split(" named)").Length);
    }

    private string Compared(string input, string constant, string parameter, Func<IMistType, Expression>? value = null)
    {
        var contract = new AbstractType("IHas", "Probe", null, null, null) { Assembly = direction.Assembly };
        var (money, dearer, size) = (HandBuiltModel.Class("Money"), HandBuiltModel.Class("Dearer"), HandBuiltModel.Struct("Size"));
        dearer.BaseType = money;
        (money.Assembly, dearer.Assembly, size.Assembly) = (direction.Assembly, direction.Assembly, direction.Assembly);
        var (wallet, purse, extent) = (HandBuiltModel.Class("Wallet"), HandBuiltModel.Class("Purse"), HandBuiltModel.Struct("Extent"));
        foreach(var (newtype, source) in new (ConcreteType, ConcreteType)[] { (wallet, money), (purse, wallet), (extent, size) })
        {
            (newtype.CloneSourceType, newtype.Assembly) = (source, direction.Assembly);
            newtype.CastOperatorsList.Add(new CastOperator(source, new Parameter("value", newtype), isImplicit: true, new MemberModifiers { IsStatic = true }) { CopiesClone = true });
        }

        var monies = over("Monies", money);
        var declared = new IMistType[] { contract, money, dearer, size, wallet, purse, extent, monies, over("MoreMonies", monies), over("Sizes", size), over("Wallets", wallet),
            over("Purses", purse), over("Extents", extent), over("Mixes", new UnionType([money, built.Type("Int32")])) }.ToDictionary(type => type.Name);
        (declared["int"], declared["string"], declared["unknown"]) = (built.Type("Int32"), built.Type("String"), UnknownType.Instance);
        foreach(var type in new ConcreteType[] { money, size, wallet, purse, extent })
        {
            type.BaseAbstractTypes.Add(contract);
            type.OperatorsList.Add(new Operator(
                OperatorKind.EqualEqual, built.Type("Boolean"), [new Parameter("left", type), new Parameter("right", named(parameter))], new MemberModifiers { IsStatic = true })
            {
                DeclaringType = type,
            });
        }

        var enumType = (EnumType)declared[constant];
        var access = new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), enumType), "North", enumType,
            member: new EnumMemberResult(new EnumMember("North", true, Number(0)), enumType));

        return Emit(Is(value?.Invoke(named(input)) ?? Reference("x", named(input)), new ComparisonPattern(HandBuiltModel.Node(), named(input), ComparisonKind.Equal, access)));

        IMistType named(string spelled)
        {
            var parts = spelled.TrimEnd('?').Split(" | ").Select(name => declared[name]).Concat(spelled.EndsWith('?') ? [built.Type("Void")] : []).ToArray();
            return parts is [var only] ? only : new UnionType([.. parts]);
        }

        EnumType over(string name, IMistType underlying)
        {
            return new EnumType(name, "Probe", null, null, null) { UnderlyingType = underlying, Assembly = direction.Assembly };
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AVariantOverAnOpenParameter_IsAskedOfTheValueItHolds(bool optional)
    {
        var open = new TypeParameter("T", 0, new Scope(null), null);
        IMistType held = optional ? new UnionType([open, built.Type("Void")]) : open;
        var switched = new SwitchExpression(HandBuiltModel.Node(), Reference("v", held),
        [
            new SwitchArm(HandBuiltModel.Node(), Variant("South", held), null, Number(1)),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), held, null), null, Number(0)),
        ], built.Type("Int32"));

        Assert.Equal("((object)v is Probe.Direction __e1 && __e1 == Probe.Direction.North)", Emit(Is(Reference("v", held), Variant("North", held))));
        Assert.Equal("v switch { var __e1 when (object)__e1 is Probe.Direction __e2 && __e2 == Probe.Direction.South => 1, var _ => 0 }", Emit(switched));
    }

    [Theory]
    [InlineData("Direction", "(v == Probe.Direction.North)")]
    [InlineData("Int32", "((object)v is Probe.Direction __e1 && __e1 == Probe.Direction.North)")]
    public void AVariantOverAParameter_IsComparedInACopyOnlyWithAValueOfItsEnum(string closing, string expected)
    {
        var open = new TypeParameter("T", 0, new Scope(null), null);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [closing == "Int32" ? built.Type(closing) : direction]));

        Assert.Equal(expected, Emit(Is(Reference("v", open), Variant("North", open))));
    }

    [Fact]
    public void AVariantOfAnEnumNestedInAClosedGeneric_IsComparedThroughThatClosing()
    {
        var held = NestedInABoxOf("Int64");

        Assert.Equal("(d == Probe.Box<long>.Direction.North)", Emit(Is(Reference("d", held), NestedNorth(held, held))));
        Assert.Equal("(d is var __e1 && (__e1.Value > 5))",
            Emit(Is(Reference("d", held), new ComparisonPattern(HandBuiltModel.Node(), held, ComparisonKind.GreaterThan, Number(5)))));
    }

    [Theory]
    [InlineData("the same closing", "(v == Probe.Box<long>.Direction.North)")]
    [InlineData("another closing", "((object)v is Probe.Box<long>.Direction __e1 && __e1 == Probe.Box<long>.Direction.North)")]
    [InlineData("a number", "((object)v is Probe.Box<long>.Direction __e1 && __e1 == Probe.Box<long>.Direction.North)")]
    public void ANestedVariantOverAParameter_IsComparedInACopyOnlyWithAValueOfItsClosing(string filled, string expected)
    {
        var named = NestedInABoxOf("Int64");
        IMistType closing = filled switch
        {
            "the same closing" => named,
            "another closing" => built.Interner.GetOrCreateConstructedType((EnumType)named.Definition, [],
                built.Interner.GetOrCreateConstructedType((ClassType)named.Enclosing!.Definition, [built.Type("Int32")])),
            _ => built.Type("Int32"),
        };
        var open = new TypeParameter("T", 0, new Scope(null), null);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [closing]));

        Assert.Equal(expected, Emit(Is(Reference("v", open), NestedNorth(named, open))));
    }

    [Fact]
    public void AVariantInAListPosition_IsHoistedBesideTheListPattern()
    {
        var sequence = SizedSequenceTypes.ArrayOf(direction, null);
        var list = new ListPattern(HandBuiltModel.Node(),
        [
            new ListPatternElement(new CatchAllPattern(HandBuiltModel.Node(), direction, null), false, direction),
            new ListPatternElement(Variant("South"), false, direction),
        ], sequence);

        Assert.Equal(
            "(steps is [var _, var __e1] && __e1 == Probe.Direction.South)",
            Emit(Is(Reference("steps", sequence), list)));
    }

    [Fact]
    public void ObservedListElementsStillCompareEnumVariantsAsValues()
    {
        var node = HandBuiltModel.Node();
        var resource = HandBuiltModel.Class("Resource");
        var sequence = SizedSequenceTypes.ArrayOf(direction, null);
        var steps = new Field("Steps", sequence, OwnershipKind.Unrestricted, default);
        var subject = Reference("source", resource);
        var binding = new LocalVariable("resource", resource);
        var named = new TypeTestPattern(node, resource, binding);
        var first = new SwitchArm(node, named, Reference("accept", built.Type("Boolean")), Number(0));
        var list = new ListPattern(node, [new ListPatternElement(Variant("South"), false, direction)], sequence);
        var property = new PropertyPattern(node, resource, [new PropertySubpattern(node, steps.Name, list, sequence, new FieldResult(steps, resource, []))]);
        var choice = new SwitchExpression(node, subject, [first, new SwitchArm(node, property, null, Number(1))], built.Type("Int32"));
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(named, binding, subject, first, first)));

        using var active = LifetimeLowering.Enter(plan);
        using var patterns = LocalNames.EnterPatterns();
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        BodyEmitter.EmitSequentialArms(choice, (_, _) => writer.WriteLine("_ = 0;"), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains(" == Probe.Direction.South", writer.ToString());
        Assert.Contains("[0]", writer.ToString());
    }

    [Fact]
    public void ConstantArms_CompareTheEnumsValueInGuards()
    {
        var switched = new SwitchExpression(HandBuiltModel.Node(), Reference("d", direction),
        [
            new SwitchArm(HandBuiltModel.Node(), Constant(ComparisonKind.GreaterThan, 5), null, Number(2)),
            new SwitchArm(HandBuiltModel.Node(), Constant(ComparisonKind.Equal, 5), null, Number(1)),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), direction, null), null, Number(0)),
        ], built.Type("Int32"));

        Assert.Equal(
            "d switch { var __e1 when (__e1.Value > 5) => 2, var __e2 when (__e2.Value == 5) => 1, var _ => 0 }",
            Emit(switched));
    }

    [Theory]
    [InlineData("and", "(d is var __e1 and var __e2 && (__e1.Value > 1) && (__e2.Value < 9))")]
    [InlineData("or", "(d is var __e1 && ((__e1.Value > 1) || (__e1.Value < 9)))")]
    [InlineData("not", "(d is var __e1 && !((__e1.Value > 1)))")]
    public void AConstantUnderACombinator_KeepsItsComparisonInItsOwnBranch(string combinator, string expected)
    {
        Pattern[] operands = [Constant(ComparisonKind.GreaterThan, 1), Constant(ComparisonKind.LessThan, 9)];
        Pattern pattern = combinator switch
        {
            "and" => new ConjunctionPattern(HandBuiltModel.Node(), direction, operands),
            "or" => new DisjunctionPattern(HandBuiltModel.Node(), direction, operands),
            _ => new NegatedPattern(HandBuiltModel.Node(), direction, operands[0]),
        };

        Assert.Equal(expected, Emit(Is(Reference("d", direction), pattern)));
    }

    [Fact]
    public void AVariantBoundsARelationByItsValue()
    {
        var above = new ComparisonPattern(HandBuiltModel.Node(), direction, ComparisonKind.GreaterThan, Variant("North").Bound);

        Assert.Equal("(d is var __e1 && (__e1.Value > Probe.Direction.North.Value))", Emit(Is(Reference("d", direction), above)));
    }

    [Fact]
    public void AnEnumOverAnEnum_IsComparedByTheInnermostValue()
    {
        var outer = new EnumType("Outer", "Probe", null, null, null) { UnderlyingType = direction, Assembly = direction.Assembly };
        var above = new ComparisonPattern(HandBuiltModel.Node(), outer, ComparisonKind.GreaterThan, Number(5));

        Assert.Equal("(o is var __e1 && (__e1.Value.Value > 5))", Emit(Is(Reference("o", outer), above)));
    }

    [Theory]
    [InlineData(false, false, "(d is var __e1 && ((int?)__e1.Value == 5))")]
    [InlineData(true, false, "(d is var __e1 && ((int?)__e1.Value < 5))")]
    [InlineData(true, true, "(d is var __e1 && (__e1.Value < Probe.Day.North))")]
    public void AnEnumOverAClrEnum_IsComparedWithANumberAsItsNumber(bool orders, bool named, string expected)
    {
        var day = new EnumType("Day", "Probe", null, null, null) { UnderlyingType = built.Type("Int32"), Assembly = new MistAssembly("Probe", MistAssemblyKind.Ambient) };
        var days = new EnumType("Days", "Probe", null, null, null) { UnderlyingType = day, Assembly = direction.Assembly };
        var member = new EnumMember("North", true, Number(0));
        Expression bound = named
            ? new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), day), "North", day, member: new EnumMemberResult(member, day))
            : Number(5);

        Assert.Equal(expected, Emit(Is(Reference("d", days), new ComparisonPattern(HandBuiltModel.Node(), days, orders ? ComparisonKind.LessThan : ComparisonKind.Equal, bound))));
    }

    [Fact]
    public void AFlagsMemberSelectsItsUnionEntryBeforeTestingBits()
    {
        direction.IsFlags = true;
        var union = built.Interner.GetOrCreateUnionType([direction, built.Type("String")]);
        var pattern = Variant("South", union);

        Assert.Same(direction, BodyEmitter.PatternConstituent(pattern));
        Assert.Contains(" & ", Emit(Is(Reference("mixed", union), pattern)), StringComparison.Ordinal);
    }

    [Fact]
    public void AConstantOverAnEnumOfAUnion_IsRefusedNamingTheUnion()
    {
        var union = built.Interner.GetOrCreateUnionType([built.Type("Int32"), built.Type("String")]);
        var mixed = new EnumType("Mixed", "Probe", null, null, null) { UnderlyingType = union, Assembly = direction.Assembly };
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var pattern = new ComparisonPattern(HandBuiltModel.Node(), mixed, ComparisonKind.Equal, Number(0));

        BodyEmitter.EmitExpression(Is(Reference("m", mixed), pattern), new CSharpWriter(), diagnostics);

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.UnsupportedUnionPattern.Number, refusal.Number);
        Assert.Equal(DiagnosticSnapshot.Type(union), Assert.Single(refusal.Arguments));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AVariantUnderACombinatorUsesBooleanComparisons(bool disjunction)
    {
        Pattern pattern = disjunction
            ? new DisjunctionPattern(HandBuiltModel.Node(), direction, [Variant("North"), Variant("South")])
            : new NegatedPattern(HandBuiltModel.Node(), direction, Variant("North"));
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var writer = new CSharpWriter();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(Is(Reference("d", direction), pattern), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("Probe.Direction.North", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains(disjunction ? "||" : "!", writer.ToString(), StringComparison.Ordinal);
    }

    private ConstructedType NestedInABoxOf(string argument)
    {
        var box = new ClassType("Box<>", "Probe", new Scope(null), null, null);
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var nested = new EnumType("Direction", "Probe", null, box, null) { UnderlyingType = built.Type("Int32"), Assembly = direction.Assembly };
        return built.Interner.GetOrCreateConstructedType(nested, [], built.Interner.GetOrCreateConstructedType(box, [built.Type(argument)]));
    }

    private ComparisonPattern NestedNorth(ConstructedType named, IMistType over)
    {
        var access = new MemberAccessExpression(HandBuiltModel.Node(),
            new TypeReferenceExpression(HandBuiltModel.Node(), named), "North", named, member: new EnumMemberResult(direction.MembersList[0], (EnumType)named.Definition));

        return new ComparisonPattern(HandBuiltModel.Node(), over, ComparisonKind.Equal, access);
    }

    private ComparisonPattern Constant(ComparisonKind kind, int value)
    {
        return new ComparisonPattern(HandBuiltModel.Node(), direction, kind, Number(value));
    }

    private ComparisonPattern Variant(string name, IMistType? over = null)
    {
        var member = direction.MembersList.Single(variant => variant.Name == name);
        var access = new MemberAccessExpression(HandBuiltModel.Node(),
            new TypeReferenceExpression(HandBuiltModel.Node(), direction), name, direction, member: new EnumMemberResult(member, direction));

        return new ComparisonPattern(HandBuiltModel.Node(), over ?? direction, ComparisonKind.Equal, access);
    }

    private IsPatternExpression Is(Expression scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, built.Type("Boolean"));
    }

    private LiteralExpression Number(int value)
    {
        return HandBuiltModel.Literal(built.Type("Int32"), value);
    }

    private static LocalReferenceExpression Reference(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private static string Emit(Expression expression)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(expression, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}