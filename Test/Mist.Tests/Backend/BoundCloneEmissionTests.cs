using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A clone of a value of a type parameter whose bound class derives its <c>Clone()</c> copies the actual object, so the
/// backend spells the result as the parameter (ownership-v2 Requirement 8.10); a bound that declares one gets no such cast.
/// </summary>
[Trait("Tier", "2")]
public sealed class BoundCloneEmissionTests
{
    [Theory]
    [InlineData(true, "((T)x.Clone())")]
    [InlineData(false, "x.Clone()")]
    public void TheCloneOfALeaseOfABoundTypeParameterIsCastToTheParameterOnlyWhenTheBoundDerivesIt(bool derived, string emitted)
    {
        var gear = CloneFragments.Class("Gear", owned: true);
        var clone = new Method("Clone", gear, [], CloneFragments.Public with { IsOwned = true }) { DeclaringType = gear, IsDerivedClone = derived };
        if(derived)
        {
            gear.DerivedClone = clone;
        }
        else
        {
            gear.MethodsList.Add(clone);
        }

        var t = new TypeParameter("T", 0, new Scope(null), HandBuiltModel.Class("Holder"));
        t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        t.ConstraintsList.Add(new TypeConstraint(gear));
        var lease = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("x", t) { Ownership = OwnershipKind.Frozen });

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(new CloneExpression(HandBuiltModel.Node(), lease), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(emitted, writer.ToString());
    }
}