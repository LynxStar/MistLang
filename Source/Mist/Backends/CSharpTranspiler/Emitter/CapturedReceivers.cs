using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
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
            if(node is LocalDeclarationStatement declaration)
            {
                _ = declarations.Add(declaration.Local);
            }
            else if(node is FunctionReferenceExpression { Receiver: { } receiver } reference
                && BaseMembers.Of(reference) is { } reach
                && BodyEmitter.Unlocated(receiver) is LocalReferenceExpression local
                && Captures(local.Local, reach))
            {
                captures.Add(local.Local);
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

    internal static bool Captures(LocalVariable local, Reach reach)
    {
        return !local.IsRef && (local.Parameter is null || !LendingConvention.PassesLocation(local.Parameter))
            && TypeNameEmitter.Closed(local.Type) is TypeParameter type && !TypeNameEmitter.IsReferenceKind(type)
            && BaseMembers.UsesConstraint(type, reach) && SlotBases.Has((MemberType)reach.Closing.Definition);
    }

    public static string? Box(LocalVariable local)
    {
        return current?.boxes.GetValueOrDefault(local);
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
            writer.WriteLine("public T Value = value;");
            writer.WriteLine("public TDelegate Bind<TDelegate>(System.Func<MistǀReceiver<T>, TDelegate> structure, System.Func<T, TDelegate> reference) => typeof(T).IsValueType ? structure(this) : reference(Value);");
            writer.WriteLine("public T Replace(ref MistǀReceiver<T> place) { place = this; return Value; }");
        }
    }
}