using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// drop-semantics Requirement 10.4: a type with a synthesized <c>Drop</c> has drop semantics for all purposes, so the member
/// fills an abstract type's <c>void Drop()</c> slot as a declared one would; a declared <c>Drop</c> of another signature does not.
/// </summary>
[Trait("Tier", "2")]
public sealed class SynthesizedDropConformanceTests
{
    private readonly CloneFragments f = new();

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "MIST0184")]
    public void ASynthesizedDropFillsAVoidDropSlot(bool synthesized, string? expected)
    {
        var end = new AbstractType("IEnd", "Probe", new Scope(null), null, null) { Modifiers = Public };
        end.MethodsList.Add(new Method("Drop", f.Unit, [], Public) { DeclaringType = end });
        var holder = Class("Holder", discipline: SubstructuralDiscipline.Linear);
        holder.BaseAbstractTypes.Add(end);

        if(synthesized)
        {
            holder.SynthesizedDrop = new Method("Drop", f.Unit, [], Public) { DeclaringType = holder, Scope = new MethodScope(holder.Scope), IsSynthesizedDrop = true };
        }
        else
        {
            holder.MethodsList.Add(new Method("Drop", f.Unit, [new Parameter("n", f.Int, default)], Public) { DeclaringType = holder });
        }

        var reported = f.Model.Analyze(new ConformanceAnalyzer(), types: [end, holder]);

        Assert.Equal(expected is null ? [] : [expected], reported.Select(diagnostic => diagnostic.Number.Value));
    }
}