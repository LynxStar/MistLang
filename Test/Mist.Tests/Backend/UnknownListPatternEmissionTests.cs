using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnknownListPatternEmissionTests
{
    private readonly HandBuiltSlots slots = new();

    public UnknownListPatternEmissionTests()
    {
        BodyEmitter.ResetTemporaries();
    }

    [Fact]
    public void AListPatternOnADynamicValueTestsItsLengthAndItsElementsBesideThePattern()
    {
        var row = HandBuiltModel.Class("Row<>");
        row.TypeParametersList.Add(new TypeParameter("T", 0, row.Scope, row));
        var held = slots.Closed(row, UnknownType.Instance);

        Assert.Equal(
            "(b is { } __e1 && ((int)((dynamic)__e1).Count is var __e2 && __e2 >= 1 && ((int)((dynamic)__e1)[0] is 5)))",
            Emit(held, List(row, held, open: true)));
        Assert.Equal(
            "(b is var __e3 && !((__e3 is { } __e4 && ((int)((dynamic)__e4).Count is var __e5 && __e5 == 1 && ((int)((dynamic)__e4)[0] is 5)))))",
            Emit(held, new NegatedPattern(HandBuiltModel.Node(), held, List(row, held, open: false))));
    }

    private ListPattern List(ClassType owner, IMistType held, bool open)
    {
        var count = new Property("Count", slots.Int, DeclarationFragments.Public) { DeclaringType = owner };
        owner.PropertiesList.Add(count);
        var indexer = new Indexer(slots.Int, [new Parameter("at", slots.Int)], DeclarationFragments.Public) { DeclaringType = owner };
        owner.IndexersList.Add(indexer);
        var five = new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, 5));
        var elements = new List<ListPatternElement> { new(five, IsSlice: false, slots.Int) };

        if(open)
        {
            elements.Add(new ListPatternElement(null, IsSlice: true, null));
        }

        return new ListPattern(HandBuiltModel.Node(), elements, held)
        {
            Reads = new CountedIndexer(indexer, slots.Int, count),
            Indexer = indexer,
            CountMember = new PropertyResult(count, owner, []),
        };
    }

    private IsPatternExpression Is(IMistType subject, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject, "b"), pattern, slots.Refinements.Bool);
    }

    private string Emit(IMistType subject, Pattern pattern)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitExpression(Is(subject, pattern), writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}