using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which Mist-SYNC methods must be emitted as C# async ones. A sync context drops the tasks it calls,
/// and C# has only two ways to complete one: an <c>await</c>, which requires the enclosing method be
/// async, or a blocking get, which occupies a thread and deadlocks under any synchronization context.
/// So the obligation travels: a method dropping a task becomes async, its callers must await IT, and
/// they become async in turn.
/// <para>
/// A TARGET CONCERN, NOT A LANGUAGE ONE. Mist's method is sync and its callers see a sync method; this
/// is only how C# is made to honour that. A backend with blocking primitives would read the same
/// registry and emit none of it.
/// </para>
/// <para>
/// Ambient for the duration of an emission, for the reason <see cref="Monomorph"/> gives: the
/// alternative is a parameter threaded through every emitter that writes a signature or a call.
/// </para>
/// </summary>
internal sealed class AsyncPromotion
{
    [ThreadStatic]
    private static AsyncPromotion? inScope;

    private readonly AsyncCallGraph calls;
    private readonly ProgramModelClass programModel;

    private LendingOverloads? overloads;

    internal static LendingOverloads? Overloads => inScope?.GetOverloads();

    private LendingOverloads GetOverloads()
    {
        return overloads ??= new LendingOverloads(programModel);
    }

    internal static TypeInterner? Interner => inScope?.programModel.TypeInterner;

    private AsyncPromotion(AsyncCallGraph calls, ProgramModelClass programModel)
    {
        this.calls = calls;
        this.programModel = programModel;
    }

    /// <summary>
    /// A promoted method's emitted return type. Interned through the same definition the frontend's
    /// own async transform uses, so a promoted `void` and a declared `async void` reach emission as
    /// one type rather than two that only spell alike.
    /// </summary>
    public static IMistType WrapReturn(IMistType result)
    {
        if(inScope is not { } scope
            || scope.programModel.TypesByFQN.GetValueOrDefault(
                WellKnownTypes.TaskGeneric.FullyQualifiedName) is not MistType definition)
        {
            return result;
        }

        return scope.programModel.TypeInterner.GetOrCreateConstructedType(definition, new[] { result });
    }

    /// <summary>
    /// Whether a method Mist declared SYNC is emitted async, which is also exactly when a call to it
    /// has to be awaited: its emitted return type is a task the model never mentions.
    /// </summary>
    public static bool IsPromoted(Method? method)
    {
        return method is not null && !Declaration(method).Modifiers.IsAsync && EmitsAsync(method);
    }

    public static bool IsPromoted(PropertyAccessor? accessor)
    {
        return EmitsAsync(accessor, inScope?.calls.Promoted);
    }

    public static bool HasSpecialMembers => inScope?.calls.ThroughSpecial.Count > 0;

    public static bool ThroughSpecial(Method? method)
    {
        return method is not null && inScope?.calls.ThroughSpecial.Contains(Declaration(method)) == true;
    }

    public static bool HasAccessorContract(object member)
    {
        return inScope?.calls.AccessorContracts.Contains(member) == true;
    }

    public static bool RequiresSpecialAwait(Expression expression)
    {
        return expression switch
        {
            InvocationExpression call => ThroughSpecial(call.Method),
            IndexExpression { Slice.Method: { } slice } => ThroughSpecial(slice),
            _ => AsyncConstruction.IsUse(expression) || AsyncAccessors.IsUse(expression) || AsyncOperators.Applies(AsyncOperators.Called(expression)),
        };
    }

    internal static Method Declaration(Method method)
    {
        return method.SourceDeclaration is { } source ? Declaration(source) : method;
    }

    public static bool EmitsAsync(Method method)
    {
        return EmitsAsync(method, inScope?.calls.Promoted);
    }

    internal static bool EmitsAsync(object? member, IReadOnlySet<object>? promoted)
    {
        var declaration = member is Method method ? Declaration(method) : member;
        return declaration is Method { Modifiers.IsAsync: true }
            || (declaration is not null && CanPromote(declaration) && promoted?.Contains(declaration) == true);
    }

    internal static bool CanPromote(object member)
    {
        return member is not Method { Modifiers.IsAsync: true } and not Method { DeclaringType: AbstractType };
    }

    public static bool TakesReceiver(Method function, IMistType? enclosing)
    {
        return enclosing is StructType
            && function is { DeclaringType: null, DeclaringBlock: null, Modifiers.IsStatic: false }
            && (StructReceivers.Level(function) != ThisTier.None || LocalReceiverReach.Contains(function));
    }

    public static IDisposable Enter(ProgramModelClass programModel)
    {
        inScope = new AsyncPromotion(new AsyncCallGraph(programModel), programModel);
        return new Scope();
    }

    private sealed class Scope : IDisposable
    {
        public void Dispose()
        {
            inScope = null;
        }
    }
}