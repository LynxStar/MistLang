using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Emits an ancestor struct's constructor as a private initializer method on the struct that
/// absorbed it, so a derived constructor can run base initialization by calling it. A C# struct has
/// no base to chain to, and this is what stands in for the chain.
/// <para>
/// The initializer takes the ancestor constructor's OWN parameters, which is what lets its body and
/// its chain arguments emit verbatim: every name they use is already in scope. Being a method also
/// means an argument is evaluated once because C# argument passing says so, and that a
/// <c>return</c> in the base body ends base initialization rather than the derived constructor that
/// called it.
/// </para>
/// </summary>
internal static class StructInitEmitter
{
    /// <summary>
    /// Every overload of one ancestor's constructors shares a name, so a call can name it without knowing
    /// which overload it will bind to. C# source cannot spell the reserved characters that keep a name like
    /// <c>.ctor</c> from colliding, hence the check against names the struct already uses.
    /// </summary>
    public static Dictionary<StructType, string> BuildNames(FlattenedStruct flattened)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach(var method in flattened.Methods)
        {
            _ = taken.Add(method.Name);
        }

        foreach(var field in flattened.Fields)
        {
            _ = taken.Add(field.Name);
        }

        foreach(var property in flattened.Properties)
        {
            _ = taken.Add(property.Name);
        }

        var names = new Dictionary<StructType, string>();
        foreach(var ancestor in flattened.Ancestors)
        {
            var baseName = $"__{TypeEmitter.DeclaredName(ancestor.Definition)}_ctor";
            var name = baseName;
            var suffix = 2;

            while(taken.Contains(name))
            {
                name = $"{baseName}{suffix}";
                suffix++;
            }

            _ = taken.Add(name);
            names[ancestor.Definition] = name;
        }

        return names;
    }

    /// <summary>
    /// Emits the synchronous instance initializers of <paramref name="ancestor"/>. All such overloads, rather
    /// than only the overload a particular chain targets: as C# overloads they let Roslyn resolve
    /// the call, so nothing here has to do overload resolution the model does not carry.
    /// </summary>
    public static void EmitFor(
        AbsorbedAncestor ancestor,
        IReadOnlyDictionary<StructType, string> names,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        ref bool anyEmitted,
        StructType? owner = null)
    {
        using var inherited = TypeEmitter.Substituting(ancestor.Path);

        foreach(var constructor in ancestor.Definition.ConstructorsList)
        {
            if(constructor.Modifiers.IsStatic || constructor.Body is null || AsyncConstruction.Applies(constructor))
            {
                continue;
            }

            TypeEmitter.SeparateMember(writer, ref anyEmitted);

            using var reached = UnsafeReach.Within(ancestor.Definition, [constructor.Body, .. constructor.ChainArgumentsList]);
            using var borrowedCarriers = BodyEmitter.EnterBorrowedCarriers(constructor);
            var parameters = ParameterEmitter.Emit(constructor.ParametersList, diagnostics, method: constructor);
            var construction = ConstructionLowering.TracksConstructor(constructor) ? ConstructionLowering.CallParameter : null;
            if(construction is not null)
            {
                parameters = $"{ConstructionLowering.Runtime()}.Call {construction}{(parameters.Length == 0 ? "" : ", " + parameters)}";
            }

            writer.WriteLine($"private void {names[ancestor.Definition]}({parameters})");

            using(writer.Block())
            {
                if(construction is not null && ConstructionLowering.TracksStructFields(ancestor.Definition))
                {
                    BodyEmitter.EmitConstructionReceiver(ancestor.Definition, construction, $"{construction}.Receiver",
                        initializeFields: constructor.ChainKind != ConstructorChainKind.This && !StructFieldInitializers.Deferred(owner ?? ancestor.Definition),
                        writer, _ => emitBody());
                }
                else
                {
                    emitBody();
                }

                void emitBody()
                {
                    var receivers = ChainOperands.DeclareReceivers(constructor, writer);
                    ChainOperands.EmitScoped(receivers, writer, () =>
                    {
                        EmitChainCall(constructor, ancestor.Definition, names, writer, diagnostics, construction, receivers);
                        BodyEmitter.EmitMethodBody(constructor, constructor.Body, writer, diagnostics, owner: owner, construction: construction);
                    });
                }
            }
        }
    }

    /// <summary>
    /// Emits the call standing in for <paramref name="constructor"/>'s own chain, if it has one.
    /// The arguments use the selected initializer's parameter types to preserve callable overloads.
    /// </summary>
    public static void EmitChainCall(
        Constructor constructor,
        StructType declaringStruct,
        IReadOnlyDictionary<StructType, string> names,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        string? construction = null,
        IReadOnlyList<ChainOperands.Captured>? receivers = null)
    {
        var implicitConstructor = constructor is { ChainKind: ConstructorChainKind.None, Modifiers.IsStatic: false }
            ? ImplicitChains.Of(declaringStruct) as Constructor
            : null;

        var target = constructor.ChainKind switch
        {
            ConstructorChainKind.This => declaringStruct,
            ConstructorChainKind.Base => UnwrapBaseStruct(declaringStruct.BaseType),
            ConstructorChainKind.None when implicitConstructor?.Body is not null => UnwrapBaseStruct(declaringStruct.BaseType),
            _ => null,
        };

        if(target is null)
        {
            return;
        }

        if(!names.TryGetValue(target, out var name))
        {
            if(constructor.ChainKind != ConstructorChainKind.This)
            {
                return;
            }

            name = $"this = new {TypeNameEmitter.Emit(declaringStruct)}";
        }

        var selected = constructor.ChainedConstructor ?? implicitConstructor;
        var tracked = selected is not null && ConstructionLowering.TracksConstructor(selected);
        var call = tracked ? BodyEmitter.TemporaryName() : null;
        var leading = tracked ? $"{ConstructionLowering.Runtime()}.Begin(out var {call})" : "";
        if(tracked && BodyEmitter.ShareConstructionReceiver() is { } receiver)
        {
            leading += $".WithReceiver({receiver})";
        }

        if(implicitConstructor?.ParametersList is [{ IsFlattened: true } parameter])
        {
            var substitution = TypeSubstitution.ForReceiver(declaringStruct.BaseType as ConstructedType);
            var parameterType = substitution.Apply(parameter.Type, interner: null);
            var prefix = tracked ? leading + ", " : "";
            ChainOperands.EmitAbandoned([], [.. ChainOperands.OwedAtCall(constructor, held: null, [])], writer,
                () => writer.WriteLine($"{name}({prefix}{IdentifierSpelling.Of(parameter.Name)}: new {TypeNameEmitter.Emit(parameterType)} {{ }});"));
            return;
        }

        var arguments = ChainCalls.Of(constructor);
        ShiftedPackElements.Refuse(arguments, diagnostics);
        using var lifetimes = arguments is null ? LifetimeLowering.EnterSwitchFields(constructor.ChainArgumentsList) : null;
        if(arguments is null)
        {
            ChainOperands.EmitAbandoned([], [.. ChainOperands.OwedAtCall(constructor, held: null, [])], writer, emitCall);
        }
        else
        {
            EmitHolding(constructor, arguments, writer, diagnostics, emitCall, receivers ?? []);
        }

        void emitCall()
        {
            using var trackedArguments = ConstructionLowering.EnterChainArguments(constructor, tracked ? construction : null);
            using(BodyEmitter.EmitHoisted(
                UnitHoisting.Plan(constructor.ChainArgumentsList, constructor.ChainedConstructor?.ParametersList), writer, diagnostics))
            {
                writer.Write($"{name}(");
                writer.Append(leading);
                if(tracked && BodyEmitter.HasArguments(constructor.ChainArgumentsList, selected?.ParametersList))
                {
                    writer.Append(", ");
                }

                BodyEmitter.EmitArguments(constructor.ChainArgumentsList, constructor.ChainedConstructor?.ParametersList,
                    constructor.ChainParameterTypes, writer, diagnostics, constructor.ChainedConstructor, call);
                writer.Append(");");
                writer.AppendLine();
            }
        }
    }

    private static void EmitHolding(Constructor constructor, NewExpression call, CSharpWriter writer, DiagnosticBag diagnostics, Action emitCall,
        IReadOnlyList<ChainOperands.Captured> receivers)
    {
        var plan = ChainLifetimes.Of(EmissionFlow.Graphs, constructor)?.OfCall(EmissionFlow.Graphs, call);
        var released = ChainOperands.Released(constructor, plan, mayThrow: true).ToList();
        if(released.Count == 0 || !ReferenceEquals(LifetimeLowering.Active, LifetimePlan.Empty))
        {
            StatementHost.EmitInPlace(call, writer, diagnostics, emitCall, receivers);
            return;
        }

        using var lifetimes = LifetimeLowering.Enter(plan ?? LocalLifetimes.Plan(EmissionFlow.Graphs, call, handsOn: true));
        StatementHost.Adopt(receivers);
        var owed = new List<ChainOperands.Owed>();
        foreach(var (parameter, release) in released)
        {
            var flag = release is LifetimeRelease.Guarded ? LifetimeLowering.Flag(parameter, owned: true, writer) : null;
            if(flag is not null)
            {
                LifetimeLowering.Carry(parameter, flag);
            }

            owed.Add(ChainOperands.Owe(constructor, parameter, flag));
        }

        ChainOperands.EmitAbandoned([], owed, writer, () => BodyEmitter.EmitOwning(call, writer, diagnostics, emitCall));
    }

    private static StructType? UnwrapBaseStruct(MistType? baseType)
    {
        return baseType switch
        {
            StructType direct => direct,
            ConstructedType { Definition: StructType definition } => definition,
            _ => null,
        };
    }
}