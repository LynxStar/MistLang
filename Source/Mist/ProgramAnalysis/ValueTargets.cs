using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

internal sealed record ValueTarget(Expression? Value, IMistType From, IMistType To, SyntaxNode? At, IReadOnlyList<Expression> About, bool RequiresIdentity = false)
{
    public IMistType? ReportedParameterType { get; init; }

    public Parameter? AbstractParameter { get; init; }

    public static ValueTarget Of(Expression value, IMistType to, params Expression[] alsoAbout)
    {
        return new ValueTarget(value, value.Type, to, value.Node, [value, .. alsoAbout]);
    }
}

internal static class ValueTargets
{
    public static IEnumerable<ValueTarget> Of(object node, TypeInterner interner)
    {
        switch(node)
        {
            case LocalDeclarationStatement { Initializer: ReplaceExpression { IsTake: true } }:
                break;

            case LocalDeclarationStatement { Initializer: { } initializer } local:
                yield return ValueTarget.Of(initializer, local.Local.Type);
                break;

            case RefRebindStatement rebind when SourceBinding.Of(node) is { Local: var target, Source: var referent }
                && StorageLocations.NotALocation(referent) is null:
                yield return ValueTarget.Of(referent, target.Type, rebind.Target) with { RequiresIdentity = true };
                break;

            case ReplaceExpression replacement when SourceWrite.Of(replacement) is { Kind: WriteKind.Replace } replace && ExchangeDecision.NotReplaceable(replace.Target) is null:
                yield return ValueTarget.Of(replace.Value, BorrowedElements.ReplacementType(replace.Target, replace.Value), replace.Target);
                break;

            case AssignmentExpression assignment when SourceWrite.Of(assignment) is { } write && StorageLocations.NotAssignable(write.Target) is null:
                yield return ValueTarget.Of(write.Value, StorageLocations.AssignedType(assignment, interner), write.Target);
                break;

            case CompoundAssignmentExpression { ResultType: not ErrorType } compound when SourceWrite.Of(compound) is { Target: var location } && StorageLocations.NotAssignable(location) is null:
                yield return new ValueTarget(null, compound.ResultType, location.Type, compound.Node, [compound, location]);
                break;

            case ReturnStatement { Value: { } value, TargetType: { } target }:
                yield return ValueTarget.Of(value, target);
                break;

            case InvocationExpression call:
                foreach(var pair in Arguments(call.Arguments, call.ParameterTypes, call.Signature, call.Node, interner, call.Form, AbstractSlot(call)))
                {
                    yield return pair;
                }

                break;

            case NewExpression creation:
                foreach(var pair in Construction(creation, interner))
                {
                    yield return pair;
                }

                break;

            case IndexExpression { Indexer: { } accessor, ParameterTypes: { } types } index:
                foreach(var pair in Arguments(index.Arguments, types, accessor, index.Node, interner, index.Form))
                {
                    yield return pair;
                }

                break;

            case IndexExpression { ParameterType: { } parameter } index:
                yield return ValueTarget.Of(index.Index, parameter);
                break;

            case FlagReadExpression read:
                yield return ValueTarget.Of(read.Flags, read.FlagsType);
                break;

            case FlagChangeExpression change:
                yield return ValueTarget.Of(change.Flags, change.FlagsType);
                yield return ValueTarget.Of(change.On, change.OnType);
                break;

            case ForEachStatement { ElementConversion: null } loop when EnumerableElement.OfLoop(loop.Collection.Type) is { } element:
                yield return new ValueTarget(null, element, loop.Variable.Type, loop.Collection.Node, [loop.Collection]);
                break;

            case TupleDeconstructionStatement deconstruction:
                foreach(var pair in Deconstruction(deconstruction))
                {
                    yield return pair;
                }

                break;

            default:
                foreach(var destination in ValueDestination.Of(node))
                {
                    yield return Conversion(destination);
                }

                break;
        }
    }

    private static ValueTarget Conversion(ValueDestination destination)
    {
        return ValueTarget.Of(destination.Value, ConversionType(destination));
    }

    public static IMistType ConversionType(ValueDestination destination)
    {
        return destination.Kind == DestinationKind.ArrayElement
            ? BorrowedElements.EntryTarget(destination.Type, destination.Value)
            : destination.Type;
    }

    public static IEnumerable<ValueTarget> Declared(MistType type, TypeInterner interner)
    {
        if(type is EnumType { UnderlyingType: { } underlying } enumType)
        {
            foreach(var variant in enumType.MembersList)
            {
                if(variant.Value is { } value)
                {
                    yield return ValueTarget.Of(value, underlying);
                }
            }
        }

        if(type is not MemberType member)
        {
            yield break;
        }

        var declarations = member.PropertiesList.Cast<object>().Concat(member.IndexersList).Concat((member as ConcreteType)?.FieldsList ?? []);
        foreach(var destination in declarations.SelectMany(ValueDestination.DeclaredBy))
        {
            yield return Conversion(destination);
        }

        foreach(var pair in Defaults((member as ConcreteType)?.DefaultBlock?.Entries ?? [], member as ConcreteType, interner))
        {
            yield return pair;
        }

        foreach(var constructor in (member as ConcreteType)?.ConstructorsList ?? [])
        {
            foreach(var pair in Arguments(
                constructor.ChainArgumentsList, constructor.ChainParameterTypes, constructor.ChainedConstructor,
                constructor.DeclarationNode, interner, constructor.ChainForm))
            {
                yield return pair;
            }
        }
    }

    private static IEnumerable<ValueTarget> Defaults(IReadOnlyList<DefaultEntry> entries, IMistType? holder, TypeInterner interner)
    {
        var (definition, closing) = holder switch
        {
            ConstructedType { Definition: ConcreteType generic } constructed => (generic, TypeSubstitution.ForReceiver(constructed)),
            ConcreteType concrete => (concrete, TypeSubstitution.Empty),
            _ => (null, TypeSubstitution.Empty),
        };

        foreach(var entry in entries)
        {
            if(definition?.FieldsList.Find(candidate => candidate.Name == entry.FieldName && !candidate.Modifiers.IsStatic) is not { } field)
            {
                continue;
            }

            var type = closing.Apply(field.Type, interner);

            if(entry is DefaultValueEntry valued)
            {
                yield return Conversion(ValueDestination.Default(valued.Value, type, field));
            }
            else if(entry is DefaultBindingEntry { BoundType: { } bound } binding)
            {
                yield return new ValueTarget(null, bound, type, binding.BindingNode, []);

                foreach(var pair in Defaults(binding.NestedEntries, bound, interner))
                {
                    yield return pair;
                }
            }
        }
    }

    public static IEnumerable<ValueTarget> Getters(ExtensionBlock block)
    {
        return block.PropertiesList.SelectMany(ValueDestination.DeclaredBy)
            .Where(destination => destination.Kind == DestinationKind.Getter).Select(Conversion);
    }

    private static IEnumerable<ValueTarget> Arguments(
        IReadOnlyList<Expression> arguments, IReadOnlyList<IMistType>? parameters, IOverload? callee, SyntaxNode? call,
        TypeInterner interner, CallForm? form = null, Method? abstractSlot = null)
    {
        if(parameters is null)
        {
            yield break;
        }

        var passed = arguments.Select(argument => argument is SpreadExpression ? null : argument.Type).ToList();

        if(ArgumentTargets.Unpaired(callee?.ParametersList, parameters, passed, interner) is { } slot)
        {
            var absorbed = arguments.Skip(slot.First).Take(slot.Count).ToList();

            if((absorbed.FirstOrDefault()?.Node ?? call) is { } at)
            {
                yield return new ValueTarget(null, slot.From, slot.To, at, absorbed);
            }
        }

        if(ArgumentTargets.Of(callee?.ParametersList, parameters, passed, interner, form) is not { } targets)
        {
            yield break;
        }

        foreach(var input in ArgumentInput.Bind(arguments, callee?.ParametersList))
        {
            if(input.Source is not SpreadExpression && targets[input.Index] is { } target)
            {
                var argument = input.Source;
                var parameter = input.Formal;
                var declared = callee is null ? null : input.In(abstractSlot?.ParametersList);

                if(parameter?.Modifier.RequiresStorageIdentity == true)
                {
                    var location = SlotBorrowArguments.Location(argument);
                    yield return new ValueTarget(argument, SlotBorrowArguments.DeclaredType(location), target, argument.Node, [argument], RequiresIdentity: true)
                    {
                        AbstractParameter = declared,
                    };
                }
                else
                {
                    yield return ValueTarget.Of(argument, target) with
                    {
                        AbstractParameter = declared,
                        ReportedParameterType = form is { UncheckedElement: true } selected && parameter?.IsFlattened == true
                            && ParamsCollection.IsHandedWhole(argument.Type) ? selected.Collection : null,
                    };
                }
            }
        }
    }

    private static Method? AbstractSlot(InvocationExpression call)
    {
        var declaration = call.Method?.SourceDeclaration ?? call.Method;
        if(declaration is not { DeclaringType: AbstractType, Modifiers.IsStatic: false }
            || Operands.ReceiverOf(call) is not { } receiver)
        {
            return null;
        }

        return ThroughAbstract(receiver.Type) ? declaration : null;
    }

    private static bool ThroughAbstract(IMistType type, HashSet<TypeParameter>? seen = null)
    {
        var receiver = SlotReads.Receiving(type);
        if(receiver is TypeParameter parameter)
        {
            seen ??= new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
            return seen.Add(parameter)
                && parameter.ConstraintsList.OfType<TypeConstraint>().Any(constraint => ThroughAbstract(constraint.ConstraintType, seen));
        }

        return receiver is AbstractType or ConstructedType { Definition: AbstractType };
    }

    private static IEnumerable<ValueTarget> Construction(NewExpression creation, TypeInterner interner)
    {
        foreach(var pair in Arguments(creation.Arguments, creation.ParameterTypes, creation.Constructor, creation.Node, interner, creation.Form))
        {
            yield return pair;
        }

        foreach(var entry in creation.Initializer)
        {
            if(entry.TargetType is { } target)
            {
                yield return ValueTarget.Of(entry.Value, target);
            }
            else if(entry.Add is { } add)
            {
                foreach(var pair in Arguments([entry.Value], entry.AddParameterTypes, add, entry.Node, interner, entry.AddForm))
                {
                    yield return pair;
                }
            }
        }
    }

    private static IEnumerable<ValueTarget> Deconstruction(TupleDeconstructionStatement deconstruction)
    {
        if(Elements(deconstruction.Initializer.Type) is not { } elements || elements.Count != deconstruction.Targets.Count)
        {
            yield break;
        }

        var literal = deconstruction.Initializer as TupleLiteralExpression;
        for(var i = 0; i < elements.Count; i++)
        {
            if(deconstruction.ElementConversions[i] is null)
            {
                var target = deconstruction.Targets[i];
                var value = literal?.Elements[i];
                var at = target.DeclarationNode ?? deconstruction.Initializer.Node;
                yield return new ValueTarget(value, elements[i], target.Type, at, [value ?? deconstruction.Initializer]);
            }
        }
    }

    private static IReadOnlyList<IMistType>? Elements(IMistType type)
    {
        return type switch
        {
            INamedTupleType named => named.Underlying.ElementTypes,
            ITupleType tuple => tuple.ElementTypes,
            _ => null,
        };
    }
}