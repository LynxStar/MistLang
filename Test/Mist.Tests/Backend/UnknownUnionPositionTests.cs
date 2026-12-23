using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// An <c>unknown</c> holds the object a union held and never its carrier, whichever position the union reached it
/// through, because a later type test asks about the object (type-unions 8.5).
/// </summary>
public sealed class UnknownUnionPositionTests
{
    private static readonly UnknownType Unknown = UnknownType.Instance;
    private readonly HandBuiltModel model = new();

    [Fact]
    [Trait("Tier", "2")]
    public void AnExtensionReceiverLeavesItsCarrier()
    {
        var block = Block();
        var method = new Method("Str", model.Type("Boolean"), [], default) { DeclaringBlock = block };
        var property = new Property("IsStr", model.Type("Boolean"), default);
        var read = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), Local("u", Union()), property, block.CarrierName, property.Type) { Block = block };

        Assert.Equal("UnknownExtensions.Str((u).Payload)", Emit(CloneFragments.Call(method, Local("u", Union()), 0)));
        Assert.Equal("UnknownExtensions.Str(text)", Emit(CloneFragments.Call(method, Local("text", model.Type("String")), 0)));
        Assert.Equal("UnknownExtensions.get_IsStr((u).Payload)", Emit(read));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConditionalAccessLeavesItsCarrierOnlyWhereItHoldsOne()
    {
        var holder = new UnionType([HandBuiltModel.Class("Box"), model.Type("Void")]);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), Local("box", holder), "V", Union(), isConditional: true);

        Assert.Equal("object x = (box?.V)?.Payload;", Emit(new LocalDeclarationStatement(new LocalVariable("x", Unknown), access)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AFallbackLeavesItsCarrier()
    {
        var held = Local("held", new UnionType([Unknown, model.Type("Void")]));

        Assert.Equal("held ?? (u).Payload", Emit(new CoalesceExpression(HandBuiltModel.Node(), held, Local("u", Union()), Unknown)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATupleValueLeavesTheCarrierOfEachElementAndIsReadOnce()
    {
        var integer = model.Type("Int32");
        var pair = Local("pair", new TupleType([Union(), integer]));
        var wide = new TupleType([Unknown, integer]);
        var nested = Local("nested", new TupleType([pair.Type, integer]));

        const string read = "(pair is var __e1 ? ((__e1.Item1).Payload, __e1.Item2) : default)";
        Assert.Equal($"(object, int) w = {read};", Emit(new LocalDeclarationStatement(new LocalVariable("w", wide), pair)));
        Assert.Equal($"(((object, int)){read})", Emit(new CastExpression(HandBuiltModel.Node(), pair, wide, [], wide)));
        Assert.Equal($"(((object, int)){read})", Emit(new AsExpression(HandBuiltModel.Node(), pair, wide, AsConversionKind.Widening, null, wide)));
        Assert.EndsWith("= (nested is var __e1 ? (((__e1.Item1.Item1).Payload, __e1.Item1.Item2), __e1.Item2) : default);",
            Emit(new LocalDeclarationStatement(new LocalVariable("w", new TupleType([wide, integer])), nested)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ALoopOrDeconstructionVariableLeavesItsCarrier()
    {
        var integer = model.Type("Int32");
        var pair = new TupleType([Union(), integer]);
        var wide = new TupleType([Unknown, integer]);

        Assert.Contains("object x = (__e1).Payload;", Emit(Loop(Unknown, Union())));
        Assert.Contains("(object, int) x = ((__e1.Item1).Payload, __e1.Item2);", Emit(Loop(wide, pair)));
        Assert.StartsWith("foreach (string x in items)", Emit(Loop(model.Type("String"), model.Type("String"))));
        Assert.Contains("object a = (__tuple0.Item1).Payload;",
            Emit(new TupleDeconstructionStatement([new LocalVariable("a", Unknown), new LocalVariable("n", integer)], Local("pair", pair))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AReceiverIsAConversionToTheTypeItsBlockExtends()
    {
        var block = Block();
        var method = new Method("Str", model.Type("Boolean"), [], default) { DeclaringBlock = block };
        var open = new TypeParameter("T", 0, new Scope(null), null);
        var receiver = Local("t", open);
        var property = new ExtensionPropertyAccessExpression(
            HandBuiltModel.Node(), receiver, new Property("IsStr", method.ReturnType, default), block.CarrierName, method.ReturnType)
        { Block = block };

        Assert.Equal([(open, Unknown)], HeldUnions.Conversions(CloneFragments.Call(method, receiver, 0)));
        Assert.Equal([(open, Unknown)], HeldUnions.Conversions(property));
    }

    private static ExtensionBlock Block()
    {
        return new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "UnknownExtensions",
            ResolvedReceiverType = Unknown,
            Receiver = new LocalVariable("self", Unknown) { IsReceiver = true },
        };
    }

    private ForEachStatement Loop(IMistType variable, IMistType element)
    {
        var items = model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [element]);
        return new ForEachStatement(new LocalVariable("x", variable), Local("items", items), HandBuiltModel.Block());
    }

    private UnionType Union()
    {
        return new UnionType([model.Type("Int32"), model.Type("String")]);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private static string Emit(object node)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        if(node is Expression expression)
        {
            writer.Append(BodyEmitter.Render(expression, diagnostics));
        }
        else
        {
            BodyEmitter.EmitStatement((Statement)node, writer, diagnostics);
        }

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }
}