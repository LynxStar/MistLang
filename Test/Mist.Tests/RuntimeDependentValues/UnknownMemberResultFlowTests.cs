using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class UnknownMemberResultFlowTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType ring;
    private readonly LocalVariable n;

    public UnknownMemberResultFlowTests()
    {
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.ZeroOrPositive);
        n = new LocalVariable("n", slots.ZeroOrPositive);
    }

    [Theory]
    [InlineData("method", false, false)]
    [InlineData("method", true, false)]
    [InlineData("method", true, true)]
    [InlineData("property", true, false)]
    [InlineData("generic method", true, false)]
    [InlineData("closing", true, false)]
    public void AVarKeepsTheEvaluatedReceiversSlotAcrossAGuard(string shape, bool viaAbstract, bool inherited)
    {
        var (receiver, declaring) = Receiver(viaAbstract, inherited);
        var result = Result(receiver, declaring, shape);
        var a = new LocalVariable("a", result.Type);

        Assert.Empty(Analyze(HandBuiltSlots.Declare(a, result), Guard(receiver, Pair(a, shape))));
    }

    [Theory]
    [InlineData("unguarded")]
    [InlineData("write result")]
    [InlineData("write receiver")]
    public void AVarCannotSupplyAnEqualityAfterItsEvidenceIsLost(string change)
    {
        var (receiver, declaring) = Receiver(viaAbstract: true, inherited: true);
        var result = Result(receiver, declaring, "method");
        var a = new LocalVariable("a", result.Type);
        var b = new LocalVariable("b", result.Type);
        var other = new LocalVariable("other", receiver.Type);
        var verify = Pair(a, "method");
        var body = new List<Statement> { HandBuiltSlots.Declare(a, result) };
        if(change == "write result")
        {
            body.Add(Write(a, b));
        }
        else if(change == "write receiver")
        {
            body.Add(Write(receiver, other));
        }

        body.Add(change == "unguarded" ? verify : Guard(receiver, verify));

        Assert.Equal("MIST0626", Assert.Single(Analyze([.. body])).Number.Value);
    }

    private (LocalVariable Receiver, MemberType Declaring) Receiver(bool viaAbstract, bool inherited)
    {
        var declaring = HandBuiltSlots.Generic(viaAbstract
            ? new AbstractType("IMake<>", "Probe", new Scope(null), null, null)
            : HandBuiltModel.Class("Maker<>"), "N", slots.ZeroOrPositive);
        var receiver = declaring;
        if(inherited)
        {
            receiver = HandBuiltSlots.Generic(new AbstractType("IMore<>", "Probe", new Scope(null), null, null), "M", slots.ZeroOrPositive);
            receiver.BaseAbstractTypes.Add(slots.Closed(declaring, receiver.TypeParametersList[0]));
        }

        return (new LocalVariable("m", slots.Closed(receiver, UnknownType.Instance)), declaring);
    }

    private Expression Result(LocalVariable receiver, MemberType declaring, string shape)
    {
        var slot = declaring.TypeParametersList[0];
        var unknown = new UnknownValueType(slots.Int);
        var (open, closed) = shape == "closing"
            ? (slots.Closed(ring, slot), slots.Closed(ring, unknown))
            : (slots.ArrayOf(slot), slots.ArrayOf(unknown));
        var node = HandBuiltModel.Node();
        var instance = HandBuiltRefinements.Read(receiver);
        if(shape == "property")
        {
            var property = new Property("Items", open, new MemberModifiers()) { DeclaringType = declaring };
            return new MemberAccessExpression(node, instance, property.Name, closed, member: new PropertyResult(property, declaring, []));
        }

        var method = new Method("Make", open, [], new MemberModifiers()) { DeclaringType = declaring };
        if(shape == "generic method")
        {
            method.TypeParametersList.Add(new TypeParameter("T", 0, new Scope(null), null) { DeclaringMethod = method });
        }

        var access = new MemberAccessExpression(node, instance, method.Name, closed, shape == "generic method" ? [slots.Int] : []);
        return new InvocationExpression(node, access, [], closed, method, []);
    }

    private Statement Guard(LocalVariable receiver, Statement consequence)
    {
        var slot = ((MemberType)((ConstructedType)receiver.Type).Definition).TypeParametersList[0];
        var read = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(receiver), slot.Name, slots.Int, member: new TypeResult(slot));
        return HandBuiltRefinements.If(slots.Refinements.Binary(HandBuiltRefinements.Read(n), BinaryOperatorKind.Equal, read), consequence);
    }

    private ExpressionStatement Pair(LocalVariable first, string shape)
    {
        var node = HandBuiltModel.Node();
        var reference = HandBuiltRefinements.Read(first);
        var (definition, ordinal) = shape == "closing" ? (ring, 0) : (slots.Array, 1);
        var slot = definition.TypeParametersList[ordinal];
        var read = new MemberAccessExpression(node, reference, slot.Name, slots.Int, member: new TypeResult(slot));
        var inferred = new SlotCapture($"a.{slot.Name}", slots.ZeroOrPositive, slots.Int, read, 1);
        var size = slots.Capture(n);
        var next = shape == "closing"
            ? (Expression)new NewExpression(node, slots.Closed(ring, size.Value), [], null, [], null) { Captures = [size] }
            : slots.Create(size);
        var parameter = slots.Dependent("K");
        var open = shape == "closing" ? slots.Closed(ring, parameter) : slots.ArrayOf(parameter);
        var closed = shape == "closing" ? slots.Closed(ring, inferred.Value) : slots.ArrayOf(inferred.Value);
        var noValue = slots.Refinements.Built.Type("Void");
        var pair = new Method("Pair", noValue, [new Parameter("x", open), new Parameter("y", open)], new MemberModifiers { IsStatic = true });
        parameter.DeclaringMethod = pair;
        pair.TypeParametersList.Add(parameter);
        var callee = new MethodReferenceExpression(node, pair, [inferred.Value]);
        return HandBuiltRefinements.Evaluate(new InvocationExpression(node, callee, [reference, next], noValue, pair, [closed, closed]) { Captures = [inferred] });
    }

    private static Statement Write(LocalVariable target, LocalVariable value)
    {
        return HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(HandBuiltRefinements.Read(target), HandBuiltRefinements.Read(value)));
    }

    private IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
    {
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements));
    }
}