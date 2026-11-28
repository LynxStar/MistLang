using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class LiftedCloneEmissionTests
{
    [Theory]
    [InlineData("an optional class", "p?.Clone() ?? new Gear()")]
    [InlineData("an optional struct", "(p is { } __e")]
    [InlineData("a class", "p.Clone() ?? new Gear()")]
    public void ACloneOfACoalescedLeaseCopiesItsValueOnlyWhenItHasOne(string shape, string expected)
    {
        MemberType held = shape == "an optional struct" ? HandBuiltModel.OwnedStruct("Gear") : HandBuiltModel.OwnedClass("Gear");
        IMistType type = shape == "a class" ? held : new UnionType([held, new ClassType("Void", "Standard", new Scope(null), null, null)]);
        var lease = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("p", type) { Ownership = OwnershipKind.Frozen });
        var coalesce = new CoalesceExpression(HandBuiltModel.Node(), new CloneExpression(HandBuiltModel.Node(), lease), new NewExpression(HandBuiltModel.Node(), held, [], null, [], []), held);

        var emitted = BodyEmitter.Render(coalesce, new DiagnosticBag());

        Assert.Contains(expected, emitted, StringComparison.Ordinal);
        Assert.Equal(shape == "an optional struct", emitted.Contains(": default(Gear?))", StringComparison.Ordinal));
    }
}