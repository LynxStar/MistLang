using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;

namespace Mist.Tests.Backend;

public sealed partial class AsyncLoanEmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APlainBorrowFormsTheSelectedReferenceAfterTheLaterAwait(bool usePattern)
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var input = LifetimeFragments.Owned("owner", usePattern ? f.Optional(open) : open, OwnershipKind.Borrowed);
        var pending = f.Local("pending", f.ValueTaskOf(f.Int32));
        var binding = new LocalVariable("payload", open) { Ownership = OwnershipKind.Borrowed };
        var source = LifetimeFragments.Ref(input);
        var method = new Method("Use", f.Int32, [LendingConventionTests.Declared(open, "borrowed"), new Parameter("n", f.Int32)],
            new MemberModifiers { IsStatic = true });
        var call = CloneFragments.Call(method, null, 0, usePattern ? LifetimeFragments.Ref(binding) : source, LifetimeFragments.Drop(pending));
        var result = LifetimeFragments.Return(call);
        var pattern = new TypeTestPattern(source.Node, open, binding, open);
        var condition = new IsPatternExpression(source.Node, source, pattern, f.Boolean);
        var body = usePattern
            ? HandBuiltModel.Block(new IfStatement(condition, HandBuiltModel.Block(result), null, conditionBinds: true))
            : HandBuiltModel.Block(result);
        var caller = new Method("Forward", f.Int32, [input], new MemberModifiers { IsAsync = true, IsStatic = true }) { Body = body };

        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [gauge]));
        var emitted = Emit(body, caller);

        var member = usePattern ? "Member" : "Value";
        Assert.Matches($@"int (__e\d+) = await pending;\s+return Use\(ref owner\.{member}, \1\);", emitted);
    }

    [Fact]
    public void AConcreteAsyncOptionalParameterForwardsItsOriginalPayloadToAGenericBorrower()
    {
        var f = new LifetimeFragments();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var optional = f.Optional(gauge);
        var input = LifetimeFragments.Owned("owner", optional, OwnershipKind.Borrowed);
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var method = new Method("Relay", f.Int32, [LendingConventionTests.Declared(f.Optional(open), "borrowed")],
            new MemberModifiers { IsStatic = true });
        var source = LifetimeFragments.Ref(input);
        var binding = new LocalVariable("payload", gauge) { Ownership = OwnershipKind.Borrowed };
        var pattern = new TypeTestPattern(source.Node, gauge, binding, gauge);
        var condition = new IsPatternExpression(source.Node, source, pattern, f.Boolean);
        var call = CloneFragments.Call(method, null, 0, LifetimeFragments.Ref(binding));
        var body = HandBuiltModel.Block(new IfStatement(condition, HandBuiltModel.Block(LifetimeFragments.Return(call)), null, conditionBinds: true));
        var caller = new Method("Forward", f.Int32, [input], new MemberModifiers { IsAsync = true, IsStatic = true }) { Body = body };

        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [gauge]));
        var emitted = Emit(body, caller);

        Assert.Contains("owner.Value is Gauge _", emitted);
        Assert.Contains("Relay(new MistOptionalLoan<Gauge>(ref owner.Member))", emitted);
        Assert.DoesNotContain("Restoring", emitted);
    }
}