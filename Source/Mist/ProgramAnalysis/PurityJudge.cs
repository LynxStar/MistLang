using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

internal sealed record Finding(MistDiagnostic Descriptor, SyntaxNode At, IReadOnlyList<Expression> About, SlotValue[] Args)
{
    public ImmutableArray<RelatedLocation> Related { get; init; } = [];
}

internal readonly record struct ScopeDescription(string Text)
{
    public static ScopeDescription Of(ScopeKind kind, object? member)
    {
        return member switch
        {
            Constructor constructor => new($"{Spell(kind)} constructor of '{constructor.DeclaringType?.Name ?? constructor.Name}'"),
            ConcreteType type => new($"{Spell(kind)} constructor of '{MistType.StripArity(type.Name)}'"),
            LocalFunctionStatement function => LocalFunction(kind, function.Function.Name),
            Method method => new($"{Spell(kind)} method '{method.Name}'"),
            Property property => new($"{Spell(kind)} property '{property.Name}'"),
            Indexer => new($"{Spell(kind)} indexer"),
            LambdaExpression => Lambda(kind),
            Field field => FieldInitializer(field.Name, field.DeclaringType?.Name ?? "?"),
            TypeInitializer initializer => new($"the static initializers of '{initializer.Type.Name}'"),
            _ => new($"the {Spell(kind)} scope"),
        };
    }

    public static ScopeDescription Lambda(ScopeKind kind)
    {
        return new($"the {Spell(kind)} lambda");
    }

    public static ScopeDescription LocalFunction(ScopeKind kind, string name)
    {
        return new($"{Spell(kind)} function '{name}'");
    }

    public static ScopeDescription FieldInitializer(string field, string type)
    {
        return new($"the initializer of field '{field}' of '{type}'");
    }

    public static ScopeDescription DefaultEntry(string field, string type)
    {
        return new($"the default entry for field '{field}' of '{type}'");
    }

    public static string Spell(ScopeKind kind)
    {
        return kind switch
        {
            ScopeKind.Pure => "pure",
            ScopeKind.Local => "local",
            _ => "local readonly",
        };
    }

    public override string ToString()
    {
        return Text;
    }
}

/// <summary>
/// Nested closures are separate scopes; calls use their captures as the receiver. A bare
/// lambda initializer creates the scope's value (Requirement 7.4); its body is judged at
/// conversion. Judge struct and tuple storage reads at the outermost hop, since fields belong to the
/// copy; a refusal silences its receiver chain to avoid duplicate findings.
/// Requirement 5.2 lets a local scope retain inputs only in unowned slots of its own instance:
/// other owned storage would falsely give shared objects Own provenance on the next read.
/// </summary>
internal static partial class PurityJudge
{
    public static IEnumerable<Finding> Judge(
        object root, ScopeKind kind, ScopeDescription scope, Origins origins, Func<object, Promise> promiseOf,
        Func<Method, ScopeKind, Origin, CloneImplementationRefusal?>? refusingImplementation = null)
    {
        var walk = new Walk(kind, scope, origins, promiseOf, refusingImplementation);
        walk.Run(root);
        return walk.Findings;
    }

    internal static bool IsValueStorage(Expression expression)
    {
        return expression is FieldReferenceExpression or MemberAccessExpression { Member: FieldResult }
            or BackingFieldReferenceExpression or IndexExpression { Indexer: null }
            && (OwnedTypes.IsValueHolder(expression.Type) || Origins.HeldInOptional(expression.Type));
    }

    private sealed partial class Walk(
        ScopeKind kind, ScopeDescription scope, Origins origins, Func<object, Promise> promiseOf,
        Func<Method, ScopeKind, Origin, CloneImplementationRefusal?>? refusingImplementation)
    {
        private readonly HashSet<object> written = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<object> readBack = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<object> silenced = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<TypeInitializer> initialized = new(ReferenceEqualityComparer.Instance);
        private readonly List<IndexExpression> deferredViewReads = [];

        public List<Finding> Findings { get; } = [];

        public void Run(object root)
        {
            var start = root switch
            {
                LambdaExpression lambda when origins.IsClosure => (object?)lambda.Body ?? lambda.Result,
                LambdaExpression => null,
                LocalFunctionStatement function => function.Body,
                _ => root,
            };

            if(start is null)
            {
                return;
            }

            var nodes = ScopeNodes(start).ToList();

            foreach(var assignment in nodes.OfType<AssignmentExpression>())
            {
                MarkWritten(assignment);
            }

            foreach(var compound in nodes.OfType<CompoundAssignmentExpression>())
            {
                MarkWritten(compound.Target, alsoRead: true);
            }

            foreach(var exchanged in nodes.SelectMany(Exchanges.Written))
            {
                MarkWritten(exchanged, alsoRead: true);
            }

            foreach(var node in nodes)
            {
                JudgeNode(node);
            }

            JudgeDeferredViewReads();

            foreach(var exit in ExitDropEffects(origins.Graphs, root, origins.Member, nodes))
            {
                _ = JudgeCall(exit.Drop, Origin.Own, $"drop '{exit.Name}' at scope exit", exit.At, []);
            }
        }

        private void MarkWritten(AssignmentExpression assignment)
        {
            foreach(var (target, _) in Deconstructions.Stores(assignment))
            {
                MarkWritten(target, assignment.IsCoalescing);
            }
        }

        private void MarkWritten(Expression target, bool alsoRead)
        {
            if(StorageLocations.ReturnedReference(target) is not null)
            {
                return;
            }

            _ = written.Add(target);

            if(alsoRead)
            {
                _ = readBack.Add(target);
            }

            for(var hop = ReceiverOf(target); hop is not null && IsValueStorage(hop); hop = ReceiverOf(hop))
            {
                _ = written.Add(hop);
            }
        }

        private bool IsRead(object node)
        {
            return !silenced.Contains(node) && (!written.Contains(node) || readBack.Contains(node));
        }

        private void JudgeNode(object node)
        {
            switch(node)
            {
                case AssignmentExpression assignment:
                    JudgeAssignment(assignment);
                    break;

                case CompoundAssignmentExpression compound:
                    JudgeAssignment(compound.Target, compound);

                    if(compound.Operator is { } compoundOperator)
                    {
                        _ = JudgeCall(compoundOperator, Origin.External, $"call operator {compoundOperator.Symbol}", compound.Node, [compound]);
                    }
                    else if(compound.OperatorKind == BinaryOperatorKind.Add && DefinitionOf(compound.ResultType) is ConcreteType { IsIntrinsic: true, Name: "String" })
                    {
                        JudgeFormat(compound.Target);
                        JudgeFormat(compound.Value);
                    }

                    break;

                case SwapExpression or ReplaceExpression:
                    var rearranges = origins.Graphs.InstanceArrays.ExchangesOwnElements(node);
                    foreach(var (target, value) in Exchanges.Stores(node))
                    {
                        JudgeAssignment(target, value, rearranges);
                    }

                    break;

                case ObjectInitializerAssignment entry:
                    JudgeInitializerEntry(entry);
                    break;

                case FieldReferenceExpression field when IsRead(field):
                    JudgeFieldRead(field, field.Field, receiver: null);
                    break;

                case MemberAccessExpression { Member: FieldResult found } access when IsRead(access):
                    JudgeFieldRead(access, found.Field, access.Receiver);
                    break;

                case MemberAccessExpression { Member: PropertyResult found } access when IsRead(access):
                    JudgeGetter(found.Property, HolderOf(found.Property, access.Receiver), access.Node, [access]);
                    break;

                case PropertyReferenceExpression property when IsRead(property):
                    JudgeGetter(property.Property, HolderOf(property.Property, receiver: null), property.Node, [property]);
                    break;

                case ExtensionPropertyAccessExpression extension when IsRead(extension):
                    JudgeGetter(extension.Property, origins.Of(extension.Receiver), extension.Node, [extension]);
                    break;

                case BackingFieldReferenceExpression backing when IsRead(backing):
                    JudgeBackingFieldRead(backing);
                    break;

                case IndexExpression index when IsRead(index):
                    JudgeIndexRead(index);
                    break;

                case LocalReferenceExpression local when IsRead(local):
                    JudgeLocalRead(local);
                    break;

                case CloneExpression clone:
                    JudgeClone(clone);
                    break;

                case InvocationExpression invocation:
                    JudgeInvocation(invocation);
                    break;

                case NewExpression allocation:
                    JudgeAllocation(allocation);
                    break;

                case DefaultExpression fallback:
                    JudgeDefault(fallback);
                    break;

                case BinaryExpression { Operator: { } declared } binary:
                    _ = JudgeCall(declared, Origin.External, $"call operator {declared.Symbol}", binary.Node, [binary]);
                    break;

                case BinaryExpression { Operator: null, OperatorKind: BinaryOperatorKind.Add or BinaryOperatorKind.Concatenate } concatenation
                    when DefinitionOf(concatenation.Type) is ConcreteType { IsIntrinsic: true, Name: "String" }:
                    JudgeFormat(concatenation.Left);
                    JudgeFormat(concatenation.Right);
                    break;

                case BinaryExpression { Operator: null, OperatorKind: BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual } comparison
                    when comparison.Left.Type is AnonymousType || comparison.Right.Type is AnonymousType:
                    JudgeComparisons(ElementComparisons.OfAnonymous(comparison), "compare anonymous values", comparison);
                    break;

                case UnaryExpression { Operator: { } declared } unary:
                    _ = JudgeCall(declared, Origin.External, $"call operator {declared.Symbol}", unary.Node, [unary]);
                    break;

                case CastExpression { Operator: { } declared } cast:
                    _ = JudgeCall(declared, Origin.External, $"call the conversion to '{TypeDisplay.Mist(declared.TargetType)}'", cast.Node, [cast]);
                    JudgeCopy(declared, cast.Operand, cast);
                    break;

                case ImplicitConversionExpression { Operator: { } declared } conversion:
                    _ = JudgeCall(declared, Origin.External, $"call the conversion to '{TypeDisplay.Mist(declared.TargetType)}'", conversion.Node, [conversion]);
                    JudgeCopy(declared, conversion.Operand, conversion);
                    break;

                case ForEachStatement loop:
                    JudgeLoop(loop);
                    break;

                case InterpolatedStringExpression interpolated:
                    JudgeHoles(interpolated);
                    break;

                case IsPatternExpression test:
                    JudgePattern(test.Pattern, test.Scrutinee);
                    break;

                case SwitchExpression chosen:
                    foreach(var arm in chosen.Arms)
                    {
                        JudgePattern(arm.Pattern, chosen.Scrutinee);
                    }

                    break;

                case WithBlockStatement ambient:
                    Refuse(
                        ProgramAnalysisDiagnostics.PureScopeCallsImpure, ambient.Value.Node, [ambient.Value],
                        new NameValue("open a with block"), new NameValue(scope.Text), new EnumValue("an ambient binding, which reaches state outside the scope"), new EnumValue("a body without one"));
                    break;

                case AsyncBlockExpression block:
                    Refuse(
                        ProgramAnalysisDiagnostics.PureScopeCallsImpure, block.Node, [block],
                        new NameValue("run an async block"), new NameValue(scope.Text), new EnumValue("a task that runs outside the scope"), new EnumValue("a synchronous body"));
                    break;
            }

            if(node is Expression triggering)
            {
                foreach(var trigger in TypeInitializer.TriggeredBy(node))
                {
                    JudgeTypeInitializer(trigger, triggering);
                }
            }
        }

        private void JudgeAssignment(AssignmentExpression assignment)
        {
            foreach(var (target, value) in Deconstructions.Stores(assignment))
            {
                JudgeAssignment(target, value);
            }
        }

        private void JudgeAssignment(Expression target, Expression value, bool rearranges = false)
        {
            if(StorageLocations.ReturnedReference(target) is { } returned)
            {
                JudgeReturnedReference(target, returned, value);
                return;
            }

            switch(target)
            {
                case LocalReferenceExpression local:
                    if(JudgeLocalWrite(local) && origins.ReferentsOf(local.Local).ToList() is [_, ..] referents)
                    {
                        JudgeStore(value, new Slot(origins.Of(local), referents.Any(origins.IsOwnedSlot), OfThis: false));
                    }

                    break;

                case FieldReferenceExpression field:
                    if(JudgeWrite(HolderOf(field.Field, receiver: null), $"field '{field.Field.Name}'", target))
                    {
                        JudgeStore(value, SlotOf(field.Field, receiver: null));
                    }

                    break;

                case MemberAccessExpression { Member: FieldResult found } access:
                    if(JudgeWrite(HolderOf(found.Field, access.Receiver), $"field '{found.Field.Name}'", target))
                    {
                        JudgeStore(value, SlotOf(found.Field, access.Receiver));
                    }

                    break;

                case BackingFieldReferenceExpression backing:
                    if(JudgeWrite(HolderOf(backing.Property, receiver: null), "'field'", target))
                    {
                        JudgeStore(value, SlotOf(backing.Property, receiver: null));
                    }

                    break;

                case PropertyReferenceExpression property:
                    JudgeSet(property.Property.Setter, property.Property.Name, SlotOf(property.Property, receiver: null), target, value);
                    break;

                case MemberAccessExpression { Member: PropertyResult found } access:
                    JudgeSet(found.Property.Setter, found.Property.Name, SlotOf(found.Property, access.Receiver), target, value);
                    break;

                case ExtensionPropertyAccessExpression extension:
                    JudgeSet(extension.Property.Setter, extension.Property.Name, SlotOf(extension.Property, extension.Receiver), target, value);
                    break;

                case IndexExpression { Indexer: null } element:
                    if(JudgeWrite(origins.Of(element.Receiver), $"an element of {Spell(element.Receiver)}", target) && !rearranges)
                    {
                        var ownArray = origins.Graphs.InstanceArrays.ControlsOwn(element.Receiver);
                        var ownedElement = ownArray && (OwnedTypes.IsOwnedValue(element.Type, origins.Graphs.Clones) || BorrowedElements.In(element.Receiver.Type));
                        JudgeStore(value, new Slot(origins.Of(element.Receiver), ownedElement, ownArray));
                    }

                    break;

                case IndexExpression { Indexer: { } indexer } indexed:
                    JudgeFromEnd(indexed);
                    JudgeSet(indexer.Setter, "this[]", new Slot(origins.Of(indexed.Receiver), Owned: false, indexed.Receiver is ThisExpression), target, value);
                    break;

                case ThisExpression:
                    _ = JudgeWrite(origins.This, "'this'", target);
                    break;

                case InvocationExpression { Signature: { Modifiers.IsRef: true } method }:
                    JudgeReturnedReference(target, method.Name, value);
                    break;
            }
        }

        private void JudgeReturnedReference(Expression target, string name, Expression value)
        {
            if(JudgeWrite(origins.OfReferent(target), $"through the reference '{name}' returns", target))
            {
                JudgeStore(value, new Slot(origins.OfReferent(target), Owned: true, OfThis: false));
            }
        }

        private Slot SlotOf(Field field, Expression? receiver)
        {
            return new Slot(HolderOf(field, receiver), IsOwningSlot(origins.Graphs.Clones, field, receiver?.Type), receiver is null or ThisExpression);
        }

        private Slot SlotOf(Property property, Expression? receiver)
        {
            return new Slot(HolderOf(property, receiver), Owned: false, receiver is null or ThisExpression);
        }

        // An 'owned' field of an ordinary type is not an Owning_Slot (ownership-v3 Requirements 1.5 and 4), but no rule
        // refuses one whose type takes a tier without being an Owned_Value, so a field either answer calls owning is one.
        private static bool IsOwningSlot(CloneDerivation clones, Field field, IMistType? holder)
        {
            return OwnedSlots.IsOwned(field, holder ?? field.DeclaringType, clones) || OwnedProvenance.IsOwned(field);
        }

        private bool JudgeLocalWrite(LocalReferenceExpression reference)
        {
            var local = reference.Local;

            if(!origins.IsOwnBinding(local))
            {
                if(kind is ScopeKind.Pure)
                {
                    Refuse(
                        ProgramAnalysisDiagnostics.PureScopeWrites, reference.Node, [reference],
                        new NameValue($"captured variable '{local.Name}'"), new NameValue(scope.Text), new NameValue("it is a variable of the enclosing scope, and a pure lambda writes nothing outside itself"));
                }
                else if(kind is ScopeKind.LocalReadonly)
                {
                    _ = JudgeWrite(Origin.Own, $"captured variable '{local.Name}'", reference);
                }

                return false;
            }

            return local.IsRef && JudgeWrite(origins.OfStorage(reference), $"'{local.Name}'", reference);
        }

        private bool JudgeWrite(Origin holder, string what, Expression at)
        {
            if(kind is ScopeKind.LocalReadonly)
            {
                Refuse(
                    ProgramAnalysisDiagnostics.PureScopeWrites, at.Node, [at],
                    new NameValue(what), new NameValue(scope.Text), new NameValue("a local readonly scope writes nothing, its own instance included"));
                return false;
            }

            if(holder is Origin.Own)
            {
                return true;
            }

            Refuse(
                ProgramAnalysisDiagnostics.PureScopeWrites, at.Node, [at],
                new NameValue(what), new NameValue(scope.Text), new NameValue($"it is {Describe(holder)}, and a {ScopeDescription.Spell(kind)} scope writes only what it owns"));
            return false;
        }

        private void JudgeSet(PropertyAccessor? setter, string name, Slot slot, Expression target, Expression value)
        {
            if(!JudgeWrite(slot.Holder, $"'{name}'", target))
            {
                return;
            }

            if(setter is not null)
            {
                _ = JudgeCall(setter, slot.Holder, $"set '{name}'", target.Node, [target]);
            }

            JudgeStore(value, slot);
        }

        private void JudgeInitializerEntry(ObjectInitializerAssignment entry)
        {
            if(entry.IsTargetFailed)
            {
                return;
            }

            if(entry.Add is { } add)
            {
                var promise = JudgeCall(add, Origin.Own, $"call '{add.Name}'", entry.Node, [entry.Value]);
                JudgeArguments(promise, new Slot(Origin.Own, Owned: false, OfThis: false), [entry.Value]);
                return;
            }

            var owned = entry.Member switch
            {
                FieldResult { Field: var field } => IsOwningSlot(origins.Graphs.Clones, field, holder: null),
                _ => false,
            };

            if(entry.Member is PropertyResult { Property.Setter: { } setter } found)
            {
                _ = JudgeCall(setter, Origin.Own, $"set '{found.Property.Name}'", entry.Node, [entry.Value]);
            }

            JudgeStore(entry.Value, new Slot(Origin.Own, owned, OfThis: false), initializing: true);
        }

        private void JudgeStore(Expression value, Slot slot, bool initializing = false)
        {
            if((kind is ScopeKind.LocalReadonly && !initializing) || Origins.IsUnchangeable(value.Type))
            {
                return;
            }

            var origin = origins.Of(value);

            if(origin is Origin.Own || (origin is Origin.External && kind is ScopeKind.Local && slot is { Owned: false, OfThis: true } && IsInput(value)))
            {
                return;
            }

            Refuse(ProgramAnalysisDiagnostics.PureScopeStoresUnowned, value.Node, [value], new NameValue(Spell(value)), new NameValue(scope.Text), new NameValue(Describe(origin)));
        }

        private bool IsInput(Expression value)
        {
            return Unwrapped(value) is LocalReferenceExpression { Local: var argument } && origins.IsInput(argument);
        }

        private Origin HolderOf(Field field, Expression? receiver)
        {
            if(field.Modifiers.IsStatic)
            {
                return origins.InitializesStatics(field.DeclaringType) ? Origin.Own : Origin.External;
            }

            return receiver is null ? origins.This : origins.OfStorage(receiver);
        }

        private Origin HolderOf(Property property, Expression? receiver)
        {
            if(property.Modifiers.IsStatic)
            {
                return Origin.External;
            }

            return receiver is null ? origins.This : origins.Of(receiver);
        }

        private void Refuse(MistDiagnostic descriptor, SyntaxNode at, IReadOnlyList<Expression> about, params SlotValue[] args)
        {
            Findings.Add(new Finding(descriptor, at, about, args));

            foreach(var expression in about)
            {
                for(var hop = (Expression?)expression; hop is not null; hop = ChainOf(hop))
                {
                    _ = silenced.Add(hop);
                }
            }
        }

        private static Expression? ChainOf(Expression expression)
        {
            return expression switch
            {
                InvocationExpression call => Operands.ReceiverOf(call),
                _ => ReceiverOf(expression) ?? Operand(expression),
            };
        }

        private static string Describe(Origin origin)
        {
            return origin is Origin.Frozen ? "a frozen input" : "external";
        }

        private static Expression? ReceiverOf(Expression expression)
        {
            return expression switch
            {
                MemberAccessExpression access => access.Receiver,
                IndexExpression index => index.Receiver,
                ExtensionPropertyAccessExpression extension => extension.Receiver,
                _ => null,
            };
        }

        private static Expression Unwrapped(Expression expression)
        {
            return expression switch
            {
                ImplicitConversionExpression { Operator: null } conversion => Unwrapped(conversion.Operand),
                CastExpression { Operator: null } cast => Unwrapped(cast.Operand),
                _ => expression,
            };
        }

        private static string Spell(Expression expression)
        {
            return Path(expression) is { } path ? $"'{path}'" : "the value";
        }

        private readonly record struct Slot(Origin Holder, bool Owned, bool OfThis);

        private static string? Path(Expression expression)
        {
            return expression switch
            {
                LocalReferenceExpression local => local.Local.Name,
                ThisExpression => "this",
                FieldReferenceExpression field => field.Field.Name,
                PropertyReferenceExpression property => property.Property.Name,
                BackingFieldReferenceExpression => "field",
                TypeReferenceExpression type => type.ReferencedType.Name,
                MemberAccessExpression access => Path(access.Receiver) is { } receiver ? $"{receiver}.{access.MemberName}" : null,
                ExtensionPropertyAccessExpression extension => Path(extension.Receiver) is { } receiver ? $"{receiver}.{extension.Property.Name}" : null,
                IndexExpression index => Path(index.Receiver) is { } receiver ? $"{receiver}[]" : null,
                ImplicitConversionExpression { Operator: null } conversion => Path(conversion.Operand),
                SpreadSourceExpression source => Path(source.Operand),
                SpreadSourceReadExpression read => Path(read.Source),
                _ => null,
            };
        }
    }
}