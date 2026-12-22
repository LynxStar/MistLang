using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// A `with Type name` clause read at body entry. Emitted whether the body uses the name or not:
    /// the clause is what makes the method a context CONSUMER, and a transparent intermediate declares
    /// one precisely so the value stays reachable through it.
    /// </summary>
    private static void EmitContextBindings(Method method, CSharpWriter writer)
    {
        if(method.ContextBindingsList.Count > 0)
        {
            ContextLowering.Require();
        }

        foreach(var binding in method.ContextBindingsList)
        {
            var type = TypeNameEmitter.Emit(binding.ContextType);
            var peek = ContextKeyWitnesses.Held(binding.ContextType) is { } held
                ? $"{TypeNames.Of("MistContext")}.Peek({held})"
                : $"{TypeNames.Of("MistContext")}.Peek<{TypeNameEmitter.EmitContextKey(binding.ContextType)}>()";

            writer.WriteLine($"var {IdentifierSpelling.Of(binding.Identifier)} = ({type}){peek};");
        }
    }

    /// <summary>
    /// <c>with(x) { ... }</c>: the value is made ambient for the block and dropped on the way out,
    /// whichever way the block leaves -- hence try/finally, which is the only C# that survives a
    /// return or a throw from inside.
    /// <para>
    /// Evaluated into a temporary first, because the same instance is pushed, popped and dropped and
    /// the expression must run once.
    /// </para>
    /// <para>
    /// BRACED, so that the binding is scoped to the block Mist scoped it to. Without this the local
    /// lands in the enclosing method and two sibling `with`s binding the same name collide, as does a
    /// `with` beside an ordinary block reusing it.
    /// </para>
    /// </summary>
    private static void EmitWithBlock(
        WithBlockStatement withBlock, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using(writer.Block())
        {
            EmitWithScope(withBlock, writer, diagnostics);
        }
    }

    private static void EmitWithScope(
        WithBlockStatement withBlock, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        ContextLowering.Require();

        var binding = withBlock.Binding;
        var bound = binding is not null ? LocalNames.Of(binding) : TemporaryName();

        var keyed = ContextKeyWitnesses.Held(withBlock.KeyType);
        var type = keyed ?? TypeNameEmitter.EmitContextKey(withBlock.KeyType);
        EvaluateAhead(withBlock.Captures, writer, diagnostics);
        using var apart = EvaluateApart(withBlock.Value, writer, diagnostics);

        var releaseSource = EmitContextValue(withBlock, bound, writer, diagnostics);
        var plan = LifetimeLowering.Active;
        var owning = binding is not null && plan.Covers(binding) ? binding : null;
        var flag = owning is null ? null : LifetimeLowering.Flag(owning, owned: true, writer);
        using var scopedFlag = LifetimeLowering.EnterScope(withBlock, writer);
        writer.WriteLine(keyed is null ? $"{TypeNames.Of("MistContext")}.Push<{type}>({bound});" : $"{TypeNames.Of("MistContext")}.Push({type}, {bound});");
        writer.WriteLine("try");

        using(writer.Block())
        {
            EmitBlock(withBlock.Body, writer, diagnostics);
        }

        writer.WriteLine("finally");

        using(writer.Block())
        {
            writer.WriteLine(keyed is null ? $"{TypeNames.Of("MistContext")}.Pop<{type}>();" : $"{TypeNames.Of("MistContext")}.Pop({type});");

            if(plan.ReleaseAt(withBlock) is var (held, release))
            {
                EmitScopeRelease(held, release, withBlock, releaseSource, writer);
            }
            else if(DropInsertion.ReleasesInstalled(withBlock.Value.Type)
                && (owning is not null ? plan.ReleaseOf(owning) is not LifetimeRelease.None : !plan.Tiers.IsView(withBlock)))
            {
                EmitGuarded(flag, DropInsertion.Release(releaseSource ?? bound, withBlock.Value.Type, AwaitsReleases), writer);
            }
        }
    }

    private static string? EmitContextValue(
        WithBlockStatement scope, string bound, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var value = scope.Value;
        var key = scope.KeyType;
        if(ReferenceEquals(key, value.Type)
            || (UnionMembers.Union(key) is null && UnionMembers.Union(TypeNameEmitter.Closed(key)) is null))
        {
            EmitPatternSequenced(scope, value, $"var {bound} = ", writer, diagnostics);
            return null;
        }

        var declaration = $"{TypeNameEmitter.Emit(key)} {bound} = ";
        if(!DropInsertion.ReleasesInstalled(value.Type))
        {
            EmitPatternSequenced(scope, value, declaration, writer, diagnostics, slot: key);
            return null;
        }

        // A union conversion can widen to a member whose type has a different release obligation.
        var source = TemporaryName();
        EmitPatternSequenced(scope, value, $"var {source} = ", writer, diagnostics);
        var reference = new LocalReferenceExpression(value.Node, new LocalVariable(source, value.Type));
        writer.Write(declaration);
        EmitEntering(reference, key, writer, diagnostics);
        writer.Append(";");
        writer.AppendLine();
        return source;
    }

    /// <summary>
    /// A with given a value something else in the body holds releases it through that holder: what the
    /// holder still owns when the scope ends, under its flag where it has one, which the release clears
    /// so the holder's own scope does not release it again.
    /// </summary>
    private static void EmitScopeRelease(
        object held, LifetimeRelease release, WithBlockStatement scope, string? releaseSource, CSharpWriter writer)
    {
        var (name, type) = held switch
        {
            LocalVariable local when releaseSource is not null && ReferenceEquals(local, scope.Binding) => (releaseSource, scope.Value.Type),
            LocalVariable local => (LocalNames.Of(local), local.Type),
            Parameter parameter when scope.Value is LocalReferenceExpression { Local: { } reached } && ReferenceEquals(reached.Parameter, parameter)
                => (LocalNames.Of(reached), parameter.Type),
            Parameter parameter => (IdentifierSpelling.Of(parameter.Name), parameter.Type),
            Field field => ($"this.{IdentifierSpelling.Of(field.Name)}", field.Type),
            _ => throw new InvalidOperationException($"ICE: a with scope cannot release a {held.GetType().Name}."),
        };

        if(LifetimeLowering.FlagOf(held) is { } flag)
        {
            writer.WriteLine($"if ({flag})");

            using(writer.Block())
            {
                writer.WriteLine($"{flag} = false;");
                writer.WriteLine(DropInsertion.Release(name, type, AwaitsReleases));
            }
        }
        else if(release is not LifetimeRelease.None)
        {
            writer.WriteLine(DropInsertion.Release(name, type, AwaitsReleases));
        }
    }
}