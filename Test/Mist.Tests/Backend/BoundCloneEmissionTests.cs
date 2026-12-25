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

[Trait("Tier", "2")]
public sealed class BoundCloneEmissionTests
{
    [Theory]
    [InlineData("derived", false, "((T)x.Clone())")]
    [InlineData("declared", false, "x.Clone()")]
    [InlineData("self-typed", false, "((T)x.Clone())")]
    [InlineData("derived", true, "((T)(x ?? y).Clone())")]
    public void AClassBoundCloneCastsTheResultOnlyForADerivedClone(string bound, bool coalesced, string expected)
    {
        var gear = HandBuiltModel.OwnedClass("Gear");
        var derived = bound != "declared";
        var clone = new Method("Clone", gear, [], CloneFragments.Public with { IsOwned = true })
        {
            DeclaringType = gear,
            IsDerivedClone = derived,
        };
        gear.MethodsList.Add(clone);
        if(derived)
        {
            gear.DerivedClone = clone;
        }

        var scope = new Scope(null);
        var parameter = new TypeParameter("T", 0, scope, HandBuiltModel.Class("Holder"));
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        parameter.ConstraintsList.Add(new TypeConstraint(gear));
        if(bound == "self-typed")
        {
            var clonable = new AbstractType("IClonable<>", "Standard", scope, null, null);
            _ = DeclarationFragments.Parameter(clonable, scope, "TSelf");
            var model = new HandBuiltModel();
            parameter.ConstraintsList.Add(new TypeConstraint(model.Interner.GetOrCreateConstructedType(clonable, [parameter])));
        }

        var node = HandBuiltModel.Node();
        Expression source = new LocalReferenceExpression(node, new LocalVariable("x", parameter));
        if(coalesced)
        {
            source = new CoalesceExpression(node, source, new LocalReferenceExpression(node, new LocalVariable("y", parameter)), parameter);
        }

        var diagnostics = new DiagnosticBag();

        var emitted = BodyEmitter.Render(new CloneExpression(node, source), diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(expected, emitted);
    }
}