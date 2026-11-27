using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// The seam between Stage 5's tier inference and Stage 6's body emission: the emitter asks the inference of the body that
/// holds a pending clone whether it is made, so emitting a body no analyzer has run over writes what analysis decided.
/// </summary>
[Trait("Tier", "4")]
public sealed class PendingCloneEmissionTests
{
    private readonly OwnedSlotFragments f = new();

    public PendingCloneEmissionTests()
    {
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine });
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, "shared")]
    [InlineData(OwnershipKind.Borrowed, "shared.Clone()")]
    public void APendingCloneIsEmittedAsItsBareSourceUnlessItIsMade(OwnershipKind source, string emitted)
    {
        var shared = source == OwnershipKind.Owned
            ? Local("shared", f.Engine, infers: true)
            : Bound(new Parameter("shared", f.Engine, new ParameterModifier(false, false, source)) { DeclarationNode = DeclarationFragments.At<Generated.ParameterNode>(37) });
        var x = Local("x", f.Engine, infers: true);
        var clone = new CloneExpression(HandBuiltModel.Node(), Ref(shared)) { PendingInto = x, PendingFrom = source == OwnershipKind.Owned ? shared : null };
        Statement[] opening = source == OwnershipKind.Owned ? [Declare(shared, New(f.Engine))] : [];
        var body = HandBuiltModel.Block([.. opening, Declare(x, clone), new ReturnStatement(Ref(x), f.Engine)]);
        FlowGraphs.Shared.Register(body);
        var writer = new CSharpWriter();

        BodyEmitter.EmitExpression(clone, writer, new DiagnosticBag());

        Assert.Equal(emitted, writer.ToString());
    }
}