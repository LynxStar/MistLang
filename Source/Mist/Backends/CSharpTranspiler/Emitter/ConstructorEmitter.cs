using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class ConstructorEmitter
{
    /// <param name="structInitNames">
    /// The per-ancestor initializer names when the declaring type is a struct, which turns a chain
    /// clause C# cannot express into a call at the top of the body. A same-type chain keeps its
    /// native clause so C# runs declaration initializers only in the target constructor.
    /// Null for a class, which keeps its real chain clause.
    /// </param>
    /// <param name="nameOverride">
    /// The emitted constructor name when the constructor is written into a type other than the
    /// one that declared it -- a newtype duplicating its source's members emits them under its
    /// own name. Null emits under the declaring type's name.
    /// </param>
    public static void Emit(
        Constructor constructor,
        MemberType declaringType,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        IReadOnlyDictionary<StructType, string>? structInitNames = null,
        string? nameOverride = null)
    {
        if(IntrinsicCloneEmitter.Forwards(constructor.Modifiers, declaringType))
        {
            IntrinsicCloneEmitter.EmitConstructor(constructor, writer, diagnostics);
            return;
        }

        if(AsyncConstruction.Applies(constructor))
        {
            AsyncConstructorEmitter.Emit(constructor, (ConcreteType)declaringType, writer, diagnostics);
            return;
        }

        using var constructionScope = constructor.Modifiers.IsStatic ? ConstructorWitnesses.NativeScope() : null;
        var modifiers = ResolveModifiers(constructor, declaringType);
        var parameters = ParameterEmitter.Emit(constructor.ParametersList, diagnostics);
        var concrete = declaringType as ConcreteType;
        var witnesses = constructor.Modifiers.IsStatic || concrete is null ? [] : DefaultWitnesses.Stored(concrete);
        var constructionWitnesses = constructor.Modifiers.IsStatic || concrete is null ? [] : ConstructorWitnesses.Stored(concrete);
        var routed = constructor.Modifiers.IsStatic || concrete is null ? [] : SlotRoutes.Carried(concrete);
        var parts = SlotRoutes.HiddenParameters(routed)
            .Concat(witnesses.Select(DefaultConstraintWitness.Parameter)).Concat(ConstructorWitnesses.Parameters(constructionWitnesses)).ToList();
        parts.AddRange(ContextKeyWitnesses.Parameters(constructor));
        using var contextScope = ContextKeyWitnesses.Entering(constructor);
        var marker = OverloadNames.Marker(constructor);

        if(marker is not null)
        {
            parts.Insert(0, OverloadNames.MarkerParameter(marker));
        }

        if(parameters.Length > 0)
        {
            parts.Add(parameters);
        }

        if((witnesses.Count > 0 || constructionWitnesses.Count > 0) && concrete is not null)
        {
            var supplied = SlotRoutes.HiddenNames(routed).Concat(DefaultWitnesses.CompatibilityArguments(concrete, factory: false)).ToList();
            supplied.AddRange(ContextKeyWitnesses.Erased(constructor));
            supplied.AddRange(constructor.ParametersList.Select(parameter => ArgumentKeywords.For(parameter) + IdentifierSpelling.Of(parameter.Name)));
            var compatible = string.Join(", ", SlotRoutes.HiddenParameters(routed).Append(parameters).Where(part => part.Length > 0));

            if(marker is not null)
            {
                supplied.Insert(0, OverloadNames.MarkerArgument(marker));
                compatible = string.Join(", ", new[] { OverloadNames.MarkerParameter(marker), compatible }.Where(part => part.Length > 0));
            }

            writer.WriteLine($"{modifiers}{nameOverride ?? TypeEmitter.CleanName(declaringType)}({compatible}) : this({string.Join(", ", supplied)})");
            using(writer.Block())
            {
            }

            writer.WriteBlankLine();
        }

        // The name comes from the declaring type rather than the constructor, so it matches
        // whatever the type was emitted as.
        AttributeEmitter.EmitLines(constructor.DeclaredAttributesList, writer, diagnostics);
        writer.Write($"{modifiers}{nameOverride ?? TypeEmitter.CleanName(declaringType)}({string.Join(", ", parts)})");

        var loweredToCall = declaringType is StructType && structInitNames is not null
            && constructor.ChainKind != ConstructorChainKind.This;
        var hosted = new List<StatementHost.Hosted>();

        if(!loweredToCall && constructor.ChainKind != ConstructorChainKind.None)
        {
            var target = constructor.ChainKind == ConstructorChainKind.This ? "this" : "base";
            writer.Append($" : {target}(");
            var targetType = constructor.ChainKind == ConstructorChainKind.This ? concrete : concrete?.BaseType;
            var targetDeclaration = targetType is null ? null : ProgramModel.Construction.Defaultability.DeclarationOf(targetType);
            var forwarded = targetDeclaration is null ? [] : DefaultWitnesses.ConstructionArguments(targetDeclaration, targetType!);
            var throughBase = TypeSubstitution.ForReceiver(constructor.ChainKind == ConstructorChainKind.Base ? targetType as ConstructedType : null);
            forwarded?.AddRange(constructor.ChainedConstructor is { } reached
                ? ContextKeyWitnesses.Arguments(reached, ContextBinding.TypesOf(reached, key => throughBase.Apply(key, interner: null)))
                : []);
            forwarded?.InsertRange(0, constructor.ChainKind == ConstructorChainKind.This
                ? SlotRoutes.HiddenNames(routed)
                : BodyEmitter.SlotValues(targetType, diagnostics));

            if(OverloadNames.Marker(constructor.ChainedConstructor) is { } chainedMarker)
            {
                forwarded ??= [];
                forwarded.Insert(0, OverloadNames.MarkerArgument(chainedMarker));
            }

            if(forwarded is { Count: > 0 })
            {
                writer.Append(string.Join(", ", forwarded));

                if(BodyEmitter.HasArguments(constructor.ChainArgumentsList, constructor.ChainedConstructor?.ParametersList))
                {
                    writer.Append(", ");
                }
            }

            // Through the call path whenever nothing has to be hoisted, so a flat argument list into
            // a value pack is packed exactly as a `new` of the same constructor packs it.
            var hoists = constructor.ChainArgumentsList.Exists(argument => BodyEmitter.NeedsStatements(argument, discarded: false));

            if(!hoists)
            {
                BodyEmitter.EmitArguments(constructor.ChainArgumentsList, constructor.ChainedConstructor?.ParametersList,
                    constructor.ChainParameterTypes, writer, diagnostics, constructor.ChainedConstructor);
            }

            for(var i = 0; hoists && i < constructor.ChainArgumentsList.Count; i++)
            {
                if(i > 0)
                {
                    writer.Append(", ");
                }

                var argument = constructor.ChainArgumentsList[i];
                var parameter = constructor.ChainedConstructor is { } chained && i < chained.ParametersList.Count
                    ? chained.ParametersList[i]
                    : null;
                var closed = constructor.ChainParameterTypes is { } types && i < types.Count ? types[i] : null;

                if(!BodyEmitter.NeedsStatements(argument, discarded: false))
                {
                    if(parameter is not null)
                    {
                        writer.Append(ArgumentKeywords.For(parameter));
                    }

                    BodyEmitter.EmitArgument(argument, parameter, closed, writer, diagnostics, constructor.ChainedConstructor);
                }
                else if(StatementHost.Emit(
                    argument,
                    $"__ChainArgument{argument.Node.Span.Start}",
                    argument.Type,
                    constructor.ParametersList,
                    writer,
                    diagnostics) is { } host)
                {
                    hosted.Add(host);
                }
            }

            writer.Append(")");
        }

        if(!loweredToCall && constructor.ChainKind == ConstructorChainKind.None && !constructor.Modifiers.IsStatic
            && concrete?.BaseType is { } baseType)
        {
            EmitImplicitChain(concrete, baseType, writer, diagnostics);
        }

        writer.AppendLine();

        using(writer.Block())
        {
            if(concrete is not null && !constructor.Modifiers.IsStatic && constructor.ChainKind != ConstructorChainKind.This)
            {
                ValueRouteEmitter.EmitAssignments(concrete, writer);
                DefaultWitnesses.EmitAssignments(concrete, writer);
                DefaultWitnesses.EmitInitializers(concrete, writer, diagnostics);
            }

            if(loweredToCall)
            {
                StructInitEmitter.EmitChainCall(
                    constructor, (StructType)declaringType, structInitNames!, writer, diagnostics);
            }

            if(constructor.Body is not null)
            {
                // Through the same entry a method's body takes: a constructor carries `with` clauses
                // and owned parameters like any other callable, and emitting its block directly would
                // leave both silently undone.
                BodyEmitter.EmitMethodBody(constructor, constructor.Body, writer, diagnostics, owner: declaringType);
            }
        }

        StatementHost.EmitMethods(hosted, writer, diagnostics);
    }

    /// <summary>
    /// The clause an omitted chain stands for, written only where C#'s own implicit <c>base()</c>
    /// would pass too little: the base's witnesses, and the empty tuple that a value-pack parameter
    /// closed to no elements still receives, C# having no convention that packs nothing into it.
    /// </summary>
    internal static void EmitImplicitChain(ConcreteType derived, MistType baseType, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var reached = ImplicitChains.Of(derived) as Constructor;
        var closing = TypeSubstitution.ForReceiver(baseType as ConstructedType);
        var forwarded = ProgramModel.Construction.Defaultability.DeclarationOf(baseType) is { } baseDeclaration
            ? DefaultWitnesses.ConstructionArguments(baseDeclaration, baseType) ?? []
            : [];
        forwarded.AddRange(reached is null
            ? []
            : ContextKeyWitnesses.Arguments(reached, ContextBinding.TypesOf(reached, key => closing.Apply(key, interner: null))));
        var packs = reached?.ParametersList is [{ IsFlattened: true, Type: TupleType or NamedTupleType }];
        forwarded.InsertRange(0, BodyEmitter.SlotValues(baseType, diagnostics));

        if(forwarded.Count == 0 && !packs)
        {
            return;
        }

        writer.Append($" : base({string.Join(", ", forwarded)}");

        if(packs)
        {
            writer.Append(forwarded.Count > 0 ? ", " : "");
            BodyEmitter.EmitArguments([], reached!.ParametersList,
                reached.ParametersList.ConvertAll(parameter => closing.Apply(parameter.Type, interner: null)), writer, diagnostics, reached);
        }

        writer.Append(")");
    }

    private static string ResolveModifiers(Constructor constructor, MemberType declaringType)
    {

        if(constructor.Modifiers.IsStatic)
        {
            return "static ";
        }


        var accessibility = declaringType is StructType && constructor.ParametersList.Count == 0
            ? Accessibility.Public
            : constructor.Modifiers.Accessibility
            ;


        return MemberModifierEmitter.Emit(
            new MemberModifiers { Accessibility = accessibility }, emitReadonly: false);
    }
}