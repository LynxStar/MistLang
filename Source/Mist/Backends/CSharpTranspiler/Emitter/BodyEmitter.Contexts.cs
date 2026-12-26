using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// Emitted whether the body uses the name or not: the clause is what makes the method a context CONSUMER, and a
    /// transparent intermediate declares one precisely so the value stays reachable through it.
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
    /// A try/finally, because the value is popped and released whichever way the block leaves, a return or a throw
    /// included. The value goes into a local first, because the same instance is pushed and released and the expression
    /// must run once. Braced, because a sibling `with` or an ordinary block beside this one may bind the same name.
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

        var valueType = withBlock.Value.Type;
        var releaseInstalled = DropInsertion.ReleasesInWith(valueType);
        var contract = releaseInstalled ? null : DisposableContract(valueType);
        var releaseSource = EmitContextValue(withBlock, bound, releaseInstalled || contract is not null, writer, diagnostics);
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
            else if((releaseInstalled || contract is not null)
                && (owning is not null ? plan.ReleaseOf(owning) is not LifetimeRelease.None : !plan.Tiers.IsView(withBlock)))
            {
                var receiver = releaseSource ?? bound;
                EmitGuarded(flag, WithRelease(receiver, valueType, contract), writer);
            }
        }
    }

    private static string WithRelease(string receiver, IMistType valueType, IMistType? contract)
    {
        if(contract is null)
        {
            return DropInsertion.ReleaseInstalled(receiver, valueType, AwaitsReleases);
        }

        if(IsDisposableInterface(contract))
        {
            return $"(({TypeNames.Of("System.IDisposable")}){receiver})?.Dispose();";
        }

        var present = TemporaryName();
        return $"if ({receiver} is {TypeNameEmitter.Emit(contract)} {present}) {{ {DropInsertion.Release(present, contract, AwaitsReleases)} }}";
    }

    private static bool IsDisposableInterface(IMistType type)
    {
        return type is AbstractType { Assembly.Kind: MistAssemblyKind.Ambient, FullyQualifiedName: "System.IDisposable" };
    }

    private static IMistType? DisposableContract(IMistType type)
    {
        type = Unaliased(type);
        type = Unaliased(OptionalUnion.InnerType(type) ?? type);
        if(type is not TypeParameter parameter)
        {
            return IsDisposableInterface(type) ? type : null;
        }

        var constraints = new Queue<(IMistType Type, IMistType Receiver)>();
        var visited = new HashSet<TypeParameter>();
        collect(parameter);
        if(constraints.FirstOrDefault(item => IsDisposableInterface(item.Type)).Type is not { } disposable)
        {
            return null;
        }

        var manual = false;
        var enclosing = EnclosingType ?? FieldReceiver.Emitting;
        var owner = enclosing is null ? null : Definition(enclosing) as MistType;
        var seen = new HashSet<MemberType>();
        while(constraints.TryDequeue(out var item))
        {
            var (constraint, receiver) = item;
            if(Definition(constraint) is not MemberType member || IsDisposableInterface(constraint) || !seen.Add(member))
            {
                continue;
            }

            if(member.MethodsList.Find(method => method is
                { Name: "Drop", ParametersList.Count: 0, TypeParametersList.Count: 0, Modifiers.IsStatic: false }) is { } drop
                && DropInsertion.ExitAction(constraint) == "Drop")
            {
                if(MemberAccess.Admits(owner, owner?.Assembly, drop.Modifiers.Accessibility, member, receiver))
                {
                    return drop.Modifiers.Accessibility == Accessibility.Protected ? receiver : constraint;
                }

                manual |= member.Assembly.HasMistSource;
            }

            manual |= member is ClassType { Assembly.HasMistSource: true }
                && member.MethodsList.Exists(method => method is
                {
                    Name: "Dispose", ParametersList.Count: 0, TypeParametersList.Count: 0,
                    Modifiers: { IsStatic: false, Accessibility: Accessibility.Public }
                } && OptionalUnion.IsVoid(method.ReturnType));

            if(member.Assembly.Kind != MistAssemblyKind.Ambient)
            {
                foreach(var parent in ConversionRelation.Bases(constraint))
                {
                    constraints.Enqueue((parent, receiver));
                }
            }
        }

        return manual ? null : disposable;

        void collect(TypeParameter current)
        {
            if(!visited.Add(current))
            {
                return;
            }

            foreach(var bound in current.ConstraintsList.OfType<TypeConstraint>())
            {
                var candidate = Unaliased(bound.ConstraintType);
                if(candidate is TypeParameter next)
                {
                    collect(next);
                }
                else
                {
                    constraints.Enqueue((candidate, candidate));
                }
            }
        }
    }

    private static string? EmitContextValue(
        WithBlockStatement scope, string bound, bool releases, CSharpWriter writer, DiagnosticBag diagnostics)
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
        if(!releases)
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
                writer.WriteLine(DropInsertion.ReleaseInstalled(name, type, AwaitsReleases));
            }
        }
        else if(release is not LifetimeRelease.None)
        {
            writer.WriteLine(DropInsertion.ReleaseInstalled(name, type, AwaitsReleases));
        }
    }
}