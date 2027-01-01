using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Emitter.Steps;

[Trait("Tier", "1")]
public sealed class RuntimeValueTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType owner = Class("Reader");
    private readonly ClassType integer;
    private readonly ClassType array;
    private readonly TypeParameter slot;
    private readonly Method read;

    public RuntimeValueTests()
    {
        integer = model.Type("Int32");
        array = model.Type("Array<,>");
        slot = new TypeParameter("N", 0, new(null), owner) { IsDependent = true, Domain = integer };
        read = new Method("Read", integer, [new Parameter("data", ArrayOf(slot))], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Body = Block(new ReturnStatement(new TypeReferenceExpression(Node(), slot), integer)),
        };
        read.TypeParametersList.Add(slot);
    }

    private ConstructedType ArrayOf(IMistType length)
    {
        return new ConstructedType(array, [integer, length]);
    }

    private LoweredBody Lower(Method method, TypeSubstitution closing)
    {
        return BodyLowering.Lower(TestRequests.Create(method, method.Body!, closing, LifetimePlan.Empty, new([]),
            model.Type("Boolean"), integer));
    }

    [Fact]
    public void OnlyARuntimeClosingExtendsTheDeclaredSignature()
    {
        var unknown = new UnknownValueType(integer);
        var runtime = new MethodKey(read, owner, [unknown]).Close();
        var known = new MethodKey(read, owner, [new LiftedType(integer, 7L)]).Close();

        Assert.True(runtime.Parameters is [ConstructedType, var extra] && extra == integer);
        Assert.Same(unknown, Assert.IsType<ConstructedType>(runtime.Parameters[0]).TypeArguments[1]);
        _ = Assert.Single(known.Parameters);
    }

    [Fact]
    public void TheBodyReadsTheParameterThatItsClosingAdds()
    {
        var body = Lower(read, TypeSubstitution.Empty.With(slot, new UnknownValueType(integer)));

        var result = Assert.IsType<Return>(Assert.Single(body.Block.Statements));
        Assert.Same(body.Parameters[1], Assert.IsType<LocalValue>(result.Value).Local);
        Assert.Same(slot, body.Parameters[1].Origin);
    }

    [Fact]
    public void AValueParameterIsReadAheadOfALaterCallWithoutACopy()
    {
        var risky = new Method("Risky", integer, [], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        var later = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), risky), [], integer, risky, []);
        var pair = new TupleType([integer, integer]);
        var both = new Method("Both", pair, [new Parameter("data", ArrayOf(slot))], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Body = Block(new ReturnStatement(new TupleLiteralExpression(Node(), [new TypeReferenceExpression(Node(), slot), later], [null, null], pair), pair)),
        };
        both.TypeParametersList.Add(slot);

        var body = Lower(both, TypeSubstitution.Empty.With(slot, new UnknownValueType(integer)));

        Assert.Equal(LoweredLocalKind.ValueParameter, body.Parameters[1].Kind);
        Assert.True(body.Block.Statements is [Declare { Initial: Call }, Declare { Initial: Construct { Arguments: [{ Value: LocalValue first }, _] } }, Return]
            && first.Local == body.Parameters[1]);
    }

    [Fact]
    public void AConstantClosingNeedsNoStorage()
    {
        var body = Lower(read, TypeSubstitution.Empty.With(slot, new LiftedType(integer, 7L)));

        _ = Assert.Single(body.Parameters);
        var result = Assert.IsType<Return>(Assert.Single(body.Block.Statements));
        Assert.Equal(7L, Assert.IsType<Constant>(result.Value).Value);
    }

    [Fact]
    public void TheCarrierIsCalledOnceAndItsLengthTravelsWithIt()
    {
        var data = ArrayOf(new UnknownValueType(integer));
        var make = new Method("Make", data, [], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        var carrier = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), make), [], data, make, []);
        var length = new TypeParameter("Length", 1, new(null), array) { IsDependent = true, Domain = integer };
        var access = new MemberAccessExpression(Node(), carrier, "Length", integer, member: new TypeResult(length));
        var capture = new SlotCapture("length", integer, integer, access, 1);
        var reference = new MethodReferenceExpression(Node(), read, [capture.Value]);
        var call = new InvocationExpression(Node(), reference, [carrier], integer, read, [ArrayOf(capture.Value)]) { Captures = [capture] };
        var caller = new Method("Caller", integer, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Body = Block(new ReturnStatement(call, integer)),
        };

        var steps = Lower(caller, TypeSubstitution.Empty).Block.Statements;

        Assert.True(steps is [Declare { Initial: Call }, Declare { Initial: ArrayLength }, Declare { Initial: Call }, Return]);
        var first = (Declare)steps[0];
        var second = (Declare)steps[1];
        var passed = Assert.IsType<Call>(((Declare)steps[2]).Initial);
        Assert.Same(first.Local, Assert.IsType<LocalValue>(Assert.IsType<ArrayLength>(second.Initial).Array).Local);
        Assert.Same(first.Local, Assert.IsType<LocalValue>(passed.Arguments[0].Value).Local);
        Assert.Same(second.Local, Assert.IsType<LocalValue>(passed.Arguments[1].Value).Local);
        _ = Assert.IsType<UnknownValueType>(Assert.Single(passed.Target.Arguments));
    }

    [Fact]
    public void ACarrierNamedByALocalIsReadFromTheCopyTakenThereBeforeTheNextArgumentRuns()
    {
        var held = new Parameter("held", ArrayOf(new UnknownValueType(integer)));
        var size = new TypeParameter("N", 0, new(null), owner) { IsDependent = true, Domain = integer };
        var keep = new Method("Keep", integer, [new Parameter("data", ArrayOf(size)), new Parameter("after", integer)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
        };
        keep.TypeParametersList.Add(size);
        var later = new Method("Later", integer, [], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        var carrier = new LocalReferenceExpression(Node(), new LocalVariable(held.Name, held.Type) { Parameter = held });
        var next = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), later), [], integer, later, []);
        var length = new TypeParameter("Length", 1, new(null), array) { IsDependent = true, Domain = integer };
        var access = new MemberAccessExpression(Node(), carrier, "Length", integer, member: new TypeResult(length));
        var capture = new SlotCapture("length", integer, integer, access, 1);
        var reference = new MethodReferenceExpression(Node(), keep, [capture.Value]);
        var call = new InvocationExpression(Node(), reference, [carrier, next], integer, keep, [ArrayOf(capture.Value), integer]) { Captures = [capture] };
        var caller = new Method("Caller", integer, [held], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Body = Block(new ReturnStatement(call, integer)),
        };

        var steps = Lower(caller, TypeSubstitution.Empty).Block.Statements;

        Assert.True(steps is [Declare { Initial: Copy { Value: LocalValue source }, Local: var saved },
            Declare { Initial: ArrayLength { Array: LocalValue measured }, Local: var read }, Declare { Initial: Call { Target.Declaration: var ran } },
            Declare { Initial: Call { Arguments: [{ Value: LocalValue first }, _, { Value: LocalValue last }] } }, Return]
            && source.Local.Origin == held && measured.Local == saved && ran == later && first.Local == saved && last.Local == read);
    }

    [Fact]
    public void AMethodGroupPassesItsArgumentsAtTheClosedParameterTypes()
    {
        var window = Class("Window<>");
        var size = new TypeParameter("N", 0, new(null), window) { IsDependent = true, Domain = integer };
        window.TypeParametersList.Add(size);
        var accept = new Method("Accept", integer, [new Parameter("value", ArrayOf(size))], default) { DeclaringType = window };
        window.MethodsList.Add(accept);
        var five = new LiftedType(integer, 5L);
        var held = new Parameter("held", new ConstructedType(window, [five]));
        var type = new FunctionType([ArrayOf(five)], integer);
        var receiver = new LocalReferenceExpression(Node(), new LocalVariable(held.Name, held.Type) { Parameter = held });
        var group = new FunctionReferenceExpression(Node(), receiver, accept, type);
        var caller = new Method("Caller", type, [held], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Body = Block(new ReturnStatement(group, type)),
        };

        var steps = Lower(caller, TypeSubstitution.Empty).Block.Statements;

        var made = Assert.Single(steps.OfType<Declare>().Select(step => step.Initial).OfType<MakeFunction>());
        var call = Assert.IsType<Call>(Assert.IsType<Declare>(made.Function.Block.Statements[0]).Initial);
        Assert.Same(five, Assert.IsType<ConstructedType>(Assert.Single(call.Arguments).Slot).TypeArguments[1]);
    }

    [Fact]
    public void TwoCaptureSitesShareOneKeyAndALiteralHasItsOwn()
    {
        var values = new ValueClosings();
        MethodKey key(int position)
        {
            var capture = new SlotCapture("size", integer, integer, Literal(integer, 5L), position);
            return new MethodKey(read, owner, [values.Canonical(capture.Value)]);
        }

        Assert.Equal(key(1), key(2));
        Assert.NotEqual(key(1), new MethodKey(read, owner, [new LiftedType(integer, 5L)]));
    }

    [Fact]
    public void ClassClosingsShareStorageAcrossValuesButKeepTheirTypeArguments()
    {
        var values = new ValueClosings();
        var cell = Class("Cell<,>");
        var size = new TypeParameter("N", 1, new(null), cell) { IsDependent = true, Domain = integer };
        cell.TypeParametersList.AddRange([new TypeParameter("T", 0, new(null), cell), size]);
        var literal = new ConstructedType(cell, [integer, new LiftedType(integer, 5L)]);
        var runtime = new ConstructedType(cell, [integer, new UnknownValueType(integer)]);
        var other = new ConstructedType(cell, [owner, new LiftedType(integer, 5L)]);
        var canonical = values.Canonical(literal);

        Assert.Equal(new MethodKey(read, canonical, []), new MethodKey(read, values.Canonical(runtime), []));
        Assert.NotEqual(new MethodKey(read, canonical, []), new MethodKey(read, values.Canonical(other), []));
        Assert.Same(size, Assert.Single(ValueClosings.Fields(canonical)).Slot);
        var optional = new UnionType([literal, model.Type("Void")]);
        Assert.Contains(Assert.IsType<UnionType>(values.Canonical(optional)).Constituents,
            part => TypeIdentity.Same(part, canonical));
    }

    [Fact]
    public void OnlyTheRuntimeSlotOfAClosedTypeHasAField()
    {
        var cell = Struct("Cell<,>");
        var fixedSlot = new TypeParameter("A", 0, new(null), cell) { IsDependent = true, Domain = integer };
        var varying = new TypeParameter("B", 1, new(null), cell) { IsDependent = true, Domain = integer };
        cell.TypeParametersList.AddRange([fixedSlot, varying]);
        var type = new ConstructedType(cell, [new LiftedType(integer, 3L), new UnknownValueType(integer)]);

        var field = Assert.Single(ValueClosings.Fields(type));

        Assert.Same(varying, field.Slot);
        Assert.Same(integer, field.Type);
        Assert.False(field.Declaration.Modifiers.IsStatic);
    }
}