using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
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
    private readonly MemberType box;
    private readonly LocalVariable n;

    public UnknownMemberResultFlowTests()
    {
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.ZeroOrPositive);
        box = HandBuiltSlots.Generic(new AbstractType("IBox<>", "Probe", new Scope(null), null, null), "K", slots.ZeroOrPositive);
        n = new LocalVariable("n", slots.ZeroOrPositive);
    }

    [Theory]
    [InlineData("method", false, false)]
    [InlineData("method", true, false)]
    [InlineData("method", true, true)]
    [InlineData("property", true, false)]
    [InlineData("generic method", true, false)]
    [InlineData("closing", true, false)]
    [InlineData("abstract closing", false, false)]
    [InlineData("abstract closing", true, false)]
    [InlineData("abstract closing", true, true)]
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

    [Theory]
    [InlineData("result", false, true)]
    [InlineData("result", false, false)]
    [InlineData("result", true, true)]
    [InlineData("result", true, false)]
    [InlineData("argument", false, true)]
    [InlineData("argument", false, false)]
    [InlineData("argument", true, true)]
    [InlineData("argument", true, false)]
    public void ACallThroughOneOfTwoClosingsIsProvenByItsSelectedSlotOnly(string site, bool viaMiddle, bool guardSelected)
    {
        var root = HandBuiltSlots.Generic(new AbstractType("IBase<>", "Probe", new Scope(null), null, null), "N", slots.ZeroOrPositive);
        var middle = HandBuiltSlots.Generic(new AbstractType("IMiddle<>", "Probe", new Scope(null), null, null), "M", slots.ZeroOrPositive);
        var leaf = HandBuiltSlots.Generic(new AbstractType("ILeaf<>", "Probe", new Scope(null), null, null), "A", slots.ZeroOrPositive);
        var first = leaf.TypeParametersList[0];
        var second = new TypeParameter("B", 1, leaf.Scope, leaf) { IsDependent = true, Domain = slots.ZeroOrPositive };
        leaf.TypeParametersList.Add(second);
        var inherited = slots.Closed(root, middle.TypeParametersList[0]);
        var nearer = slots.Closed(middle, second);
        var direct = slots.Closed(root, first);
        middle.BaseAbstractTypes.Add(inherited);
        leaf.BaseAbstractTypes.Add(nearer);
        leaf.BaseAbstractTypes.Add(direct);
        var receiver = new LocalVariable("m", slots.Closed(leaf, UnknownType.Instance, UnknownType.Instance));
        IReadOnlyList<ConstructedType> path = viaMiddle ? [nearer, inherited] : [direct];
        var guarded = viaMiddle == guardSelected ? second : first;
        var result = Result(receiver, root, "method", path);
        var a = new LocalVariable("a", result.Type);
        Statement[] body = site == "result"
            ? [HandBuiltSlots.Declare(a, result), Guard(receiver, Pair(a, "method"), guarded)]
            : [Guard(receiver, Take(receiver, root, path), guarded)];

        var found = Analyze(body);

        if(guardSelected)
        {
            Assert.Empty(found);
        }
        else
        {
            Assert.Equal("MIST0626", Assert.Single(found).Number.Value);
        }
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

    private MemberType? Holding(string shape)
    {
        return shape switch
        {
            "closing" => ring,
            "abstract closing" => box,
            _ => null,
        };
    }

    private ConstructedType Typed(MemberType? holding, IMistType slot)
    {
        return holding is null ? slots.ArrayOf(slot) : slots.Closed(holding, slot);
    }

    private ExpressionStatement Take(LocalVariable receiver, MemberType declaring, IReadOnlyList<ConstructedType> path)
    {
        var node = HandBuiltModel.Node();
        var noValue = slots.Refinements.Built.Type("Void");
        var method = new Method("Take", noValue, [new Parameter("a", slots.ArrayOf(declaring.TypeParametersList[0]))], new MemberModifiers()) { DeclaringType = declaring };
        var paths = new Dictionary<Method, IReadOnlyList<ConstructedType>> { [method] = path };
        var access = new MemberAccessExpression(node, HandBuiltRefinements.Read(receiver), method.Name, noValue, member: new MethodGroupResult([method], paths));
        var call = new InvocationExpression(node, access, [slots.Create(slots.Capture(n))], noValue, method, [slots.ArrayOf(new UnknownValueType(slots.Int))]);
        return HandBuiltRefinements.Evaluate(call);
    }

    private Expression Result(LocalVariable receiver, MemberType declaring, string shape, IReadOnlyList<ConstructedType>? path = null)
    {
        var slot = declaring.TypeParametersList[0];
        var unknown = new UnknownValueType(slots.Int);
        var (open, closed) = (Typed(Holding(shape), slot), Typed(Holding(shape), unknown));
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

        var paths = path is null ? null : new MethodGroupResult([method], new Dictionary<Method, IReadOnlyList<ConstructedType>> { [method] = path });
        var access = new MemberAccessExpression(node, instance, method.Name, closed, shape == "generic method" ? [slots.Int] : [], member: paths);
        return new InvocationExpression(node, access, [], closed, method, []);
    }

    private Statement Guard(LocalVariable receiver, Statement consequence, TypeParameter? guarded = null)
    {
        var slot = guarded ?? ((MemberType)((ConstructedType)receiver.Type).Definition).TypeParametersList[0];
        var read = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(receiver), slot.Name, slots.Int, member: new TypeResult(slot));
        return HandBuiltRefinements.If(slots.Refinements.Binary(HandBuiltRefinements.Read(n), BinaryOperatorKind.Equal, read), consequence);
    }

    private ExpressionStatement Pair(LocalVariable first, string shape)
    {
        var node = HandBuiltModel.Node();
        var reference = HandBuiltRefinements.Read(first);
        var holding = Holding(shape);
        var paired = shape == "closing" ? ring : null;
        var (definition, ordinal) = holding is null ? (slots.Array, 1) : (holding, 0);
        var slot = definition.TypeParametersList[ordinal];
        var read = new MemberAccessExpression(node, reference, slot.Name, slots.Int, member: new TypeResult(slot));
        var inferred = new SlotCapture($"a.{slot.Name}", slots.ZeroOrPositive, slots.Int, read, 1);
        var size = slots.Capture(n);
        var next = shape == "closing"
            ? (Expression)new NewExpression(node, slots.Closed(ring, size.Value), [], null, [], null) { Captures = [size] }
            : slots.Create(size);
        var parameter = slots.Dependent("K");
        var noValue = slots.Refinements.Built.Type("Void");
        var pair = new Method("Pair", noValue, [new Parameter("x", Typed(holding, parameter)), new Parameter("y", Typed(paired, parameter))], new MemberModifiers { IsStatic = true });
        parameter.DeclaringMethod = pair;
        pair.TypeParametersList.Add(parameter);
        var callee = new MethodReferenceExpression(node, pair, [inferred.Value]);
        return HandBuiltRefinements.Evaluate(new InvocationExpression(node, callee, [reference, next], noValue, pair, [Typed(holding, inferred.Value), Typed(paired, inferred.Value)]) { Captures = [inferred] });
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