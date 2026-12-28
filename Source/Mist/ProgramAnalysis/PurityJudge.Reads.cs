using Mist.ProgramAnalysis.Content;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

internal static partial class PurityJudge
{
    /// <summary>
    /// Mist has no ToString override, so an ordinary Mist member of that name cannot change
    /// runtime formatting. Unseen runtime code can produce different text for the same reference.
    /// </summary>
    internal static bool FormatsByType(IMistType type)
    {
        return type switch
        {
            LiftedType lifted => FormatsByType(lifted.Type),
            UnionType union => union.Constituents.All(FormatsByType),
            INamedTupleType named => FormatsByType(named.Underlying),
            ITupleType tuple => tuple.ElementTypes.All(FormatsByType),
            TypeAlias { AliasedType: { } aliased } => FormatsByType(aliased),
            RefinedType refined => FormatsByType(refined.BaseType),
            Newtype or IFunctionType => true,
            _ when EnumClosings.Declared(type) is not null => true,
            _ => DefinitionOf(type) is ConcreteType concrete && (concrete.IsIntrinsic
                ? concrete.Modifiers.IsReadonly
                : concrete.DeclarationNode is not null && !ClrCallbacks.Implements(concrete, "System.IFormattable")),
        };
    }

    internal static Finding CaptureChanges(LocalReferenceExpression reference, ScopeDescription scope)
    {
        return new Finding(
            ProgramAnalysisDiagnostics.PureScopeReadsMutable, reference.Node, [reference],
            [
                new NameValue($"captured variable '{reference.Local.Name}'"), new NameValue(scope.Text),
                new NameValue("it can be assigned after the capture, so its value is not fixed for the lambda's life"),
            ]);
    }

    private sealed partial class Walk
    {
        private void JudgeFieldRead(Expression at, Field field, Expression? receiver)
        {
            if(receiver is not null && at.Node is SpreadSuffixPostfixSuffixNode)
            {
                return;
            }

            var origin = HolderOf(field, receiver);
            var holder = new Held(origin, origin, receiver is not null && (IsValueStorage(receiver) || SelectsCopy(receiver)));
            JudgeFieldRead(field, holder, receiver?.Type, at.Node, at, receiver);
        }

        private void JudgeFieldRead(Field field, Held holder, IMistType? holderType, SyntaxNode at, Expression about, Expression? chain)
        {
            if(!holder.InValueStorage && !IsStable(field, holderType))
            {
                JudgeStorageRead(holder.Storage, $"field '{field.Name}'", at, [about], chain);
            }
        }

        // A selection copies the value out of the storage it chooses, and that storage's own read is judged where it stands.
        private bool SelectsCopy(Expression expression)
        {
            return Operands.Unwrapped(expression) is SwitchExpression or CoalesceExpression
                && OwnedTypes.IsValueHolder(expression.Type) && !Origins.IsView(expression.Type)
                && Operands.Selected(expression).All(leaf => IsValueStorage(leaf) || origins.OfStorage(leaf) is Origin.Own);
        }

        private void JudgeBackingFieldRead(BackingFieldReferenceExpression backing)
        {
            var property = backing.Property;

            if(property.Setter is null or { IsInit: true })
            {
                return;
            }

            JudgeStorageRead(HolderOf(property, receiver: null), "'field'", backing.Node, [backing], chain: null);
        }

        private void JudgeIndexRead(IndexExpression index)
        {
            JudgeFromEnd(index);

            if(index.Indexer is { } indexer)
            {
                if(indexer.Getter is { } getter)
                {
                    _ = JudgeCall(getter, origins.Of(index.Receiver), "read 'this[]'", index.Node, [index]);
                }

                return;
            }

            if(index.Slice is { } slice)
            {
                JudgeSlice(slice, origins.Of(index.Receiver), index.Node, index);
                return;
            }

            if(CallsPureIntrinsic(index))
            {
                return;
            }

            if(IsValueStorage(index.Receiver))
            {
                if(Origins.IsView(index.Receiver.Type))
                {
                    deferredViewReads.Add(index);
                }

                return;
            }

            JudgeElementRead(index);
        }

        /// <summary>
        /// The binder records no <see cref="IndexExpression.Indexer"/> for an intrinsic one, so its declared promise is
        /// read here. A range selects no indexer, so no declaration promises anything for a slice.
        /// </summary>
        private static bool CallsPureIntrinsic(IndexExpression index)
        {
            return !Indexability.IsRange(index.Index.Type)
                && ForeignMembers.IndexerOf(index) is { Getter: { } getter } indexer
                && Promise.Declared(getter.OwnModifiers ?? indexer.Modifiers).Pure;
        }

        private void JudgeDeferredViewReads()
        {
            // Receiver diagnostics take precedence. Walk the deferred indexes inside out because the body walk visits enclosing indexes first.
            for(var i = deferredViewReads.Count - 1; i >= 0; i--)
            {
                var index = deferredViewReads[i];

                if(!HasRefusedHop(index))
                {
                    JudgeElementRead(index);
                }
            }
        }

        private bool HasRefusedHop(Expression expression)
        {
            for(var hop = (Expression?)expression; hop is not null; hop = ChainOf(hop))
            {
                if(silenced.Contains(hop))
                {
                    return true;
                }
            }

            return false;
        }

        private void JudgeElementRead(IndexExpression index)
        {
            var receiver = index.Receiver;
            JudgeStorageRead(origins.Of(receiver), $"an element of {Spell(receiver)}", index.Node, [index], receiver);
        }

        private void JudgeSlice(CountedSlice slice, Origin holder, SyntaxNode at, Expression about)
        {
            if(silenced.Contains(about))
            {
                return;
            }

            JudgeGetter(slice.Count, holder, at, [about]);

            if(slice.Indexer?.Getter is { } getter && !silenced.Contains(about))
            {
                _ = JudgeCall(getter, holder, "read 'this[]'", at, [about]);
            }

            if(slice.Method is { } method && !silenced.Contains(about))
            {
                JudgeSliceMethod(method, holder, at, about);
            }
        }

        private void JudgeSliceMethod(Method method, Origin holder, SyntaxNode at, Expression about)
        {
            _ = JudgeCall(method, holder, $"call '{method.Name}'", at, [about]);
            JudgeContexts(method.ContextBindingsList, $"'{method.Name}'", about);
        }

        private void JudgeFromEnd(IndexExpression index)
        {
            if(index.FromEnd is { Count: var count } && !silenced.Contains(index))
            {
                JudgeGetter(count, count.Modifiers.IsStatic ? Origin.External : origins.Of(index.Receiver), index.Node, [index]);
            }
        }

        private void JudgeLocalRead(LocalReferenceExpression reference)
        {
            var local = reference.Local;

            if(!origins.IsOwnBinding(local))
            {
                if(kind is not ScopeKind.Pure || origins.ReadableCapture(local))
                {
                    return;
                }

                var refused = CaptureChanges(reference, scope);
                Refuse(refused.Descriptor, refused.At, refused.About, refused.Args);
                return;
            }

            if(local.IsRef)
            {
                JudgeStorageRead(origins.OfStorage(reference), $"'{local.Name}'", reference.Node, [reference], reference);
            }
        }

        private void JudgeGetter(Property property, Origin holder, SyntaxNode at, IReadOnlyList<Expression> about)
        {
            if(property.Getter is { } getter)
            {
                _ = JudgeCall(getter, holder, $"read '{property.Name}'", at, about);
            }
        }

        private void JudgeTypeInitializer(Trigger trigger, Expression at)
        {
            if(trigger.Type is not (ConcreteType or EnumType) || silenced.Contains(at) || origins.InitializesStatics(trigger.Type))
            {
                return;
            }

            var initializer = origins.Graphs.InitializerOf(trigger.Type);

            if(initializer.NotRunBy(trigger, ScopeType())
                || !initialized.Add(initializer)
                || promiseOf(initializer) is not { Pure: false } promise)
            {
                return;
            }

            Refuse(
                ProgramAnalysisDiagnostics.PureScopeCallsImpure, at.Node, [at],
                new NameValue($"{Triggering(at)}, which runs the static initializers of '{trigger.Type.Name}',"), new NameValue(scope.Text), new EnumValue(promise.Display), new EnumValue("static initializers that are pure"));
        }

        private static string Triggering(Expression at)
        {
            return at switch
            {
                InvocationExpression { Method: { } method } => $"call '{method.Name}'",
                NewExpression allocation => $"call the constructor of '{TypeDisplay.Mist(allocation.Type)}'",
                DefaultExpression fallback => $"take the default of '{TypeDisplay.Mist(fallback.Type)}'",
                MemberAccessExpression access => $"read '{access.MemberName}'",
                FieldReferenceExpression field => $"read '{field.Field.Name}'",
                PropertyReferenceExpression property => $"read '{property.Property.Name}'",
                BinaryExpression { Operator: { } declared } => $"call operator {declared.Symbol}",
                CompoundAssignmentExpression { Operator: { } declared } => $"call operator {declared.Symbol}",
                UnaryExpression { Operator: { } declared } => $"call operator {declared.Symbol}",
                CastExpression { Operator: null } cast => $"convert to '{TypeDisplay.Mist(cast.TargetType)}'",
                CastExpression cast => $"call the conversion to '{TypeDisplay.Mist(cast.TargetType)}'",
                ImplicitConversionExpression conversion => $"call the conversion to '{TypeDisplay.Mist(conversion.TargetType)}'",
                _ => "use it",
            };
        }

        private void JudgeStorageRead(Origin origin, string what, SyntaxNode at, IReadOnlyList<Expression> about, Expression? chain)
        {
            if(origin is Origin.Own || (origin is Origin.Frozen && kind is ScopeKind.Pure))
            {
                return;
            }

            if(kind is not ScopeKind.Pure && RootArgument(chain) is { } argument)
            {
                Refuse(ProgramAnalysisDiagnostics.LocalScopeReadsArgument, at, about, new NameValue(what), new NameValue(scope.Text), new NameValue(argument.Name));
                return;
            }

            var reason = (kind, origin) switch
            {
                (ScopeKind.Pure, _) => "it is external and can change between reads; a pure scope reads only what it owns, what it holds frozen, and stable fields",
                (_, Origin.Frozen) => "it is a frozen input, which lies outside the scope's own instance",
                _ => "it lies outside the scope's own instance; a local scope reads only its own instance and stable fields",
            };

            Refuse(ProgramAnalysisDiagnostics.PureScopeReadsMutable, at, about, new NameValue(what), new NameValue(scope.Text), new NameValue(reason));
        }

        private LocalVariable? RootArgument(Expression? chain)
        {
            for(var current = chain; current is not null; current = ReceiverOf(current) ?? Operand(current))
            {
                if(current is LocalReferenceExpression { Local: { Parameter: not null } local } && origins.IsOwnBinding(local))
                {
                    return local;
                }
            }

            return null;
        }

        private static Expression? Operand(Expression expression)
        {
            return expression switch
            {
                ImplicitConversionExpression { Operator: null } conversion => conversion.Operand,
                CastExpression { Operator: null } cast => cast.Operand,
                AsExpression converted => converted.Operand,
                SpreadSourceExpression source => source.Operand,
                SpreadSourceReadExpression read => read.Source,
                _ => null,
            };
        }

        private void JudgeCopy(Method conversion, Expression operand, Expression at)
        {
            if(conversion is CastOperator { CopiesClone: true } && !silenced.Contains(at) && !Origins.IsUnchangeable(operand.Type))
            {
                JudgeStorageRead(origins.Of(operand), $"a copy of {Spell(operand)}", at.Node, [at], operand);
            }
        }

        private void JudgeHoles(InterpolatedStringExpression interpolated)
        {
            foreach(var hole in interpolated.Parts.OfType<InterpolatedStringHole>())
            {
                JudgeFormat(hole.Expression);
            }
        }

        private void JudgeFormat(Expression formatted)
        {
            if(!silenced.Contains(formatted) && !FormatsByType(formatted.Type))
            {
                Refuse(
                    ProgramAnalysisDiagnostics.PureScopeCallsImpure, formatted.Node, [formatted],
                    new NameValue($"format {Spell(formatted)} through its runtime 'ToString'"), new NameValue(scope.Text), new EnumValue("unmarked"),
                    new EnumValue("a value whose text its type fixes -- a primitive, a string, an enum or a type declared in Mist --"));
            }
        }

        private static bool IsStable(Field field, IMistType? holderType)
        {
            return field.Modifiers.IsReadonly
                || (field.DeclaringType is { } declaring && Declarations.IsReadonly(declaring))
                || holderType is AnonymousType;
        }

        private void JudgePattern(Pattern? pattern, Expression scrutinee)
        {
            JudgePattern(pattern, new Held(origins.Of(scrutinee), origins.OfStorage(scrutinee), IsValueStorage(scrutinee) || SelectsCopy(scrutinee)), scrutinee, scrutinee.Type);
        }

        private void JudgePattern(Pattern? pattern, Held scrutinee, Expression about, IMistType? level)
        {
            switch(pattern)
            {
                case PropertyPattern property:
                    var holder = property.TypeTest is { } tested ? Unbox(tested, scrutinee, about, level) : scrutinee;
                    JudgePattern(property.TypeTest?.Refinement, holder, about, property.NarrowedType);

                    foreach(var subpattern in property.Subpatterns)
                    {
                        JudgePattern(subpattern.Pattern, JudgeSubpattern(subpattern, holder, about, property.NarrowedType), about, subpattern.MemberType);
                    }

                    break;

                case ListPattern list:
                    if(list.Reads is null)
                    {
                        JudgeStorageRead(scrutinee.Origin, $"the elements of {Spell(about)}", list.Node, [about], chain: null);
                    }

                    foreach(var member in PatternCalls.Of(list))
                    {
                        if(member is Property count && (list.Reads is not null || list.Slice?.Count == count))
                        {
                            JudgeGetter(count, scrutinee.Origin, list.Node, [about]);
                        }
                        else if(member is Indexer { Getter: { } getter } && (list.Reads is not null || list.Slice?.Indexer == member) && !silenced.Contains(about))
                        {
                            _ = JudgeCall(getter, scrutinee.Origin, "read 'this[]'", list.Node, [about]);
                        }
                        else if(member is Method method && !silenced.Contains(about))
                        {
                            JudgeSliceMethod(method, scrutinee.Origin, list.Node, about);
                        }
                    }

                    JudgeElements(list, about);
                    break;

                case TuplePattern tuple:
                    var types = PackTupleElements.Positions((OwnedTypes.Unwrapped(tuple.NarrowedType) as ITupleType)?.ElementTypes);

                    for(var i = 0; i < tuple.Elements.Count; i++)
                    {
                        var element = tuple.Elements[i];
                        var origin = OwnedTypes.IsValue(element.NarrowedType) ? scrutinee.Origin : Origin.External;
                        var isPart = i < types?.Count && (OwnedTypes.IsValueHolder(types[i]) || Origins.HeldInOptional(types[i]));
                        JudgePattern(element, new Held(origin, isPart ? scrutinee.Storage : origin, scrutinee.InValueStorage && isPart), about, level: null);
                    }

                    break;

                case ConjunctionPattern conjunction:
                    foreach(var operand in conjunction.Operands)
                    {
                        JudgePattern(operand, scrutinee, about, level);
                    }

                    break;

                case DisjunctionPattern disjunction:
                    foreach(var operand in disjunction.Operands)
                    {
                        JudgePattern(operand, scrutinee, about, level);
                    }

                    break;

                case NegatedPattern negated:
                    JudgePattern(negated.Operand, scrutinee, about, level);
                    break;

                case TypeTestPattern test:
                    JudgePattern(test.Refinement, Unbox(test, scrutinee, about, level), about, test.NarrowedType);
                    break;
            }
        }

        private void JudgeElements(ListPattern list, Expression about)
        {
            foreach(var element in list.Elements)
            {
                if(element.Subpattern is { } subpattern)
                {
                    JudgePattern(subpattern, Held.Apart(OwnedTypes.IsValue(subpattern.NarrowedType) ? Origin.Own : Origin.External), about, level: null);
                }
            }
        }

        private Held Unbox(TypeTestPattern test, Held scrutinee, Expression about, IMistType? level)
        {
            var type = test.NarrowedType;

            if(level is not null && Origins.Narrows(level, type))
            {
                return Held.Apart(Origin.External);
            }

            if(level is null || OptionalUnion.IsVoid(type) || OwnedTypes.IsValue(level) || Origins.HeldInOptional(level) || !OwnedTypes.IsValue(type) || Origins.IsView(type))
            {
                return scrutinee;
            }

            if(DefinitionOf(type) is ConcreteType { IsIntrinsic: false } && !Declarations.IsReadonly(type) && !silenced.Contains(about))
            {
                JudgeStorageRead(scrutinee.Origin, $"the '{TypeDisplay.Mist(type)}' boxed in {Spell(about)}", test.Node, [about], about);
            }

            return Held.Apart(Origin.Own);
        }

        private Held JudgeSubpattern(PropertySubpattern subpattern, Held scrutinee, Expression about, IMistType holderType)
        {
            if(subpattern.IsMemberFailed)
            {
                return Held.Apart(Origin.Own);
            }

            switch(subpattern.Member)
            {
                case FieldResult { Field: var field }:
                    var holder = field.Modifiers.IsStatic ? Held.Apart(Origin.External) : scrutinee;
                    JudgeFieldRead(field, holder, holderType, subpattern.Node, about, chain: null);
                    return new Held(
                        Origins.Through(origins.Graphs, scrutinee.Origin, field, holderType), Origins.ThroughStorage(origins.Graphs, scrutinee.Storage, field, holderType),
                        OwnedTypes.IsValueHolder(subpattern.MemberType) || Origins.HeldInOptional(subpattern.MemberType));

                case PropertyResult when PatternCalls.GetterOf(subpattern) is { } property:
                    JudgeGetter(property, property.Modifiers.IsStatic ? Origin.External : scrutinee.Storage, subpattern.Node, [about]);
                    var read = OwnedTypes.IsValue(property.Type) ? Origin.Own : Origin.External;
                    return new Held(read, Origins.HoldsElements(property.Type) ? Origin.Own : read, InValueStorage: false);

                default:
                    return Held.Apart(Origin.Own);
            }
        }

        private readonly record struct Held(Origin Origin, Origin Storage, bool InValueStorage)
        {
            public static Held Apart(Origin origin)
            {
                return new Held(origin, origin, InValueStorage: false);
            }
        }
    }
}