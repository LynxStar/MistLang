using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// Over a hand-built model: a struct copy of <c>this</c> that the member leaves out, because it takes <c>this</c> owned,
/// asks the backend for no copy construction, so a struct that cannot be copied is not given one that does not compile; a
/// copy the member makes still asks for one.
/// </summary>
[Trait("Tier", "3")]
public sealed class ElidedStructCopyDemandTests
{
    [Theory]
    [InlineData(ThisTier.Owned, false)]
    [InlineData(ThisTier.Borrowed, true)]
    public void AStructCopyTheMemberLeavesOutDemandsNoConstruction(ThisTier declared, bool constructs)
    {
        var model = new HandBuiltModel();
        var assembly = model.Model.AddSelfAssembly("Probe");
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        assembly.CompilationUnits.Add(unit);
        var gauge = new ClassType("Gauge", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true },
            Assembly = assembly,
        };
        _ = Hold(gauge, "Clone", model.Type("Int32"));
        var hull = new StructType("Hull", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true },
            Assembly = assembly,
        };
        _ = Hold(hull, "Hub", gauge);
        var burn = new Method("Burn", model.Type("Void"), [Parameter("h", hull, OwnershipKind.Owned)], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = hull };
        var copy = new CloneExpression(HandBuiltModel.Node(), This(hull), copiesOwnedFields: true) { PendingSelf = true };
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), burn), [copy], burn.ReturnType, burn, [hull]);
        hull.MethodsList.Add(burn);
        hull.MethodsList.Add(new Method("Give", model.Type("Void"), [], DeclarationFragments.Public)
        {
            DeclaringType = hull,
            DeclaredThisTier = declared,
            Body = HandBuiltModel.Block(Run(call)),
        });
        foreach(var type in new ConcreteType[] { gauge, hull })
        {
            unit.Types.Add(type);
            _ = model.Model.RegisterType(type);
        }

        model.Model.Clones = new CloneDerivation([gauge, hull]);
        using var graphs = FlowGraphs.Enter(model.Model);
        using var demand = CloneDemand.Enter(model.Model);

        Assert.Equal(constructs, CloneDemand.Constructs(hull));
    }
}