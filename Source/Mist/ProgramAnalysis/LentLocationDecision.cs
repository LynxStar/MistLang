using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Where the C# backend falls short of lending by location (ownership-v3 Requirement 7.1 and 7.3): each answer is a reason for
/// <see cref="Common.Diagnostics.ProgramAnalysisDiagnostics.LentLocationUnsupported"/> or
/// <see cref="Common.Diagnostics.ProgramAnalysisDiagnostics.LentLocationInAsync"/>, a stand-in a later backend lifts, never a
/// rule of the language. Assigning a lease rebinds it, as for a class, and C# cannot rebind a <c>ref</c> to another location; a
/// fresh value assigned to a lease is refused as a lease already, so only another value is an assignment answered here. A
/// pattern variable is a copy of the value it tests (Requirement 10.1 makes it a lease), so only one that owns a temporary
/// scrutinee (10.2) is a location.
/// </summary>
internal static class LentLocationDecision
{
    public static string? Declared(Parameter parameter, object owner)
    {
        if(!LendingConvention.ByLocation(parameter))
        {
            return null;
        }

        return owner switch
        {
            Operator or CastOperator => "an operator or a conversion cannot take a parameter by reference",
            Indexer => "an indexer cannot take a parameter by reference",
            _ => null,
        };
    }

    public static string? Argument(
        Expression argument, Parameter parameter, IMistType? closed, bool chained, IReadOnlyDictionary<LocalVariable, Expression>? narrowed = null)
    {
        if(!LendingConvention.ByLocation(parameter))
        {
            return null;
        }

        if(FreshLeaves.All(argument))
        {
            return chained ? "a constructor chain or a collection initializer cannot hold a value made for the lend" : null;
        }

        var location = SlotBorrowArguments.Location(argument);
        if(StorageLocations.NotALocation(location) is { } what)
        {
            return $"{what} is not a storage location";
        }

        if(OwnershipAnalyzer.Unwrapped(location) is ThisExpression self && !ThisTiers.IsValue(Requirement.Unrefined(self.Type)))
        {
            return "'this' of a class is not a storage location the backend can lend";
        }

        if(narrowed is not null && Root(location) is { Ownership: not OwnershipKind.Owned } bound && narrowed.TryGetValue(bound, out var scrutinee)
            && !FreshLeaves.All(scrutinee))
        {
            return $"the pattern variable '{bound.Name}' holds a copy of the value it tests";
        }

        return !ReferenceEquals(location, argument) || (closed is { } type && type is not ErrorType
            && SlotBorrowArguments.DeclaredType(location) is var declared && declared is not ErrorType && SlotBorrowArguments.TypeDiffers(declared, type))
            ? "its declared type is not the parameter's"
            : null;
    }

    public static bool InstalledByLocation(IMistType key)
    {
        return LendingConvention.Located(key) && Requirement.Unrefined(key) is not TypeParameter && !RefStructs.Is(key);
    }

    public static string? Installed(WithBlockStatement scope)
    {
        if(!LendingConvention.Located(scope.KeyType) || Requirement.Unrefined(scope.KeyType) is TypeParameter)
        {
            return null;
        }

        return RefStructs.Is(scope.KeyType) ? "a with scope installs a 'linear' or 'affine' struct by location, and the backend cannot install a ref struct"
            : FreshLeaves.All(scope.Value) ? null
            : "a with scope installs a 'linear' or 'affine' struct by location, and the backend can install only a value made for the scope";
    }

    public static string? Bound(ContextBinding binding)
    {
        return LendingConvention.Located(binding.ContextType) && RefStructs.Is(binding.ContextType)
            ? "a context clause reads a 'linear' or 'affine' struct by location, and the backend cannot read a ref struct from the context"
            : null;
    }

    /// <summary>
    /// A <c>linear</c> or <c>affine</c> ref struct local declared at <paramref name="index"/> in async code, when a later statement
    /// of its block may suspend: the last statement before that one that uses it, which its release follows, or the reason it
    /// cannot be released before the first suspension. C# holds no ref struct across an await, and a release at the end of the
    /// scope would hold it across every await that comes before.
    /// </summary>
    public static (int End, string? Refusal)? AsyncRegion(IReadOnlyList<Statement> statements, int index)
    {
        if(statements[index] is not LocalDeclarationStatement { Local: var local } || !RefStructs.Is(local.Type)
            || OwnedTypes.DisciplineOf(local.Type) == SubstructuralDiscipline.None)
        {
            return null;
        }

        var suspending = index + 1;
        while(suspending < statements.Count && !Suspends(statements[suspending]))
        {
            suspending++;
        }

        if(suspending == statements.Count)
        {
            return null;
        }

        for(var at = suspending; at < statements.Count; at++)
        {
            if(Uses(statements[at], local))
            {
                return (at, "a 'linear' or 'affine' ref struct local is used after an await, so it cannot be released before it");
            }
        }

        var end = index;
        for(var at = index + 1; at < suspending; at++)
        {
            if(Uses(statements[at], local))
            {
                end = at;
            }
        }

        return (end, null);
    }

    private static bool Uses(Statement statement, LocalVariable local)
    {
        return BodyWalker.DescendantsAndSelf(statement).OfType<LocalReferenceExpression>().Any(read => ReferenceEquals(read.Local, local));
    }

    private static bool Suspends(Statement statement)
    {
        var pending = new Stack<object>([statement]);
        while(pending.TryPop(out var node))
        {
            if(node is Expression expression && (TaskResult.Awaits(expression.Type) || expression is InvocationExpression { Method.Modifiers.IsAsync: true }))
            {
                return true;
            }

            if(node is not (LambdaExpression or LocalFunctionStatement or AsyncBlockExpression))
            {
                foreach(var child in BodyWalker.ChildrenOf(node))
                {
                    pending.Push(child);
                }
            }
        }

        return false;
    }

    public static string? Assigned(Expression target, Expression? value)
    {
        if(target is not LocalReferenceExpression { Local: var local } || (value is not null && FreshLeaves.All(value)))
        {
            return null;
        }

        return local.Parameter is { } parameter && LendingConvention.ByLocation(parameter) ? "assigning the parameter would overwrite the caller's value"
            : StructLeases.IsDeclaredLease(local) ? "assigning the lease would overwrite its lender's value"
            : null;
    }

    private static LocalVariable? Root(Expression location)
    {
        var current = OwnershipAnalyzer.Unwrapped(location);
        while(current is MemberAccessExpression { Member: FieldResult, Receiver: var receiver })
        {
            current = OwnershipAnalyzer.Unwrapped(receiver);
            if(!ThisTiers.IsValue(Requirement.Unrefined(current.Type)))
            {
                return null;
            }
        }

        return (current as LocalReferenceExpression)?.Local;
    }

    public static string? Asynchronous(Parameter parameter, Method member, CloneDerivation clones)
    {
        return member.Modifiers.IsAsync && parameter.Modifier.IsRef && !Cells.Holds(parameter, clones) && !Cells.ByValue(member, clones).Contains(parameter)
            ? "an async member can take by reference only an owned value, which stays lent to it until its task completes"
            : null;
    }

    public static string? Receiver(Method member, ThisTiers tiers, CloneDerivation clones, IEnumerable<MistType> types, TypeInterner interner)
    {
        if(!member.Modifiers.IsAsync || member.Body is not { } body)
        {
            return null;
        }

        if(Cells.HoldsThis(member, tiers, clones))
        {
            return FillsSlot(member, types, interner)
                ? "an async member that fills a slot cannot change its struct receiver, which the backend holds in a cell of a static member"
                : null;
        }

        return (StructReceivers.Changes(member, tiers) || ReplacesThis(body)) && Cells.ReceiverType(member) is { } receiver && ThisTiers.IsValue(Requirement.Unrefined(receiver))
            && OwnedTypes.IsOwnedType(receiver, clones) && OwnedTypes.IsCopyable(receiver, clones)
                ? "an async member cannot change the receiver of a copyable struct, since its task would change a copy that nothing keeps lent"
                : null;
    }

    public static string? CelledValue(Method member, ThisTiers tiers, CloneDerivation clones)
    {
        return Cells.HoldsThis(member.SourceDeclaration ?? member, tiers, clones)
            ? "an async member that changes its struct receiver holds it in a cell, so it cannot be used as a value"
            : null;
    }

    private static bool ReplacesThis(Block body)
    {
        return BodyWalker.DescendantsAndSelf(body).Any(node => node switch
        {
            AssignmentExpression assignment => Deconstructions.Pairs(assignment).Any(pair => OwnershipAnalyzer.Unwrapped(pair.Target) is ThisExpression),
            SwapExpression or ReplaceExpression => Exchanges.Written(node).Any(written => OwnershipAnalyzer.Unwrapped(written) is ThisExpression),
            _ => false,
        });
    }

    private static bool FillsSlot(Method member, IEnumerable<MistType> types, TypeInterner interner)
    {
        var declaration = member.SourceDeclaration ?? member;
        return NativeSlotFills.Fills(member) || NativeSlotFills.Fills(declaration)
            || types.OfType<ConcreteType>().Any(type => ContextCalls.Answers(type, interner)
                .Any(answer => ReferenceEquals(answer.Answer.Member, declaration) || ReferenceEquals(answer.Answer.Member.SourceDeclaration, declaration)));
    }

    public static string? Awaited(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters, int index)
    {
        return index < parameters.Count && LendingConvention.ByLocation(parameters[index]) && FreshLeaves.All(arguments[index])
            && arguments.Skip(index + 1).Any(Awaits)
                ? "a later argument awaits while the value made for this lend is held"
                : null;
    }

    private static bool Awaits(Expression argument)
    {
        return BodyWalker.DescendantsAndSelf(argument).OfType<InvocationExpression>().Any(call => call.Method is { Modifiers.IsAsync: true })
            && !BodyWalker.DescendantsAndSelf(argument).OfType<AsyncExpression>().Any(lift => !lift.IsLift);
    }
}