using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Where C# may leave a call to the runtime binder, which gives a lambda, a method group or a tuple of them no type.
/// An operand read off a <c>dynamic</c> one is <c>dynamic</c> whatever Mist types it as, so every operand inside is
/// asked. The answer may be too wide: the cast it asks for names the type the binder already resolved.
/// </summary>
internal static class RuntimeBinding
{
    [ThreadStatic]
    private static bool viewed;

    public static IDisposable Enter(ProgramModelClass model)
    {
        return Enter(model.TypeInterner.ConstructedTypes.Any(UnknownViews.IsClosedWithUnknown));
    }

    internal static IDisposable Enter(bool views)
    {
        var enclosing = viewed;
        viewed = views;
        return new Scope(enclosing);
    }

    public static bool MayReach(IEnumerable<Expression> operands)
    {
        return viewed && operands.Where(operand => operand is not LambdaExpression).SelectMany(BodyWalker.DescendantsAndSelf).OfType<Expression>()
            .Any(operand => TypeParameterOccurrences.BearsUnknown(operand.Type));
    }

    private sealed class Scope(bool enclosing) : IDisposable
    {
        public void Dispose()
        {
            viewed = enclosing;
        }
    }
}