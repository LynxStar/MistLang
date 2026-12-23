using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Where C# may leave a call to the runtime binder, which gives a lambda, a method group or a tuple of them no type.
/// An operand read off a <c>dynamic</c> one is <c>dynamic</c> whatever Mist types it as, so every operand inside is
/// asked. A generic over a closing whose <c>unknown</c> fills a dependent slot is spelled <c>dynamic</c> as one over an
/// <c>unknown</c> type argument is. The answer may be too wide: the cast it asks for names the type the binder already resolved.
/// </summary>
internal static class RuntimeBinding
{
    [ThreadStatic]
    private static bool viewed;

    public static IDisposable Enter(ProgramModelClass model)
    {
        return Enter(model.TypeInterner.ConstructedTypes.Any(type => UnknownViews.IsClosedWithUnknown(type) || HoldsUnknown(type)));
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
            .Any(operand => TypeParameterOccurrences.BearsUnknown(operand.Type) || (HoldsUnknown(operand.Type) && DynamicOperands.Spells(operand.Type)));
    }

    private static bool HoldsUnknown(IMistType type)
    {
        return TypeNameEmitter.ContainsUnknown(type) || TypeNameEmitter.ReachesUnknownValue(type);
    }

    private sealed class Scope(bool enclosing) : IDisposable
    {
        public void Dispose()
        {
            viewed = enclosing;
        }
    }
}