using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The auto-properties some <c>=:</c> names as its slot (ownership-v3 Requirement 8.5). A replace needs a reference to the
/// storage, which C# gives nobody for a backing field it synthesizes, so <see cref="BackingStorage"/> declares one.
/// </summary>
internal static class ReplacedProperties
{
    [ThreadStatic]
    private static HashSet<Property>? replaced;

    public static IDisposable Enter(ProgramModel.Model.ProgramModel model)
    {
        var enclosing = replaced;
        replaced = EmittedSources.Bodies(model).SelectMany(source => BodyWalker.DescendantsAndSelf(source.Root)).OfType<ReplaceExpression>()
            .Where(replace => !replace.IsTake).Select(replace => ExchangeDecision.ReplacedProperty(replace.Slot)).OfType<Property>()
            .ToHashSet<Property>(ReferenceEqualityComparer.Instance);
        return new Scope(enclosing);
    }

    public static bool Contains(Property property)
    {
        return replaced?.Contains(property) == true;
    }

    private sealed class Scope(HashSet<Property>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            replaced = enclosing;
        }
    }
}