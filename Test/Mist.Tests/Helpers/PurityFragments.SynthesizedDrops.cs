using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PurityFragments
{
    public IReadOnlyList<Diagnostic> PureMethodDropsAHolderExplicitly(string held)
    {
        var (keeper, quiet) = Keeper(held);
        var receiver = held == "a type parameter closed over a pure drop"
            ? model.Interner.GetOrCreateConstructedType(keeper, [quiet])
            : (IMistType)keeper;
        var k = Input("k", receiver, OwnershipKind.Owned);
        var spend = Method(probe, "Spend", unit, PureStatic, HandBuiltModel.Block(new ExpressionStatement(Call(keeper.SynthesizedDrop!, Ref(k), 37))), k);
        return Judge(new PurityAnalyzer(), spend, keeper, quiet, handle);
    }

    public bool SynthesizedDropIsInferredPure(string held)
    {
        var (keeper, quiet) = Keeper(held);
        return new PurityInference(model.Context(new PurityAnalyzer(), new DiagnosticBag(), types: [keeper, quiet, handle])).Of(keeper.SynthesizedDrop!).Pure;
    }

    private (ClassType Keeper, ClassType Quiet) Keeper(string held)
    {
        var quiet = HandBuiltModel.Class("Quiet");
        quiet.Modifiers = Public with { Discipline = SubstructuralDiscipline.Linear };
        _ = Method(quiet, "Drop", unit, Pure, HandBuiltModel.Block());
        var keeper = HandBuiltModel.Class("Keeper");
        keeper.Modifiers = Public with { Discipline = SubstructuralDiscipline.Linear };
        var item = new TypeParameter("T", 0, new Scope(null), null);
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        if(held == "a type parameter closed over a pure drop")
        {
            keeper.TypeParametersList.Add(item);
        }

        _ = Field(keeper, "Held", held switch
        {
            "a field with an impure drop" => handle,
            "a field with a pure drop" => quiet,
            _ => item,
        });
        DropSynthesis.Run([keeper], unit);
        return (keeper, quiet);
    }
}