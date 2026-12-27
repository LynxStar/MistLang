using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private sealed record Observation(object Declaration, LoweredLocal Value, LoweredLocal Ready, Observations Children);

    private sealed record Observations(List<Observation> Members, List<Observations> Parts)
    {
        public Observation? Member(PropertySubpattern sub)
        {
            return Members.Find(path => path.Declaration == DeclarationOf(sub));
        }

        public Observations? Part(int index)
        {
            return Parts.ElementAtOrDefault(index);
        }
    }

    private static object DeclarationOf(PropertySubpattern sub)
    {
        return sub.Member switch
        {
            PropertyResult property => property.Property,
            FieldResult field => field.Field,
            _ => sub,
        };
    }

    private static IEnumerable<Pattern> Alternatives(Pattern pattern)
    {
        return pattern switch
        {
            ConjunctionPattern and => and.Operands.SelectMany(Alternatives),
            DisjunctionPattern or => or.Operands.SelectMany(Alternatives),
            NegatedPattern negation => Alternatives(negation.Operand),
            _ => [pattern],
        };
    }

    private Observations Observe(IEnumerable<Pattern> patterns)
    {
        var alternatives = patterns.SelectMany(Alternatives).ToList();
        var members = new List<Observation>();
        var paths = alternatives.OfType<PropertyPattern>().SelectMany(pattern => pattern.Subpatterns).GroupBy(DeclarationOf);
        foreach(var path in paths.Where(group => group.Skip(1).Any()))
        {
            var first = path.First();
            var type = Close(first.MemberType);
            var value = Temporary(type, first);
            var ready = Temporary(Truth, first);
            Emit(new Declare(first, value, new StorageDefault(first, type)));
            Emit(new Declare(first, ready, new Copy(first, Answer(first, false))));
            members.Add(new Observation(path.Key, value, ready, Observe(path.Select(sub => sub.Pattern))));
        }

        var parts = alternatives.OfType<TuplePattern>().SelectMany(tuple => tuple.Elements.Index()).GroupBy(item => item.Index);
        return new Observations(members, [.. parts.Select(part => Observe(part.Select(item => item.Item)))]);
    }

    private Operand Observed(PropertySubpattern sub, Operand held, Observation? path)
    {
        Operand read()
        {
            return MemberOf(sub, held) ?? throw new UnsupportedConstructException("pattern: member outside the supported places");
        }

        if(path is null)
        {
            return read();
        }

        var ready = new LocalValue(sub, path.Ready);
        var needed = Hold(new UnaryOperation(sub, UnaryOperatorKind.LogicalNot, ready, Truth));
        Emit(new Branch(sub, needed, Scope(sub, () =>
        {
            Emit(new Store(sub, new LocalPlace(sub, path.Value), read()));
            Emit(new Store(sub, new LocalPlace(sub, path.Ready), Answer(sub, true)));
        }), null));
        return new LocalValue(sub, path.Value);
    }
}