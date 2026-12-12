using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed class CapturedReceivers : IDisposable
{
    [ThreadStatic]
    private static CapturedReceivers? current;

    [field: ThreadStatic]
    public static bool Used { get; private set; }

    private readonly Dictionary<LocalVariable, string> boxes = new(ReferenceEqualityComparer.Instance);

    public static IDisposable? Enter(Block body)
    {
        if(current is not null)
        {
            return null;
        }

        var scope = new CapturedReceivers();
        var declarations = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        var captures = new List<LocalVariable>();
        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            declarations.UnionWith(Bindings(node));

            if(node is FunctionReferenceExpression { Receiver: { } receiver } reference
                && BaseMembers.Of(reference) is { } reach
                && BodyEmitter.Unlocated(receiver) is LocalReferenceExpression local
                && StorageOwner(local.Local) is { } owner && Captures(owner, reach))
            {
                captures.Add(owner);
            }
        }

        foreach(var local in captures.Distinct())
        {
            if(local.Parameter is not null || declarations.Contains(local))
            {
                scope.boxes.Add(local, BodyEmitter.TemporaryName());
            }
        }

        current = scope;
        return scope;
    }

    internal static IReadOnlyList<LocalVariable> Bindings(object node)
    {
        return node switch
        {
            LocalDeclarationStatement declaration => [declaration.Local],
            ForEachStatement iteration => [iteration.Variable],
            LambdaExpression lambda => lambda.Parameters,
            _ => [],
        };
    }

    internal static bool Captures(LocalVariable local, Reach reach)
    {
        return !local.IsRef && (local.Parameter is null || !LendingConvention.PassesLocation(local.Parameter))
            && ValueCapableParameter(local.Type) && BaseMembers.UsesConstraint(local.Type, reach);
    }

    private static bool ValueCapableParameter(IMistType type)
    {
        return TypeNameEmitter.Closed(type) is TypeParameter parameter && !TypeNameEmitter.IsReferenceKind(parameter);
    }

    internal static LocalVariable? StorageOwner(LocalVariable local)
    {
        while(local.IsRef)
        {
            if(local.Referent is not { } referent || BodyEmitter.Unlocated(referent) is not LocalReferenceExpression origin)
            {
                return null;
            }

            local = origin.Local;
        }

        return local;
    }

    internal static bool CanRebindByRef(LocalVariable local)
    {
        return ValueCapableParameter(local.Type)
            && (local.Parameter is { } parameter
                ? parameter.Modifier is { IsRef: true, IsReadonly: false, Direction: not ByRefDirection.Out }
                : local is { IsRef: true, IsReadonly: false });
    }

    public static string? Box(LocalVariable local)
    {
        return current?.boxes.GetValueOrDefault(local);
    }

    public static string? TargetBox(LocalVariable local)
    {
        return current is not null && StorageOwner(local) is { } owner ? Box(owner) : null;
    }

    public static string BoxType(LocalVariable local)
    {
        Used = true;
        return $"global::MistǀReceiver<{TypeNameEmitter.Emit(local.Type)}>";
    }

    public static string? Read(LocalVariable local)
    {
        return Box(local) is { } box ? $"{box}.Value" : null;
    }

    public static string? ParameterRead(Parameter parameter)
    {
        var local = current?.boxes.Keys.FirstOrDefault(local => ReferenceEquals(local.Parameter, parameter));
        return local is null ? null : Read(local);
    }

    public static void EmitBinding(LocalVariable local, string value, CSharpWriter writer)
    {
        if(Box(local) is { } box)
        {
            writer.WriteLine($"var {box} = new {BoxType(local)}({value});");
        }
    }

    public static void EmitParameters(Method method, Func<Parameter, string>? spell, CSharpWriter writer)
    {
        if(current is null)
        {
            return;
        }

        foreach(var local in current.boxes.Keys)
        {
            if(local.Parameter is { } parameter && method.ParametersList.Contains(parameter))
            {
                var name = spell?.Invoke(parameter) ?? IdentifierSpelling.Of(parameter.Name);
                EmitBinding(local, name, writer);
            }
        }
    }

    public void Dispose()
    {
        current = null;
    }

    public static void Reset()
    {
        Used = false;
    }

    public static void EmitRuntime(CSharpWriter writer)
    {
        writer.WriteLine("[System.Runtime.CompilerServices.CompilerGenerated]");
        writer.WriteLine("internal sealed class MistǀReceiver<T>(T value)");
        using(writer.Block())
        {
            writer.WriteLine("private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MistǀReceiver<T>, Target> targets = new();");
            writer.WriteLine("public T Value = value;");
            writer.WriteLine("public TDelegate Bind<TDelegate>(System.Func<Target, TDelegate> structure, System.Func<T, TDelegate> reference)");
            using(writer.Block())
            {
                writer.WriteLine("if (!typeof(T).IsValueType) return reference(Value);");
                writer.WriteLine("return structure(targets.GetValue(this, receiver => new Target(receiver)));");
            }

            writer.WriteLine("public T Rebind(T replacement)");
            using(writer.Block())
            {
                writer.WriteLine("if (targets.TryGetValue(this, out var target))");
                using(writer.Block())
                {
                    writer.WriteLine("target.Detach(Value);");
                    writer.WriteLine("targets.Remove(this);");
                }

                writer.WriteLine("return Value = replacement;");
            }

            // A ref parameter can still alias Value after a replacement, so detach the delegate's target at the write.
            writer.WriteLine("public static T Rebind(ref T location, T replacement)");
            using(writer.Block())
            {
                writer.WriteLine("foreach (var entry in targets)");
                using(writer.Block())
                {
                    writer.WriteLine("if (System.Runtime.CompilerServices.Unsafe.AreSame(ref entry.Key.Value, ref location)) return entry.Key.Rebind(replacement);");
                }

                writer.WriteLine("return location = replacement;");
            }

            writer.WriteLine("public sealed class Target(MistǀReceiver<T> receiver)");
            using(writer.Block())
            {
                writer.WriteLine("private MistǀReceiver<T>? current = receiver;");
                writer.WriteLine("private T detached = default!;");
                writer.WriteLine("public ref T Value => ref (current is { } active ? ref active.Value : ref detached);");
                writer.WriteLine("public void Detach(T value) { detached = value; current = null; }");
            }
        }
    }
}