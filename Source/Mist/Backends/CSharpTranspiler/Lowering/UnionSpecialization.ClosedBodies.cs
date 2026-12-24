using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    private sealed partial class CopiedBodies
    {
        /// <summary>
        /// Whether a declaration means the same where a copy spells its parameter as a type C# knows: an enum, an array or a class
        /// that converts. The generic hides the conversions, the overloads and the constant tests C# finds on such a type, so a
        /// value of it may only go where it keeps its own type or becomes <c>unknown</c>, with nothing beside it for C# to choose.
        /// A copy also releases a local whose closed type owes a drop or an await, which the generic does not. Closings that differ
        /// only in what C# does not spell, as in a tuple's element names or in which of Standard and .NET declares a list, are one
        /// class in the generic and would be two copies, so every closing must have a C# spelling of its own.
        /// </summary>
        private bool KeepsDeclaredTypes(MemberType type)
        {
            return ValueTargets.Declared(type, model.TypeInterner).All(KeepsType)
                && !Overloads(type).Concat((type as ConcreteType)?.ConstructorsList ?? []).Any(overload => ContextBinding.TypesOf(overload as Method).Any(IsClosed))
                && (type is not ConcreteType concrete || (HasItsDefaults(concrete) && concrete.ConstructorsList.TrueForAll(KeepsChain)));
        }

        private bool HasItsDefaults(ConcreteType type)
        {
            return (widens ? DefaultWitnesses.ConstructionOf(type) : DefaultWitnesses.Of(type)).All(parameter => DefaultSynthesis.StorageZero(parameter) is not null);
        }

        private bool KeepsChain(Constructor constructor)
        {
            return constructor.ChainedConstructor is not { } chained || !IsRechosen(chained, constructor.ChainArgumentsList);
        }

        private bool KeepsTypes(object node)
        {
            return !ClosesHeld(node) && ValueTargets.Of(node, model.TypeInterner).All(KeepsType)
                && BodyWalker.ChildrenOf(node).OfType<Expression>().All(value => !IsClosed(value) || RunsCopy(node) || IsHeld(node, value) || ReadsBound(node))
                && node switch
                {
                    InvocationExpression call => !call.ContextTypes.Any(IsClosed) && (call.Method is not { } method || RunsCopy(call) || !IsRechosen(method, call.Arguments)),
                    NewExpression creation => !creation.ContextTypes.Any(IsClosed) && (creation.Constructor is not { } constructor || !IsRechosen(constructor, creation.Arguments)),
                    CastExpression cast => !IsClosed(cast.Type) || (cast.Operator is null && cast.Operand.Type is UnknownType),
                    ImplicitConversionExpression conversion => conversion.Operator is null || !IsClosed(conversion.Type),
                    IsPatternExpression test => !NamesClosed(test.Pattern) || (test.Scrutinee.Type is UnknownType && IsSingleTest(test.Pattern)),
                    SwitchExpression choice => HasAgreeingArms(choice) && HasSeparateTests(choice),
                    LocalFunctionStatement local => !ContextBinding.TypesOf(local.Function).Any(IsClosed),
                    WithBlockStatement scope => !IsClosed(scope.KeyType),
                    _ => true,
                };
        }

        private bool ClosesApart()
        {
            return copied.Values.All(closings => AreApart(closings.Select(Arguments)))
                && plan.methods.Where(entry => IsCopied(entry.Key)).All(entry => AreApart(entry.Value));
        }

        private static bool AreApart(IEnumerable<IEnumerable<IMistType>> closings)
        {
            using var quiet = EmissionDiagnostics.Enter(new DiagnosticBag());
            using var identity = TypeNameEmitter.Signing();
            var spelled = new HashSet<string>(StringComparer.Ordinal);

            return closings.All(arguments => arguments.All(argument => HasOwnSpelling(argument) && OwnedTypes.DisciplineOf(argument) == SubstructuralDiscipline.None)
                && spelled.Add(string.Join(", ", arguments.Select(TypeNameEmitter.EmitNominal))));
        }

        private static IEnumerable<IMistType> Arguments(ConstructedType closing)
        {
            return closing.Enclosing is { } enclosing ? Arguments(enclosing).Concat(closing.TypeArguments) : closing.TypeArguments;
        }

        private static bool HasOwnSpelling(IMistType type)
        {
            return type switch
            {
                ConstructedType constructed => Arguments(constructed).All(HasOwnSpelling),
                TupleType tuple => tuple.ElementTypes.All(HasOwnSpelling),
                FunctionType { IsPure: false, ClrDelegateType: null } function => function.ParameterTypes.Append(function.ReturnType).All(HasOwnSpelling),
                DeclaredType and not TypeAlias => !OptionalUnion.IsVoid(type),
                RefinementArgument => false,
                UnknownType or UnknownValueType or TypeParameter => true,
                _ => false,
            };
        }

        private static bool ClosesHeld(object node)
        {
            var held = node switch
            {
                Expression expression => expression.Type,
                LocalDeclarationStatement declaration => declaration.Local.Type,
                ForEachStatement loop => loop.Variable.Type,
                Pattern pattern => pattern.NarrowedType,
                _ => null,
            };
            return held is not null && TypeParameterReach.Carried(held) is { Count: > 0 } carried
                && (carried.Any(parameter => !HasOwnSpelling(TypeNameEmitter.Closed(parameter))) || OwnedTypes.DisciplineOf(TypeNameEmitter.Closed(held)) != OwnedTypes.DisciplineOf(held));
        }

        private static bool IsHeld(object node, Expression value)
        {
            return node switch
            {
                InvocationExpression or NewExpression or AssignmentExpression or TupleLiteralExpression or LambdaExpression or SwitchArm or InterpolatedStringHole or ExpressionStatement => true,
                MemberAccessExpression access => !access.IsConditional && access.Receiver.Type is not TypeParameter,
                IndexExpression index => index.Receiver.Type is not TypeParameter && index.Indexer?.DeclaringType is null or { IndexersList.Count: 1 },
                ForEachStatement loop => ReferenceEquals(value, loop.Collection) && value.Type is not TypeParameter,
                ImplicitConversionExpression conversion => KeepsType(value.Type, conversion.Type),
                CastExpression cast => cast.Type is UnknownType,
                ObjectInitializerAssignment entry => entry.Add is null,
                LocalDeclarationStatement declaration => !declaration.Local.IsRef,
                ReturnStatement returned => !returned.IsRef,
                _ => false,
            };
        }

        private static bool KeepsType(ValueTarget target)
        {
            return !IsClosed(target.From) || KeepsType(target.From, target.To);
        }

        private static bool KeepsType(IMistType from, IMistType to)
        {
            return to is UnknownType || IsSpelledAlike(from, to);
        }

        private static bool IsSpelledAlike(IMistType left, IMistType right)
        {
            return ReferenceEquals(left, right) || ConversionRelation.IsIdentity(TypeNameEmitter.Closed(left), TypeNameEmitter.Closed(right));
        }

        private bool IsRechosen(Method selected, IReadOnlyList<Expression> arguments)
        {
            var written = selected.ParametersList;
            return (arguments.Any(HoldsClosed) && (selected is { ClrReceiver: not null } or { ReceiverBlock: not null } or { TypeParametersList.Count: > 0 }
                    || written.Exists(parameter => parameter.IsFlattened || parameter.Modifier.IsRef)
                    || (EmittedType.IsForeign(selected.DeclaringType) && arguments.Zip(written).Any(passed => HoldsClosed(passed.First) && TypeParameterReach.Carried(passed.Second.Type).Count == 0))))
                || Rivals(selected).Any(rival => !ReferenceEquals(rival, selected) && ValuePack.AcceptsCount(rival.ParametersList, arguments.Count)
                    && rival.ParametersList.Zip(arguments).Index().Any(each => (HoldsClosed(each.Item.Second) || IsOffered(each.Item.First.Type))
                        && (each.Index >= written.Count || !IsSpelledAlike(each.Item.First.Type, written[each.Index].Type))));
        }

        private static bool IsOffered(IMistType type)
        {
            return TypeParameterReach.Carried(type).Count > 0 && !DynamicOperands.Spells(type);
        }

        private static bool HasAgreeingArms(SwitchExpression choice)
        {
            var results = Operands.Selected(choice).ToList();
            return !results.Exists(HoldsClosed) || results.TrueForAll(result => IsClosed(result) && IsSpelledAlike(result.Type, results[0].Type));
        }

        private static bool HasSeparateTests(SwitchExpression choice)
        {
            return !choice.Arms.Any(arm => NamesClosed(arm.Pattern))
                || (choice.Scrutinee.Type is UnknownType && choice.Arms.Where(arm => arm.Pattern is not CatchAllPattern).ToList() is [var only] && IsSingleTest(only.Pattern));
        }

        private static bool IsSingleTest(Pattern pattern)
        {
            return pattern is TypeTestPattern { Refinement: null } or NegatedPattern { Operand: TypeTestPattern { Refinement: null } };
        }

        private static bool NamesClosed(Pattern pattern)
        {
            return BodyWalker.DescendantsAndSelf(pattern).OfType<Pattern>().Any(each => TypeParameterReach.Carried(each.NarrowedType).Count > 0);
        }

        private static bool HoldsClosed(Expression expression)
        {
            return Operands.Selected(expression).Any(value => IsClosed(value) || value switch
            {
                TupleLiteralExpression tuple => tuple.Elements.Any(HoldsClosed),
                LambdaExpression lambda => Results(lambda).Any(HoldsClosed),
                _ => false,
            });
        }

        private static bool IsClosed(Expression value)
        {
            return value is not (TypeReferenceExpression or MethodReferenceExpression) && IsClosed(value.Type) && !DynamicOperands.Is(value);
        }

        private static bool IsClosed(IMistType type)
        {
            return TypeParameterReach.Carried(type).Except(TypeParameterReach.Carried(TypeNameEmitter.Closed(type))).Any() && !DynamicOperands.Spells(type);
        }
    }
}