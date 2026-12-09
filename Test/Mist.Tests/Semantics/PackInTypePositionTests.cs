using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// MIST0406 (variadics Requirement 6.3) as the one decision every single-type position shares. Which positions reach
/// it is PackPositionTests' to hold, and which scopes count as the pack's own constraint is PackConstraintScopeTests';
/// here are what those leave open: where the refusal stands, the name it gives, and that it fails the resolution the
/// way an unresolved name does while the pack's own constraint admits the name without failing anything.
/// </summary>
[Trait("Tier", "1")]
public sealed class PackInTypePositionTests
{
    private readonly Scope declaration = new(null);
    private readonly DiagnosticBag diagnostics = new(PipelineStage.SemanticModelConstruction);
    private int failures;

    [Fact]
    public void APackNamedAlone_IsRefusedOnceAtTheReferenceByThePacksName()
    {
        _ = PackPosition.AsSingleType(Pack("TArgs"), new Scope(declaration), Reference("TArgs"), diagnostics, Fail);

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(("MIST0406", DiagnosticSeverity.Error), (refusal.Number.Value, refusal.Severity));
        var at = Assert.IsType<SourceRange>(refusal.Location);
        Assert.Equal(("bare.mist", 21, 5), (at.Path, at.Offset, at.Length));
        Assert.Equal(
            "'TArgs' is a pack, a list of types, and this position needs one type. Spread it with 'TArgs...' where a list "
            + "is accepted: a type-argument list, a tuple type, or a member declaration.",
            refusal.Message);
    }

    [Fact]
    public void TheRefusal_FailsTheResolutionOnceAndLeavesNoType()
    {
        var resolved = PackPosition.AsSingleType(Pack("TArgs"), new Scope(declaration), Reference("TArgs"), diagnostics, Fail);

        Assert.Same(ErrorType.Instance, resolved);
        Assert.Equal(1, failures);
    }

    [Fact]
    public void ThePacksOwnConstraint_AdmitsItsNameWithoutFailingTheResolution()
    {
        var pack = Pack("Ts");
        var lookup = new Scope(new PackConstraintScope(declaration, pack));

        var resolved = PackPosition.AsSingleType(pack, lookup, Reference("Ts"), diagnostics, Fail);

        Assert.Same(pack, resolved);
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(0, failures);
    }

    private void Fail()
    {
        failures++;
    }

    private TypeParameter Pack(string name)
    {
        return new TypeParameter(name, 0, declaration, declaringType: null) { PackKind = TypePackKind.Unbracketed, IsDependent = true };
    }

    private static NamedSingleTypeRefSingleTypeRefNode Reference(string name)
    {
        return new NamedSingleTypeRefSingleTypeRefNode
        {
            Name = BindingFragments.Name(name),
            Span = new Storm.Runtime.SourceSpan(21, name.Length),
            Origin = new ParsedOrigin(new SourceText("bare.mist", new string(' ', 40))),
        };
    }
}