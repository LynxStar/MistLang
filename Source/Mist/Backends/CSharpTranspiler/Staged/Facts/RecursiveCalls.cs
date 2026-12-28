using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal static class RecursiveCalls
{
    public static MethodKey Share(Method caller, TypeSubstitution closing, MethodKey target)
    {
        if(target.Declaration != caller || target.Owner != caller.DeclaringType || target.Arguments is not [var argument]
            || SharedArgument(caller, closing, argument) is not { } shared)
        {
            return target;
        }

        return target with { Arguments = [shared] };
    }

    public static bool SharesBody(WaitMember owner, WaitMember target)
    {
        return owner.Declaration is Method method && target.Declaration == method
            && owner.Receiver == method.DeclaringType && target.Receiver == owner.Receiver
            && method.TypeParametersList is [var parameter]
            && target.Closing.Bindings.TryGetValue(parameter, out var argument)
            && SharedArgument(method, owner.Closing, argument) is not null;
    }

    private static IMistType? SharedArgument(Method method, TypeSubstitution closing, IMistType argument)
    {
        if(!method.Modifiers.IsStatic || method.TypeParametersList is not [{ IsDependent: false } parameter]
            || !closing.Bindings.TryGetValue(parameter, out var bound))
        {
            return null;
        }

        var current = TypeClasses.Unaliased(bound);
        var next = TypeClasses.Unaliased(argument);
        if(Defaultability.ClosingComparer.Equals(current, next))
        {
            return current;
        }

        return current is ConstructedType previous && next is ConstructedType { TypeArguments: [var inner] } wrapper
            && previous.Definition == wrapper.Definition && Defaultability.ClosingComparer.Equals(current, TypeClasses.Unaliased(inner))
            && Independent(method, parameter) ? current : null;
    }

    private static bool Independent(Method caller, TypeParameter parameter)
    {
        if(caller.Body is null || caller.Modifiers.IsAsync || caller.ContextBindingsList.Count != 0
            || !TypeClasses.IsPrimitive(caller.ReturnType) || TypeClasses.IsOpen(caller.ReturnType)
            || !caller.ParametersList.TrueForAll(p => TypeClasses.IsPrimitive(p.Type) && !TypeClasses.IsOpen(p.Type)))
        {
            return false;
        }

        // Only parameter reads are admitted, so a literal stored in a fixed union alternative cannot expose the growing type.
        return BodyWalker.DescendantsAndSelf(caller.Body).All(node => node switch
        {
            Block or IfStatement or ReturnStatement => true,
            LocalDeclarationStatement { Local.Type: UnionType union, Initializer: LiteralExpression literal, Captures.Count: 0 }
                => union.Constituents.Contains(literal.Type)
                    && union.Constituents.All(part => part == parameter || TypeClasses.IsPrimitive(part)),
            LiteralExpression literal => TypeClasses.IsPrimitive(literal.Type),
            LocalReferenceExpression { Local.Parameter: { } input } => caller.ParametersList.Contains(input),
            BinaryExpression { Operator: null or { IsSupplied: true } } binary => TypeClasses.IsPrimitive(binary.Type),
            InvocationExpression { Receiver: MethodReferenceExpression, Captures.Count: 0, EmptySpreads.Count: 0 } call => call.Method == caller,
            MethodReferenceExpression reference => reference.Method == caller,
            _ => false,
        });
    }
}