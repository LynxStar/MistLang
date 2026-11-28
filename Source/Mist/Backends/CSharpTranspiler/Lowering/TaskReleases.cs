using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// How a holder completes the task it holds (ownership-v3 Requirement 19.1): an await where the C# body is async,
/// a blocking completion where C# forbids one, which is a constructor, an operator, a conversion, a <c>Drop()</c>,
/// a member with a by-reference parameter or receiver (CS1988) and a struct's instance member, whose async copy of
/// <c>this</c> would lose its writes.
/// </summary>
internal static class TaskReleases
{
    public static bool CanAwait(Method method)
    {
        var declaration = method.SourceDeclaration ?? method;
        return declaration is not (Constructor or Operator or CastOperator)
            && declaration is not { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false }
            && declaration.DeclaringType is not AbstractType
            && !declaration.ParametersList.Exists(parameter => parameter.Modifier.IsRef || LendingConvention.ByLocation(parameter))
            && !StructReceivers.ByLocation(declaration) && !AsyncPromotion.TakesReceiver(declaration)
            && !(declaration.DeclaringType is StructType && !declaration.Modifiers.IsStatic)
            && !(declaration.Body is { } body && StructLeases.Holds(body));
    }

    public static bool OwesAwait(Block body, Method? method = null)
    {
        var plan = LocalLifetimes.Plan(body, method);
        return AsyncLifts.DiscardsTask(body) || AsyncLifts.ReplacesHeldField(body) || PendingTasks.SettlesIn(body) || DropInsertion.ReleasedBindings(body, plan).Exists(declaration => TaskResult.Awaits(declaration.Local.Type))
            || plan.Replacements.Any(replacement => TaskResult.Awaits(replacement.Assignment.Target.Type))
            || DropInsertion.ReleasedTargets(body, plan).Exists(target => TaskResult.Awaits(target.Type))
            || (method is not null && DropInsertion.ReleasedParameters(method, body, plan).Exists(released => TaskResult.Awaits(released.Parameter.Type)));
    }

    public static Field? HeldField(Expression target)
    {
        var field = target switch
        {
            FieldReferenceExpression reference => reference.Field,
            MemberAccessExpression { Receiver: ThisExpression or LocalReferenceExpression, Member: FieldResult found } => found.Field,
            _ => null,
        };

        return field is { Modifiers.IsStatic: false } && TaskResult.Awaits(field.Type) ? field : null;
    }

    public static string Completion(string name, IMistType type, bool blocking)
    {
        if(TaskResult.IsValueTask(type) && TaskResult.Of(type) is { } result && DropInsertion.Releases(result))
        {
            var taken = BodyEmitter.TemporaryName();
            var completed = blocking ? $"{name}.AsTask().GetAwaiter().GetResult()" : $"(await {name})";
            return $"if ({completed} is {{ }} {taken}) {{ {DropInsertion.DropChain(taken, result)}; }}";
        }

        if(TaskResult.IsTask(type))
        {
            return blocking ? $"{Complete(name)};" : $"await {name};";
        }

        if(UnionMembers.Union(TypeNameEmitter.Closed(type)) is { } union && OptionalUnion.InnerType(union) is { } inner)
        {
            var present = BodyEmitter.TemporaryName();
            return $"if ({name} is {{ }} {present}) {{ {Completion(present, inner, blocking)} }}";
        }

        return blocking ? $"{DropInsertion.ScopeExitChain(name, type)};" : $"await {name}.{UnionDropEmitter.AwaitAtScopeExit}();";
    }

    public static string Complete(string task)
    {
        TaskCombinators.Completes();
        return $"MistTasks.Complete({task})";
    }
}