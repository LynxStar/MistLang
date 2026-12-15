using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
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
public sealed class ReadonlyReferenceSiteTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData("ref-local", "'ItemRef' is a readonly reference, so it cannot be bound to ref local 'slot'.")]
    [InlineData("assignment", "'ItemRef' is a readonly reference, so it cannot be assigned to.")]
    [InlineData("ref-return", "'view' is a readonly reference, so it cannot be returned by ref.")]
    [InlineData("ref-argument", "'ItemRef' is a readonly reference, so it cannot be passed as a ref argument.")]
    [InlineData("out-argument", "'ItemRef' is a readonly reference, so it cannot be passed as an out argument.")]
    [InlineData("constructor-argument", "'ItemRef' is a readonly reference, so it cannot be passed as a ref argument.")]
    public void AWritableReferenceTakenThroughAReadonlyOneIsRefusedWhereItIsTaken(string shape, string message)
    {
        var integer = Integer;
        object root = shape switch
        {
            "ref-local" => new LocalDeclarationStatement(new LocalVariable("slot", integer) { IsRef = true }, ItemRef(37)),
            "assignment" => new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(37), ItemRef(), HandBuiltModel.Literal(integer, 5L), integer)),
            "ref-return" => new ReturnStatement(View(37), integer, isRef: true),
            "ref-argument" => Passing(ItemRef(37), ByRefDirection.Ref),
            "out-argument" => Passing(ItemRef(37), ByRefDirection.Out),
            _ => new NewExpression(HandBuiltModel.Node(), integer, [ItemRef(37)],
                new Constructor("Holder", integer, [RefParameter(ByRefDirection.Ref)], default), [], null),
        };

        var diagnostic = Assert.Single(model.Analyze(new PositionAnalyzer(), root));
        Assert.Equal("MIST0208", diagnostic.Number.Value);
        Assert.StartsWith(message, diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData("readonly-ref-local")]
    [InlineData("value-local")]
    [InlineData("in-argument")]
    [InlineData("writable-ref-call")]
    public void ReadingOrHoldingItReadonlyIsAdmitted(string shape)
    {
        var integer = Integer;
        object root = shape switch
        {
            "readonly-ref-local" => new LocalDeclarationStatement(new LocalVariable("view", integer) { IsRef = true, IsReadonly = true }, ItemRef()),
            "value-local" => new LocalDeclarationStatement(new LocalVariable("copy", integer), ItemRef()),
            "in-argument" => Passing(ItemRef(), ByRefDirection.In),
            _ => new LocalDeclarationStatement(
                new LocalVariable("slot", integer) { IsRef = true },
                Call(new Method("GetValueRefOrNullRef", integer, [], new MemberModifiers { IsRef = true }), [])),
        };

        Assert.Empty(model.Analyze(new PositionAnalyzer(), root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadonlyExtensionResultRejectsAWritableRefBinding(bool readonlyLocal)
    {
        var owner = HandBuiltModel.Class("Box");
        var block = new ExtensionBlock("self", owner.NamespaceName, owner.Scope, null) { ResolvedReceiverType = owner };
        var method = new Method("Cell", Integer, [], new MemberModifiers { IsRef = true, ReturnsReadonlyRef = true }) { DeclaringBlock = block };
        var node = HandBuiltModel.Node(37);
        var receiver = new LocalReferenceExpression(node, new LocalVariable("box", owner));
        var group = new MethodGroupExpression(node, receiver, method.Name, [method], null);
        var call = new InvocationExpression(node, group, [], Integer, method, []);
        var root = new LocalDeclarationStatement(new LocalVariable("cell", Integer) { IsRef = true, IsReadonly = readonlyLocal }, call);

        var findings = model.Analyze(new PositionAnalyzer(), root);

        if(readonlyLocal)
        {
            Assert.Empty(findings);
        }
        else
        {
            var diagnostic = Assert.Single(findings);
            Assert.Equal("MIST0208", diagnostic.Number.Value);
            Assert.Equal(38, diagnostic.Position().Start.Column);
        }
    }

    [Theory]
    [InlineData(false, "MIST0262")]
    [InlineData(true, null)]
    public void AReturnFromReadonlyStorageGrantsOnlyTheAccessInItsSignature(bool readonlyRef, string? expected)
    {
        var owner = HandBuiltModel.Class("Holder");
        var field = new Field("Value", Integer, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = owner };
        var source = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var method = Returning(source, readonlyRef);

        var findings = model.Analyze(new PositionAnalyzer(), method.Body, member: method);

        if(expected is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(expected, Assert.Single(findings).Number.Value);
        }
    }

    [Fact]
    public void AReadonlyRefReturnStillNeedsAnAddressableLocation()
    {
        var tuple = new TupleType([Integer, Integer]);
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [HandBuiltModel.Literal(Integer, 1L), HandBuiltModel.Literal(Integer, 2L)], [null, null], tuple);
        var method = Returning(OwnedSlotFragments.Access(literal, tuple.PositionalFields[0]), readonlyRef: true);

        var refused = Assert.Single(model.Analyze(new PositionAnalyzer(), method.Body, member: method));

        Assert.Equal("MIST0209", refused.Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachReturnUsesTheSignatureOfItsOwnFunction(bool outerReadonly)
    {
        var inner = Returning(View(37), readonlyRef: !outerReadonly);
        var outer = Returning(View(17), outerReadonly, new LocalFunctionStatement(inner, []));

        var refused = Assert.Single(model.Analyze(new PositionAnalyzer(), outer.Body, member: outer));

        Assert.Equal("MIST0208", refused.Number.Value);
        Assert.Equal(outerReadonly ? 38 : 18, refused.Position().Start.Column);
    }

    private Method Returning(Expression location, bool readonlyRef, params Statement[] beforeReturn)
    {
        return new Method("Read", Integer, [], new MemberModifiers { IsRef = true, ReturnsReadonlyRef = readonlyRef })
        {
            Body = HandBuiltModel.Block([.. beforeReturn, new ReturnStatement(location, Integer, isRef: true)]),
        };
    }

    [Fact]
    public void AssigningThroughAReadonlyRefLocalIsTheReassignmentRulesComplaintAlone()
    {
        var assignment = new AssignmentExpression(HandBuiltModel.Node(37), View(), HandBuiltModel.Literal(Integer, 5L), Integer);

        var diagnostic = Assert.Single(model.Analyze(new PositionAnalyzer(), new ExpressionStatement(assignment)));
        Assert.Equal(ProgramAnalysisDiagnostics.ReadonlyVariableReassigned.Number, diagnostic.Number);
    }

    private IMistType Integer => model.Type("Int32");

    private InvocationExpression ItemRef(int offset = 0)
    {
        return Call(new Method("ItemRef", Integer, [], new MemberModifiers { IsRef = true, ReturnsReadonlyRef = true }), [], offset);
    }

    private LocalReferenceExpression View(int offset = 0)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(offset), new LocalVariable("view", Integer) { IsRef = true, IsReadonly = true });
    }

    private InvocationExpression Passing(Expression argument, ByRefDirection direction)
    {
        return Call(new Method("Exchange", Integer, [RefParameter(direction)], default), [argument]);
    }

    private Parameter RefParameter(ByRefDirection direction)
    {
        return new Parameter("location", Integer, new ParameterModifier(direction == ByRefDirection.In, true, OwnershipKind.Unrestricted, direction));
    }

    private InvocationExpression Call(Method method, IReadOnlyList<Expression> arguments, int offset = 0)
    {
        return new InvocationExpression(HandBuiltModel.Node(offset), HandBuiltModel.Literal(Integer), arguments, method.ReturnType, method, null);
    }
}