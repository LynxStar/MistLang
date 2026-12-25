using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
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
public sealed class UnknownUnionEmissionTests
{
    private readonly HandBuiltModel model = new();
    private static readonly UnknownType Unknown = UnknownType.Instance;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WideningACarriedValueOrReference_ReadsTheStoredPayload(bool referencePayload)
    {
        var payload = referencePayload ? HandBuiltModel.Class("Payload") : model.Type("Int32");
        var union = new UnionType([payload, model.Type("String")]);
        var conversion = new ImplicitConversionExpression(HandBuiltModel.Node(), Local("u", union), Unknown, []);

        Assert.Equal("(u).Payload", CastLowering.Implicit(conversion, "u"));
        Assert.Equal("(u).Payload", Emit(conversion));
        var carrier = Carrier(union);
        Assert.Contains("public object Payload => _value;", carrier);
        Assert.Contains("_value = value;", carrier);
        Assert.DoesNotContain(".Clone(", carrier);
    }

    [Fact]
    public void UnknownSlots_UnwrapLocalsAssignmentsReturnsAndArguments()
    {
        var union = new UnionType([model.Type("Int32"), model.Type("String")]);
        var source = Local("u", union);
        var owner = HandBuiltModel.Class("Holder");
        var field = new MemberAccessExpression(HandBuiltModel.Node(), Local("holder", owner), "Value", Unknown);
        var method = new Method("Accept", model.Type("Void"), [new Parameter("value", Unknown)], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        var call = new InvocationExpression(HandBuiltModel.Node(),
            new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), owner), "Accept", method.ReturnType),
            [source], method.ReturnType, method, [Unknown]);

        Assert.Equal("object x = (u).Payload;", Statement(new LocalDeclarationStatement(new LocalVariable("x", Unknown), source)));
        Assert.Equal("holder.Value = (u).Payload", Emit(new AssignmentExpression(HandBuiltModel.Node(), field, source, Unknown)));
        Assert.Equal("return (u).Payload;", Statement(new ReturnStatement(source, Unknown)));
        Assert.Equal("Holder.Accept((u).Payload)", Emit(call));
    }

    [Fact]
    public void AnOptionalOfUnknown_HoldsThePayloadAndIsAbsentWhereTheUnionHoldsVoid()
    {
        var union = new UnionType([model.Type("Int32"), model.Type("String")]);
        var tagged = new UnionType([.. union.Constituents, model.Type("Void")]);
        var slot = new LocalVariable("x", new UnionType([Unknown, model.Type("Void")]));

        Assert.Equal("object? x = (u).Payload;", Statement(new LocalDeclarationStatement(slot, Local("u", union))));
        Assert.Equal("object? x = ((o) is { IsVoid: false } __e1 ? __e1.Payload : null);", Statement(new LocalDeclarationStatement(slot, Local("o", tagged))));
    }

    [Fact]
    public void AUnionReadThroughAnOptional_EntersAnOptionalOfItAsThatCarrier()
    {
        var union = new UnionType([model.Type("Int32"), model.Type("String")]);
        var tagged = new UnionType([.. union.Constituents, model.Type("Void")]);
        var wider = new UnionType([.. tagged.Constituents, model.Type("Boolean")]);

        Assert.Equal("Union_Int32_String_Void x = (box?.Value is { } __e1 ? (Union_Int32_String_Void)__e1 : Standard.Void.Instance);", declared(tagged));
        Assert.Equal("Union_Boolean_Int32_String_Void x = (box?.Value is { } __e1 ? (Union_Boolean_Int32_String_Void)__e1 : Standard.Void.Instance);", declared(wider));

        string declared(UnionType slot)
        {
            return Statement(new LocalDeclarationStatement(new LocalVariable("x", slot), ThroughAnOptional(union, tagged)));
        }
    }

    [Theory]
    [InlineData(false, "(box?.Value)?.Payload")]
    [InlineData(true, "((box?.Value) is { IsVoid: false } __e1 ? __e1.Payload : null)")]
    public void AUnionReadThroughAnOptional_EntersAnOptionalOfUnknownAsItsOwnCarrierHoldsIt(bool holdsVoid, string expected)
    {
        var tagged = new UnionType([model.Type("Int32"), model.Type("String"), model.Type("Void")]);
        var read = ThroughAnOptional(holdsVoid ? tagged : new UnionType([.. tagged.Constituents.Take(2)]), tagged);

        Assert.Equal($"object? x = {expected};", Statement(new LocalDeclarationStatement(new LocalVariable("x", new UnionType([Unknown, model.Type("Void")])), read)));
    }

    [Fact]
    public void AUnionReturnedByAnInheritedMethodThroughAnOptional_IsReadAsTheCarrierItsBaseWasClosedWith()
    {
        var union = new UnionType([model.Type("Int32"), model.Type("String")]);
        var tagged = new UnionType([.. union.Constituents, model.Type("Void")]);
        var declaring = HandBuiltModel.Class("Source");
        var item = new TypeParameter("T", 0, new Scope(null), declaring);
        declaring.TypeParametersList.Add(item);
        var closing = new ConstructedType(declaring, [union]);
        var get = new Method("Get", item, [], new MemberModifiers()) { DeclaringType = declaring };
        var receiver = Local("derived", new UnionType([HandBuiltModel.Class("Derived", closing), model.Type("Void")]));
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, get.Name, tagged, isConditional: true);
        var call = new InvocationExpression(callee.Node, callee, [], tagged, get, []) { ReceiverPath = [closing] };

        Assert.Equal("object? x = (derived?.Get())?.Payload;", Statement(new LocalDeclarationStatement(new LocalVariable("x", new UnionType([Unknown, model.Type("Void")])), call)));
        Assert.Equal("Union_Int32_String_Void x = (derived?.Get() is { } __e1 ? (Union_Int32_String_Void)__e1 : Standard.Void.Instance);",
            Statement(new LocalDeclarationStatement(new LocalVariable("x", tagged), call)));
    }

    [Theory]
    [InlineData(true, true, "(__e1 ?? (object)Standard.Void.Instance) is Union_Int32_String_Void k)")]
    [InlineData(true, false, "(__e1) is Union_Int32_String k)")]
    [InlineData(false, true, "(__e1) is Union_Int32_String_Void k)")]
    public void AnAbsentOptionalOfUnknown_IsTheVoidOnlyAUnionThatHoldsVoidAsksFor(bool optional, bool asksVoid, string expected)
    {
        IMistType subject = optional ? new UnionType([Unknown, model.Type("Void")]) : Unknown;
        IMistType[] asked = [model.Type("Int32"), model.Type("String"), model.Type("Void")];

        Assert.EndsWith(expected, Test(Local("x", subject), new UnionType([.. asked.Take(asksVoid ? 3 : 2)]), "k"));
    }

    [Fact]
    public void UnknownPayloadTests_BindTheConcreteValueAndLeaveFormattingOnThePayload()
    {
        var integer = model.Type("Int32");
        var text = model.Type("String");
        var union = new UnionType([integer, text]);
        var widened = new ImplicitConversionExpression(HandBuiltModel.Node(), Local("u", union), Unknown, []);

        Assert.Equal("(u).Payload is int n", Test(widened, integer, "n"));
        Assert.Equal("x is string t", Test(Local("x", Unknown), text, "t"));
        var console = HandBuiltModel.Class("Console");
        var print = new Method("WriteLine", model.Type("Void"), [new Parameter("value", Unknown)], new MemberModifiers { IsStatic = true }) { DeclaringType = console };
        var call = new InvocationExpression(HandBuiltModel.Node(),
            new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), console), "WriteLine", print.ReturnType),
            [widened], print.ReturnType, print, [Unknown]);

        Assert.Equal("Console.WriteLine((u).Payload)", Emit(call));
    }

    [Fact]
    public void RetestingUnknownAgainstAUnion_ReentersTheCarrierAndBindsIt()
    {
        var union = new UnionType([model.Type("Int32"), model.Type("String")]);

        var actual = Test(Local("x", Unknown), union, "k");

        Assert.Contains("System.Func<object, Union_Int32_String?>", actual);
        Assert.Contains("__payload is int __part0", actual);
        Assert.Contains("__payload is string __part1", actual);
        Assert.Contains("((Union_Int32_String)(__part0))", actual);
        Assert.Contains("((Union_Int32_String)(__part1))", actual);
        Assert.EndsWith("(__e1) is Union_Int32_String k)", actual);
        Assert.DoesNotContain(".Clone(", actual);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APropertyPatternHeadedByAUnion_ReentersTheCarrierAsItsTypeTestDoes(bool negated)
    {
        var union = new UnionType([model.Type("Int32"), model.Type("String")]);
        var binding = negated ? null : new LocalVariable("k", union);
        var node = HandBuiltModel.Node();

        Assert.Equal(
            Emit(asked(new TypeTestPattern(node, union, binding))),
            Emit(asked(new PropertyPattern(node, union, [], binding, new TypeTestPattern(node, union, null)))));

        IsPatternExpression asked(Pattern pattern)
        {
            return new IsPatternExpression(node, Local("x", Unknown), negated ? new NegatedPattern(node, Unknown, pattern) : pattern, model.Type("Boolean"));
        }
    }

    [Fact]
    public void APatternConjoinedAfterAUnionTest_ReadsTheRebuiltCarrier()
    {
        var union = new UnionType([model.Type("Int32"), model.Type("String")]);
        var plain = Emit(Conjoined(union, union, null));
        var bound = Emit(Conjoined(union, union, new LocalVariable("held", union)));

        Assert.StartsWith("(x is var __e1 && ", plain);
        Assert.Contains("is Union_Int32_String __e2 && ", plain);
        Assert.Contains("__e2 is not ({ AsInt32OrNull: int })", plain);
        Assert.Contains("is Union_Int32_String held && ", bound);
        Assert.Contains("held is not ({ AsInt32OrNull: int })", bound);
    }

    [Theory]
    [InlineData(false, "(x is var __e1 and 5 && ")]
    [InlineData(true, "(x is 5 and var __e1 && ")]
    public void AConstantConjoinedAfterAUnionTest_IsComparedWithTheObject(bool beside, string expected)
    {
        var node = HandBuiltModel.Node();
        var union = new UnionType([model.Type("Int32"), model.Type("String")]);
        var constant = new ComparisonPattern(node, union, ComparisonKind.Equal, HandBuiltModel.Literal(model.Type("Int32"), 5L));
        var conjoined = (ConjunctionPattern)Conjoined(union, union, null).Pattern;
        IReadOnlyList<Pattern> operands = beside ? [.. conjoined.Operands, constant] : [conjoined.Operands[0], constant];

        Assert.Contains(expected, Emit(new IsPatternExpression(node, Local("x", Unknown), new ConjunctionPattern(node, union, operands), model.Type("Boolean"))));
    }

    [Fact]
    public void APatternConjoinedAfterAUnionTestInASwitchArm_ReadsTheRebuiltCarrier()
    {
        var union = new UnionType([model.Type("Int32"), model.Type("String")]);
        var text = model.Type("String");
        var arm = new SwitchArm(HandBuiltModel.Node(), Conjoined(union, union, null).Pattern, null, new LiteralExpression(HandBuiltModel.Node(), "a", text));
        var other = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), Unknown, null), null, new LiteralExpression(HandBuiltModel.Node(), "b", text));
        var emitted = Emit(new SwitchExpression(HandBuiltModel.Node(), Local("x", Unknown), [arm, other], text));

        Assert.StartsWith("x switch { var __e1 when ", emitted);
        Assert.Contains("__e2 is not ({ AsInt32OrNull: int })", emitted);
    }

    [Fact]
    public void ConvertingWithAsToAUnion_AnswersTheRebuiltCarrierOrItsAbsence()
    {
        var union = new UnionType([model.Type("Int32"), model.Type("String")]);
        var wider = new UnionType([.. union.Constituents, model.Type("Boolean")]);
        var optional = new UnionType([.. union.Constituents, model.Type("Void")]);

        var fromUnknown = Emit(new AsExpression(HandBuiltModel.Node(), Local("x", Unknown), union, AsConversionKind.Narrowing, null, optional));
        var fromUnion = Emit(new AsExpression(HandBuiltModel.Node(), Local("u", wider), union, AsConversionKind.Narrowing, null, optional));

        Assert.StartsWith("((x is var __e1 && ((System.Func<object, Union_Int32_String?>)", fromUnknown);
        Assert.Contains("((u).Payload is var ", fromUnion);
        foreach(var emitted in new[] { fromUnknown, fromUnion })
        {
            Assert.Contains("__payload is string __part1", emitted);
            Assert.EndsWith(" is Union_Int32_String __as0) ? (Union_Int32_String_Void)__as0 : ((Union_Int32_String_Void)(Standard.Void.Instance)))", emitted);
            Assert.DoesNotContain(" as ", emitted);
        }
    }

    [Fact]
    public void RetestingUnknownAgainstAUnion_ChecksBothRefinementsBeforeRebuildingTheCarrier()
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive");
        var small = h.Refine(positive, ComparisonKind.LessThan, 10L, "SmallPositive");
        var union = new UnionType([small, model.Type("String")]);

        var actual = Test(Local("x", Unknown), union, "k");

        Assert.Contains("(__payload is int and > 0 and < 10 and var __part0) ? ((Union_Int32_String)(__part0))", actual);
        Assert.Contains("(__payload is string __part1) ? ((Union_Int32_String)(__part1))", actual);
    }

    [Fact]
    public void RetestingUnknownAgainstAUnion_RefusesAnUnboundInheritedRefinement()
    {
        var h = new HandBuiltRefinements();
        var unbound = HandBuiltModel.Refined(h.Int, "Unbound");
        var small = h.Refine(unbound, ComparisonKind.LessThan, 10L, "Small");
        var union = new UnionType([small, model.Type("String")]);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Local("x", Unknown),
            new TypeTestPattern(HandBuiltModel.Node(), union, null), h.Bool);
        var diagnostics = new DiagnosticBag();

        _ = BodyEmitter.Render(test, diagnostics);

        Assert.Equal(BackendDiagnostics.UnboundRefinementPredicate.Number, Assert.Single(diagnostics.ToImmutableArray()).Number);
    }

    [Fact]
    public void PlainWideningOptionalsUnionConversionsAndDirectTests_KeepTheirRepresentation()
    {
        var integer = model.Type("Int32");
        var text = model.Type("String");
        var union = new UnionType([integer, text]);
        var optional = new UnionType([integer, model.Type("Void")]);

        Assert.Equal("number", CastLowering.Implicit(new ImplicitConversionExpression(HandBuiltModel.Node(), Local("number", integer), Unknown, []), "number"));
        Assert.Equal("object x = number;", Statement(new LocalDeclarationStatement(new LocalVariable("x", Unknown), Local("number", integer))));
        Assert.Equal("object x = maybe;", Statement(new LocalDeclarationStatement(new LocalVariable("x", Unknown), Local("maybe", optional))));
        Assert.Equal("Union_Boolean_Int32_String wide = u;", Statement(new LocalDeclarationStatement(
            new LocalVariable("wide", new UnionType([integer, text, model.Type("Boolean")])), Local("u", union))));
        Assert.Equal("u.AsInt32OrNull is int n", Test(Local("u", union), integer, "n", integer));
    }

    private string Test(Expression value, IMistType type, string binding, IMistType? constituent = null)
    {
        return Emit(new IsPatternExpression(HandBuiltModel.Node(), value,
            new TypeTestPattern(HandBuiltModel.Node(), type, new LocalVariable(binding, type), constituent), model.Type("Boolean")));
    }

    private MemberAccessExpression ThroughAnOptional(UnionType held, UnionType lifted)
    {
        var box = HandBuiltModel.Class("Box");
        var field = new Field("Value", held, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = box };
        return new MemberAccessExpression(HandBuiltModel.Node(), Local("box", new UnionType([box, model.Type("Void")])), field.Name, lifted,
            isConditional: true, member: new FieldResult(field, box, []));
    }

    private IsPatternExpression Conjoined(IMistType union, UnionType input, LocalVariable? binding)
    {
        var node = HandBuiltModel.Node();
        var integer = model.Type("Int32");
        var narrowed = new NegatedPattern(node, union, new TypeTestPattern(node, integer, null, integer) { UnionInput = input });
        return new IsPatternExpression(node, Local("x", Unknown), new ConjunctionPattern(node, union, [new TypeTestPattern(node, union, binding), narrowed]), model.Type("Boolean"));
    }

    private static string Carrier(UnionType union)
    {
        var writer = new CSharpWriter();
        using var oblivious = TypeNameEmitter.Oblivious();
        UnionCarrierEmitter.Emit(UnionCarrierNames.CarrierName(union), union,
            new Dictionary<string, UnionType> { [UnionCarrierNames.CarrierName(union)] = union }, writer);
        return writer.ToString();
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private static string Emit(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        var diagnostics = new DiagnosticBag();
        var result = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return result;
    }

    private static string Statement(Statement statement)
    {
        BodyEmitter.ResetTemporaries();
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitStatement(statement, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }
}