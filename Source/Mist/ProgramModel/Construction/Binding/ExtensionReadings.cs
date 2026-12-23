using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Whether each call met by the binding now running is answered by the most specific extension blocks. Such a call
/// is tried before it is bound, and every call inside it is met by both, so the binding takes the trial's answers:
/// without that a call nested n deep is tried 2^n times. A call answered both ways, by a lambda tried under
/// several parameter types, has no answer to take and is tried again.
/// </summary>
internal sealed class ExtensionReadings
{
    private Dictionary<SyntaxNode, bool?> made = new(ReferenceEqualityComparer.Instance);
    private Dictionary<SyntaxNode, bool?>? known;

    public bool? Known(SyntaxNode call)
    {
        return known?.GetValueOrDefault(call);
    }

    public void Made(SyntaxNode call, bool answered)
    {
        made[call] = made.TryGetValue(call, out var earlier) && earlier != answered ? null : answered;
    }

    public (T Result, Dictionary<SyntaxNode, bool?> Made) Trying<T>(Func<T> trial)
    {
        var outer = (made, known);
        (made, known) = (new(ReferenceEqualityComparer.Instance), null);

        try
        {
            return (trial(), made);
        }
        finally
        {
            (made, known) = outer;
        }
    }

    public T AsTried<T>(Dictionary<SyntaxNode, bool?> tried, Func<T> binding)
    {
        var outer = known;
        known = tried;

        try
        {
            return binding();
        }
        finally
        {
            known = outer;
        }
    }
}