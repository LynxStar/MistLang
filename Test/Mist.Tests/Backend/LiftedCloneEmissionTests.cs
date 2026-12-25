using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class LiftedCloneEmissionTests
{
    [Theory]
    [InlineData("optional class", "p?.Clone() ?? fallback")]
    [InlineData("optional struct", "(p is { } __e1 ? (Gear?)(__e1.Clone()) : default(Gear?)) ?? fallback")]
    [InlineData("class", "p.Clone() ?? fallback")]
    public void ACloneOnTheLeftOfCoalescePreservesAbsence(string shape, string expected)
    {
        var model = new HandBuiltModel();
        var node = HandBuiltModel.Node();
        MemberType payload = shape == "optional struct" ? HandBuiltModel.OwnedStruct("Gear") : HandBuiltModel.OwnedClass("Gear");
        IMistType sourceType = shape == "class" ? payload : new UnionType([payload, model.Type("Void")]);
        var source = new LocalReferenceExpression(node, new LocalVariable("p", sourceType));
        var fallback = new LocalReferenceExpression(node, new LocalVariable("fallback", payload));
        var coalesce = new CoalesceExpression(node, new CloneExpression(node, source), fallback, payload);
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        var emitted = BodyEmitter.Render(coalesce, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(expected, emitted);
    }

    [Theory]
    [InlineData("class", "(p ?? q)?.Clone()")]
    [InlineData("struct", "((p ?? q) is { } __e1 ? (Gear?)(__e1.Clone()) : default(Gear?))")]
    public void ALiftedCloneOfACoalesceClonesTheWholeCoalesce(string payloadKind, string expected)
    {
        var model = new HandBuiltModel();
        var node = HandBuiltModel.Node();
        MemberType payload = payloadKind == "struct" ? HandBuiltModel.OwnedStruct("Gear") : HandBuiltModel.OwnedClass("Gear");
        var optional = new UnionType([payload, model.Type("Void")]);
        var left = new LocalReferenceExpression(node, new LocalVariable("p", optional));
        var right = new LocalReferenceExpression(node, new LocalVariable("q", optional));
        var source = new CoalesceExpression(node, left, right, optional);
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        var emitted = BodyEmitter.Render(new CloneExpression(node, source), diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(expected, emitted);
    }
}