using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;

internal static class SwitchReads
{
    public static object DeclarationOf(PropertySubpattern sub)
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

    public static ObservationPaths SharedPaths(IEnumerable<Pattern> patterns)
    {
        var alternatives = patterns.SelectMany(Alternatives).ToList();
        var paths = alternatives.OfType<PropertyPattern>().SelectMany(pattern => pattern.Subpatterns).GroupBy(DeclarationOf);
        var parts = alternatives.OfType<TuplePattern>().SelectMany(tuple => tuple.Elements.Index()).GroupBy(item => item.Index);
        return new ObservationPaths(paths.Where(group => group.Skip(1).Any()), parts.Select(part => part.Select(item => item.Item)));
    }
}