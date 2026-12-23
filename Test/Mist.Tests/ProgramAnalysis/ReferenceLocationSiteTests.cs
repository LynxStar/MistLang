using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReferenceLocationSiteTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData("ref-local", "Cannot take a reference to the result of 'Abs': it is not a storage location, so it cannot be bound to ref local 'slot'.")]
    [InlineData("readonly-ref-local", "Cannot take a reference to property 'Count': it is not a storage location, so it cannot be bound to ref local 'view'.")]
    [InlineData("ref-return", "Cannot take a reference to a literal: it is not a storage location, so it cannot be returned by ref.")]
    [InlineData("ref-argument", "Cannot take a reference to the result of 'Abs': it is not a storage location, so it cannot be passed as a ref argument.")]
    [InlineData("out-argument", "Cannot take a reference to a literal: it is not a storage location, so it cannot be passed as an out argument.")]
    [InlineData("in-argument", "Cannot take a reference to the result of 'Abs': it is not a storage location, so it cannot be passed by reference to an in parameter.")]
    public void AReferenceToAValueIsRefusedWhereItIsTaken(string shape, string message)
    {
        var integer = Integer;
        object root = shape switch
        {
            "ref-local" => new LocalDeclarationStatement(new LocalVariable("slot", integer) { IsRef = true }, Abs(37)),
            "readonly-ref-local" => new LocalDeclarationStatement(
                new LocalVariable("view", integer) { IsRef = true, IsReadonly = true },
                new PropertyReferenceExpression(HandBuiltModel.Node(37), new Property("Count", integer, default))),
            "ref-return" => new ReturnStatement(HandBuiltModel.Literal(integer, 5L, 37), integer, isRef: true),
            "ref-argument" => Passing(Abs(37), ByRefDirection.Ref),
            "out-argument" => Passing(HandBuiltModel.Literal(integer, 5L, 37), ByRefDirection.Out),
            _ => Passing(Abs(37), ByRefDirection.In),
        };

        var diagnostic = Assert.Single(model.Analyze(new PositionAnalyzer(), root));
        Assert.Equal("MIST0209", diagnostic.Number.Value);
        Assert.StartsWith(message, diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData("ref-local-of-a-local")]
    [InlineData("ref-local-of-an-array-element")]
    [InlineData("ref-argument-of-a-local")]
    [InlineData("value-local-of-a-call")]
    public void AReferenceToStorageOrAPlainValueLocalIsAdmitted(string shape)
    {
        var integer = Integer;
        var array = model.Interner.GetOrCreateConstructedType(model.Type(WellKnownTypes.Array.Name), [integer, UnknownType.Instance]);
        object root = shape switch
        {
            "ref-local-of-a-local" => new LocalDeclarationStatement(new LocalVariable("alias", integer) { IsRef = true }, Local("n")),
            "ref-local-of-an-array-element" => new LocalDeclarationStatement(
                new LocalVariable("alias", integer) { IsRef = true },
                new IndexExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(array), HandBuiltModel.Literal(integer, 1L), integer)),
            "ref-argument-of-a-local" => Passing(Local("n"), ByRefDirection.Ref),
            _ => new LocalDeclarationStatement(new LocalVariable("copy", integer), Abs()),
        };

        Assert.Empty(model.Analyze(new PositionAnalyzer(), root));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOwnedTemporaryCanBeLentToAReadonlyRefParameter(bool construct)
    {
        var owned = HandBuiltModel.OwnedClass("Session");
        owned.FieldsList.Add(new Field("Id", Integer, OwnershipKind.Unrestricted, default) { DeclaringType = owned });
        Expression temporary = construct
            ? new NewExpression(HandBuiltModel.Node(), owned, [], null, [], null)
            : new InvocationExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(Integer), [], owned,
                new Method("Make", owned, [], new MemberModifiers { IsOwned = true }), null);
        var parameter = new Parameter("session", owned, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In));
        var call = new InvocationExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(Integer), [temporary], Integer,
            new Method("Read", Integer, [parameter], default), null);

        Assert.Empty(model.Analyze(new PositionAnalyzer(), call));
    }

    [Fact]
    public void AnOwnedPropertyIsNotAnAdmittedReadonlyRefTemporary()
    {
        var owned = HandBuiltModel.OwnedClass("Session");
        owned.FieldsList.Add(new Field("Id", Integer, OwnershipKind.Unrestricted, default) { DeclaringType = owned });
        var value = new PropertyReferenceExpression(HandBuiltModel.Node(), new Property("Current", owned, default));
        var parameter = new Parameter("session", owned, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In));
        var call = new InvocationExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(Integer), [value], Integer,
            new Method("Read", Integer, [parameter], default), null);

        var refusal = Assert.Single(model.Analyze(new PositionAnalyzer(), call));
        Assert.Equal("MIST0209", refusal.Number.Value);
    }

    [Theory]
    [InlineData("temporary", ByRefDirection.Ref, "MIST0209")]
    [InlineData("conditional", ByRefDirection.Ref, "MIST0209")]
    [InlineData("readonly-field", ByRefDirection.Ref, "MIST0262")]
    [InlineData("readonly-static-field", ByRefDirection.Ref, "MIST0262")]
    [InlineData("readonly-reference", ByRefDirection.Ref, "MIST0208")]
    [InlineData("readonly-local", ByRefDirection.Ref, null)]
    [InlineData("readonly-parameter", ByRefDirection.Ref, null)]
    [InlineData("constructed-readonly-field", ByRefDirection.Ref, null)]
    [InlineData("writable-reference", ByRefDirection.Ref, null)]
    [InlineData("local", ByRefDirection.Ref, null)]
    [InlineData("selection", ByRefDirection.Ref, null)]
    [InlineData("selection-of-a-temporary", ByRefDirection.Ref, "MIST0209")]
    [InlineData("temporary", ByRefDirection.In, null)]
    [InlineData("readonly-field", ByRefDirection.In, null)]
    [InlineData("temporary", ByRefDirection.None, null)]
    [InlineData("readonly-field", ByRefDirection.None, null)]
    [InlineData("temporary", ByRefDirection.Ref, "MIST0209", "copyable-owned")]
    [InlineData("conditional", ByRefDirection.Ref, "MIST0209", "copyable-owned")]
    [InlineData("readonly-field", ByRefDirection.Ref, "MIST0262", "copyable-owned")]
    [InlineData("readonly-reference", ByRefDirection.Ref, "MIST0208", "copyable-owned")]
    [InlineData("readonly-local", ByRefDirection.Ref, null, "copyable-owned")]
    [InlineData("constructed-readonly-field", ByRefDirection.Ref, null, "copyable-owned")]
    [InlineData("local", ByRefDirection.Ref, null, "copyable-owned")]
    [InlineData("temporary", ByRefDirection.Ref, null, "owned")]
    [InlineData("readonly-field", ByRefDirection.Ref, null, "owned")]
    public void AClrExtensionWritesOnlyAReceiverThatIsWritableStorage(string shape, ByRefDirection direction, string? expected, string kind = "plain")
    {
        var frames = new FrameFragments();
        var point = kind == "plain" ? frames.Point : HandBuiltModel.OwnedStruct("Count");
        if(kind == "owned")
        {
            point.MethodsList.Add(new Method("Drop", frames.Model.Type("Void"), [], default) { DeclaringType = point });
        }

        var holder = HandBuiltModel.Class("Holder");
        var isStatic = shape == "readonly-static-field";
        var field = new Field("Fixed", point, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true, IsStatic = isStatic }) { DeclaringType = holder };
        var readonlyParameter = new Parameter("p", point, new ParameterModifier(true, false, OwnershipKind.Unrestricted));
        var make = new Method("Make", point, [], new MemberModifiers { IsStatic = true });
        var share = new Method("Share", point, [], new MemberModifiers { IsStatic = true, IsRef = true, ReturnsReadonlyRef = shape == "readonly-reference" });
        Expression receiver = shape switch
        {
            "temporary" => FrameFragments.Call(make, null, 37),
            "conditional" or "local" => FrameFragments.Ref(new LocalVariable("c", point), 37),
            "readonly-local" => FrameFragments.Ref(new LocalVariable("c", point) { IsReadonly = true }, 37),
            "readonly-parameter" => FrameFragments.Ref(new LocalVariable("p", point) { IsReadonly = true, Parameter = readonlyParameter }, 37),
            "selection" => FrameFragments.Select(FrameFragments.Ref(new LocalVariable("c", point), 37)),
            "selection-of-a-temporary" => new SwitchExpression(HandBuiltModel.Node(37), HandBuiltModel.Literal(point),
                FrameFragments.Select(FrameFragments.Call(make, null, 0)).Arms, point),
            "readonly-reference" or "writable-reference" => FrameFragments.Call(share, null, 37),
            _ => new FieldReferenceExpression(HandBuiltModel.Node(37), field),
        };
        var slot = frames.ClrExtension(direction);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, slot.Name, slot.ReturnType, isConditional: shape == "conditional");
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [], slot.ReturnType, slot, []);
        object member = shape == "constructed-readonly-field"
            ? new Constructor("Holder", holder, [], default) { DeclaringType = holder }
            : new Method("Use", frames.Integer, [], default) { DeclaringType = holder };

        var findings = frames.Model.Analyze(new PositionAnalyzer(), call, member: member);

        Assert.Equal(expected is null ? [] : [(expected, 38)], findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)));
    }

    private IMistType Integer => model.Type("Int32");

    private InvocationExpression Abs(int offset = 0)
    {
        var method = new Method("Abs", Integer, [], default);
        return new InvocationExpression(HandBuiltModel.Node(offset), HandBuiltModel.Literal(Integer), [], Integer, method, null);
    }

    private LocalReferenceExpression Local(string name)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, Integer));
    }

    private InvocationExpression Passing(Expression argument, ByRefDirection direction)
    {
        var location = new Parameter("location", Integer, new ParameterModifier(direction == ByRefDirection.In, true, OwnershipKind.Unrestricted, direction));
        var method = new Method("Exchange", Integer, [location], default);
        return new InvocationExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(Integer), [argument], Integer, method, null);
    }
}