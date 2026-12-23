using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Resolution;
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

public sealed class DependentValueEmissionTests
{
    private readonly HandBuiltModel built = new();
    private readonly HandBuiltSlots slots = new();

    [Fact]
    [Trait("Tier", "1")]
    public void AQualifiedReadIsClosedAsItsReceiverClosedIt()
    {
        var (box, _) = Box("Int32");
        var seven = Seven(box);

        var declaring = Assert.IsType<ConstructedType>(ProjectedValueAccess.Declaring(Read(seven, box)));

        Assert.Same(box, declaring.Definition);
        Assert.Equal(7L, Assert.IsType<LiftedType>(Assert.Single(declaring.TypeArguments)).Value);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnInheritedReadIsClosedThroughTheBaseConstructionAndTheReceiversArguments()
    {
        var (box, _) = Box("Int32");
        var mid = new ClassType("Mid<>", "Probe", new Scope(null), null, null);
        var forwarded = new TypeParameter("M", 0, mid.Scope, mid) { IsDependent = true, Domain = built.Type("Int32") };
        mid.TypeParametersList.Add(forwarded);
        var throughBase = new ConstructedType(box, [forwarded]);
        mid.BaseType = throughBase;
        var three = new ConstructedType(mid, [new LiftedType(built.Type("Int32"), 3L)]);

        var access = new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), three), "N", built.Type("Int32"),
            member: new PropertyResult(box.TypeParametersList[0].ValueProperty!, box, [throughBase]));

        var declaring = Assert.IsType<ConstructedType>(ProjectedValueAccess.Declaring(access));
        Assert.Same(box, declaring.Definition);
        Assert.Equal(3L, Assert.IsType<LiftedType>(Assert.Single(declaring.TypeArguments)).Value);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AReadThroughAnAliasIsClosedAsTheAliasedConstruction()
    {
        var (box, _) = Box("Int32");
        var alias = new TypeAlias("Seven", "Probe", new Scope(null), null, null!) { AliasedType = Seven(box) };

        var declaring = Assert.IsType<ConstructedType>(ProjectedValueAccess.Declaring(Read(alias, box)));

        Assert.Equal(7L, Assert.IsType<LiftedType>(Assert.Single(declaring.TypeArguments)).Value);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOrdinaryPropertyReadIsNotAProjection()
    {
        var (box, _) = Box("Int32");
        var count = new Property("Count", built.Type("Int32"), new MemberModifiers { IsStatic = true }) { DeclaringType = box };
        var access = new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), Seven(box)), "Count", built.Type("Int32"),
            member: new PropertyResult(count, box, []));

        Assert.Null(ProjectedValueAccess.Declaring(access));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("seven", "Int32", "((int)7)")]
    [InlineData("negative", "Int64", "((long)-3)")]
    [InlineData("flag", "Boolean", "((bool)true)")]
    [InlineData("letter", "Char", "((char)'\\u0078')")]
    [InlineData("forwarded", "Int32", "((int)TK.Value)")]
    public void AnAliasReadIsTheValueItsUseSupplies(string supplied, string domain, string expected)
    {
        IMistType argument = supplied switch
        {
            "seven" => new LiftedType(built.Type(domain), 7L),
            "negative" => new LiftedType(built.Type(domain), -3L),
            "flag" => new LiftedType(built.Type(domain), true),
            "letter" => new LiftedType(built.Type(domain), 'x'),
            _ => new TypeParameter("K", 0, new Scope(null), null) { IsDependent = true, Domain = built.Type(domain) },
        };
        var access = AliasRead(domain, argument);

        Assert.Same(argument, ProjectedValueAccess.Supplied(access));
        Assert.Null(ProjectedValueAccess.Declaring(access));
        Assert.Equal(expected, DependentCarrierNames.ValueOf(argument, access.Type));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAliasReadIsEmittedAsItsSuppliedValue()
    {
        Assert.Equal("((int)7)", BodyEmitter.Render(AliasRead("Int32", new LiftedType(built.Type("Int32"), 7L)), new DiagnosticBag()));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("array")]
    [InlineData("alias")]
    [InlineData("span")]
    public void ALengthReadThroughTheTypeIsEmittedAsTheValueItsClosingNames(string read)
    {
        var closed = read == "span" ? slots.Closed(Span(), slots.Int, slots.Literal(5)) : slots.ArrayOf(slots.Literal(5));
        IMistType receiver = read == "alias" ? new TypeAlias("Five", "Probe", new Scope(null), null, null!) { AliasedType = closed } : closed;

        Assert.Equal("((int)5)", BodyEmitter.Render(LengthRead(closed, receiver), new DiagnosticBag()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ALengthReadThroughTheTypeOfADependentParameterIsThatParametersValue()
    {
        Assert.Equal("((int)TK.Value)", BodyEmitter.Render(LengthRead(slots.ArrayOf(slots.Dependent("K"))), new DiagnosticBag()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ALengthReadThroughTheTypeEvaluatesTheValueItsSlotCapturesOnce()
    {
        var holder = HandBuiltModel.Class("Holder");
        var size = new Property("Size", slots.Int, default) { DeclaringType = holder };
        var source = HandBuiltRefinements.Read(new LocalVariable("s", holder), 1);
        var capture = new SlotCapture("s.Size", slots.ZeroOrPositive, slots.Int,
            new MemberAccessExpression(HandBuiltModel.Node(), source, "Size", slots.Int, member: new PropertyResult(size, holder, [])), 1);

        Assert.Equal("s.Size", BodyEmitter.Render(LengthRead(slots.ArrayOf(capture.Value), captures: capture), new DiagnosticBag()));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ALengthReadThroughAValueIsLeftToTheObject()
    {
        var closed = slots.ArrayOf(slots.Literal(5));
        var access = new MemberAccessExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Read(new LocalVariable("a", closed), 1), "Length", slots.Int,
            member: new TypeResult(slots.Array.TypeParametersList[1]));

        Assert.Null(ProjectedValueAccess.Supplied(access));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AClassProjectionSuppliesNoAliasValue()
    {
        var (box, _) = Box("Int32");

        Assert.Null(ProjectedValueAccess.Supplied(Read(Seven(box), box)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AProjectedReadIsSpelledOnTheDeclaringConstructionsCarrier()
    {
        var (box, _) = Box("Int32");

        Assert.EndsWith("Box<Const_7>.N", BodyEmitter.Render(Read(Seven(box), box), new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnUnqualifiedReadFromAnImplementingTypeIsSpelledOnTheAbstract()
    {
        var shape = new AbstractType("IFixed<>", "Probe", new Scope(null), null, null);
        var size = new TypeParameter("Size", 0, shape.Scope, shape) { IsDependent = true, Domain = built.Type("Int32") };
        shape.TypeParametersList.Add(size);
        TypeParameterDomainResolver.ProjectValues(shape);
        var eight = new ConstructedType(shape, [new LiftedType(built.Type("Int32"), 8L)]);

        var read = new PropertyReferenceExpression(HandBuiltModel.Node(), size.ValueProperty!) { BaseConstructions = [eight] };

        Assert.EndsWith("IFixed<Const_8>.Size", BodyEmitter.Render(read, new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AProjectingTypeDeclaresItsPropertyAndItsKindsWitness()
    {
        var (box, _) = Box("Int64");
        box.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        TypeEmitter.EmitTypeBody(box, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);

        var lines = writer.ToString().Split('\n').Select(line => line.Trim()).ToList();
        Assert.Contains("where TN : IConstIntegral", lines);
        Assert.Contains("public static long N => ((long)TN.Value);", lines);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("N", "N\u03bbvalue")]
    [InlineData("M", "N")]
    public void AStructWhoseBaseHasAMemberNamedLikeItsSlotProjectsTheValueBesideThatMember(string member, string expected)
    {
        var integer = built.Type("Int32");
        var root = HandBuiltModel.Struct("Root");
        root.FieldsList.Add(new Field(member, integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = root });
        var box = HandBuiltModel.Struct("Box<>");
        box.BaseType = root;
        var size = new TypeParameter("N", 0, box.Scope, box) { IsDependent = true, Domain = integer };
        box.TypeParametersList.Add(size);
        TypeParameterDomainResolver.ProjectValues(box);
        var seven = Seven(box);
        var held = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("b", seven));
        var writer = new CSharpWriter();

        TypeEmitter.EmitTypeBody(box, ConstraintClosureMap.Build(built.Model, new DiagnosticBag()), built.Model.VariadicUses, writer, new DiagnosticBag());

        var lines = writer.ToString().Split('\n').Select(line => line.Trim()).ToList();
        Assert.Contains("where TN : IConstIntegral", lines);
        Assert.Contains($"public int {member};", lines);
        Assert.Contains($"public static int {expected} => ((int)TN.Value);", lines);
        Assert.All(
            [
                Read(seven, box),
                new PropertyReferenceExpression(HandBuiltModel.Node(), size.ValueProperty!) { BaseConstructions = [seven] },
                new MemberAccessExpression(HandBuiltModel.Node(), held, "N", integer, member: new TypeResult(size)),
            ],
            (Expression read) => Assert.EndsWith($"Box<Const_7>.{expected}", BodyEmitter.Render(read, new DiagnosticBag()), StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(5L)]
    [InlineData(7L)]
    public void AUnionSpecializedTypeProjectsTheLiteralOfItsOwnClosing(long value)
    {
        var (box, slot) = Box("Int32");
        var instance = new ConstructedType(box, [new LiftedType(built.Type("Int32"), value)]);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        using var specializing = TypeEmitter.Specializing(instance);

        TypeEmitter.EmitTypeBody(box, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);

        Assert.Equal($"((int){value})", BodyEmitter.Render(new TypeReferenceExpression(HandBuiltModel.Node(), slot), diagnostics));
        Assert.Contains($"public static int N => ((int){value});", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("TN.Value", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AUnionSpecializedTypeReadsItsValueRoutedSlotFromStorage()
    {
        var (box, slot) = Box("Int32");
        var instance = new ConstructedType(box, [slot]);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        using var routes = SlotRoutes.Enter([slot]);
        using var specializing = TypeEmitter.Specializing(instance);

        TypeEmitter.EmitTypeBody(box, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);

        Assert.Equal("__N", BodyEmitter.Render(new TypeReferenceExpression(HandBuiltModel.Node(), slot), diagnostics));
        Assert.Contains("public readonly int __N;", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("public static int N", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AUnionSpecializedStructKeepsItsAnchorAtEachClosingAndSharesAUnionEntry()
    {
        var integer = built.Type("Int32");
        var cell = HandBuiltModel.Struct("Cell<,>");
        var key = new TypeParameter("T", 0, cell.Scope, cell);
        var slot = new TypeParameter("N", 1, cell.Scope, cell) { IsDependent = true, Domain = integer };
        cell.TypeParametersList.AddRange([key, slot]);
        _ = built.Model.RegisterType(cell);
        var self = built.Interner.GetOrCreateConstructedType(cell, [key, slot]);
        _ = built.Interner.GetOrCreateUnionType([self, built.Type("String")]);
        var five = built.Interner.GetOrCreateConstructedType(cell, [integer, new LiftedType(integer, 5L)]);
        var seven = built.Interner.GetOrCreateConstructedType(cell, [integer, new LiftedType(integer, 7L)]);
        var diagnostics = new DiagnosticBag();
        using var routes = SlotRoutes.Enter([slot]);
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var instance = Assert.Single(UnionSpecialization.InstancesOf(cell));
        var name = UnionSpecialization.Name(instance);
        var writer = new CSharpWriter();
        using(TypeEmitter.Specializing(instance))
        {
            TypeEmitter.EmitTypeBody(cell, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);
        }

        Assert.Contains($"struct {name}<TN> : {name}ǀ", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("where TN : IConstIntegral", writer.ToString(), StringComparison.Ordinal);
        Assert.Equal($"Probe.{name}<Const_5>", TypeNameEmitter.Emit(five));
        Assert.Equal($"Probe.{name}<Const_7>", TypeNameEmitter.Emit(seven));
        Assert.Equal($"Probe.{name}<Anchor_Integral_Min_Max>", TypeNameEmitter.EmitErased(five));
        Assert.Equal(TypeNameEmitter.EmitErased(five), TypeNameEmitter.EmitErased(seven));
        _ = Assert.Single(UnionStorage.Members(new UnionType([five, seven])));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false, "__Nǀcaptured")]
    [InlineData(false, true, "__Nǀcaptured")]
    [InlineData(true, false, "__N")]
    public void ALocalFunctionInAStructReadsTheSlotAvailableToItsMember(bool isStatic, bool isAccessor, string expected)
    {
        var integer = built.Type("Int32");
        var type = HandBuiltModel.Struct("Cell<>");
        var slot = new TypeParameter("N", 0, type.Scope, type) { IsDependent = true, Domain = integer };
        type.TypeParametersList.Add(slot);
        var node = HandBuiltModel.Node();
        Expression read = isAccessor
            ? new MemberAccessExpression(node, new ThisExpression(node, type), "N", integer, member: new TypeResult(slot))
            : new TypeReferenceExpression(node, slot);
        var nested = new Method("Nested", integer, [], default) { Body = HandBuiltModel.Block(new ReturnStatement(read, integer)) };
        var body = HandBuiltModel.Block(new LocalFunctionStatement(nested, []));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        using var routes = SlotRoutes.Enter([slot]);

        if(isAccessor)
        {
            var property = new Property("Read", integer, default) { DeclaringType = type };
            AccessorEmitter.Emit(new PropertyAccessor { Body = body }, property, isSetter: false, isReadonly: true, writer, diagnostics, integer);
        }
        else
        {
            var member = new Method("Read", integer, [], new MemberModifiers { IsStatic = isStatic }) { DeclaringType = type };
            BodyEmitter.EmitMethodBody(member, body, writer, diagnostics);
        }

        var code = writer.ToString();
        Assert.Equal(!isStatic, code.Contains("var __Nǀcaptured = this.__N;", StringComparison.Ordinal));
        Assert.Contains($"return {expected};", code, StringComparison.Ordinal);
    }

    private (ClassType Box, TypeParameter Size) Box(string domain)
    {
        var box = new ClassType("Box<>", "Probe", new Scope(null), null, null);
        var size = new TypeParameter("N", 0, box.Scope, box) { IsDependent = true, Domain = built.Type(domain) };
        box.TypeParametersList.Add(size);
        TypeParameterDomainResolver.ProjectValues(box);
        return (box, size);
    }

    private StructType Span()
    {
        var kind = WellKnownTypes.Span;
        var span = new StructType(kind.Name, kind.Namespace, new Scope(null), null, null);
        span.TypeParametersList.Add(new TypeParameter("T", 0, span.Scope, span));
        span.TypeParametersList.Add(new TypeParameter("Length", 1, span.Scope, span) { IsDependent = true, Domain = (MistType)slots.Int });
        return span;
    }

    private static MemberAccessExpression LengthRead(ConstructedType closed, IMistType? receiver = null, params SlotCapture[] captures)
    {
        var length = ((IHasTypeParameters)closed.Definition).TypeParametersList[1];
        return new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), receiver ?? closed), "Length", closed.TypeArguments[1],
            member: new TypeResult(length))
        {
            Captures = captures,
        };
    }

    private MemberAccessExpression AliasRead(string domain, IMistType argument)
    {
        var alias = new TypeAlias("Sized<>", "Probe", new Scope(null), null, null!);
        var count = new TypeParameter("Count", 0, alias.Scope, alias) { IsDependent = true, Domain = built.Type(domain) };
        alias.TypeParametersList.Add(count);
        TypeParameterDomainResolver.ProjectValues(alias);

        return new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), built.Type("String")), "Count", built.Type(domain),
            member: new PropertyResult(count.ValueProperty!, alias, [new ConstructedType(alias, [argument])]));
    }

    private ConstructedType Seven(ConcreteType box)
    {
        return new ConstructedType(box, [new LiftedType(built.Type("Int32"), 7L)]);
    }

    private MemberAccessExpression Read(IMistType receiver, ConcreteType box)
    {
        return new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), receiver), "N", built.Type("Int32"),
            member: new PropertyResult(box.TypeParametersList[0].ValueProperty!, box, []));
    }
}