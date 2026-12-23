using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    /// <summary>
    /// Whether the bodies that reach a base mean the same once it is copied. In the copy a value typed by the base's parameter
    /// is <c>dynamic</c>: C# then finds no extension method on it, gives a lambda beside it no type, infers a type argument
    /// from the object, and picks an overload by the object's own class. A container the copy creates holds <c>object</c>, so
    /// it is no container of the nominal closing where code outside the copy, or an abstract, expects one.
    /// </summary>
    private sealed class CopiedBodies(ProgramModelClass model, IReadOnlyDictionary<MemberType, List<ConstructedType>> copied)
    {
        public bool KeepMeaning()
        {
            return copied.All(entry => Closings(entry.Key).All(closing => Within(closing, () => !Signatures(entry.Key).Any(IsAbstractView))))
                && SourceBodies.Of(model).All(KeepsMeaning);
        }

        private bool KeepsMeaning(SourceRoot root)
        {
            if(Copy(root.Owner) is not { } owner)
            {
                return (root.Member as Constructor)?.ChainedConstructor is not { } chained || !IsCopied(chained.DeclaringType) || !Handed(chained).Any(HoldsContainer)
                    ? BodyWalker.DescendantsAndSelf(root.Root).All(node => !Exposes(node) && !Rebinds(node, IsReadFromCopy))
                    : false;
            }

            return Closings(owner).All(closing => Within(closing, () => BodyWalker.DescendantsAndSelf(root.Root).All(node =>
                !Rebinds(node, DynamicOperands.Is) && !Releases(node, root.Member) && !NamesAbstractView(node))));
        }

        private MemberType? Copy(MistType? type)
        {
            for(var enclosing = type; enclosing is not null; enclosing = enclosing.DeclaringType)
            {
                if(enclosing is MemberType member && copied.ContainsKey(member))
                {
                    return member;
                }
            }

            return null;
        }

        private bool IsCopied(MistType? type)
        {
            return Copy(type) is not null;
        }

        private IEnumerable<ConstructedType> Closings(MemberType type)
        {
            return copied[type].Where(TypeParameterOccurrences.BearsUnknown);
        }

        private static bool Within(ConstructedType closing, Func<bool> holds)
        {
            using var closed = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closing));
            return holds();
        }

        private static bool Rebinds(object node, Func<Expression, bool> isDynamic)
        {
            return node switch
            {
                InvocationExpression call => Rebinds(call.Method, call.Arguments, call.ParameterTypes, Operands.ReceiverOf(call), isDynamic),
                NewExpression creation => Rebinds(creation.Constructor, creation.Arguments, creation.ParameterTypes, receiver: null, isDynamic),
                IndexExpression { Indexer: { } indexer } index => isDynamic(index.Index) && IsRivalled(indexer, [index.Index], isDynamic),
                BinaryExpression { Operator: { } op } binary => IsRivalled(op, [binary.Left, binary.Right], isDynamic),
                _ => false,
            };
        }

        private static bool Rebinds(
            Method? method, IReadOnlyList<Expression> arguments, IReadOnlyList<IMistType>? targets, Expression? receiver, Func<Expression, bool> isDynamic)
        {
            var isReached = receiver is not null && isDynamic(receiver);
            var isHanded = arguments.Any(isDynamic);

            return (isReached || isHanded)
                && (method?.ClrReceiver is not null
                    || arguments.Any(argument => OverloadPinning.LacksType(argument) || (isReached && argument.Type is IFunctionType))
                    || (isHanded && method is { TypeParametersList.Count: > 0 })
                    || (method is not null && IsRivalled(method, arguments, isDynamic))
                    || arguments.Zip(targets ?? []).Any(passed => isDynamic(passed.First) && IsAbstractView(passed.Second)));
        }

        private static bool IsRivalled(IOverload selected, IReadOnlyList<Expression> arguments, Func<Expression, bool> isDynamic)
        {
            return Rivals(selected).Any(rival => !ReferenceEquals(rival, selected) && ValuePack.AcceptsCount(rival.ParametersList, arguments.Count)
                && rival.ParametersList.Zip(arguments).Index().Any(each => isDynamic(each.Item.Second) && !IsExact(each.Item.Second.Type) && MayTake(each.Item.First.Type, each.Item.Second.Type)
                    && (each.Index >= selected.ParametersList.Count || !ConversionRelation.IsIdentity(each.Item.First.Type, selected.ParametersList[each.Index].Type))));
        }

        private static IEnumerable<IOverload> Rivals(IOverload selected)
        {
            for(var type = selected.DeclaringType; type is not null; type = Definition(BaseOf(type)))
            {
                IEnumerable<IOverload> declared = selected switch
                {
                    Constructor => (type as ConcreteType)?.ConstructorsList ?? [],
                    Operator op => type.OperatorsList.Where(each => each.Kind == op.Kind),
                    Method method => type.MethodsList.Where(each => each.Name == method.Name),
                    _ => type.IndexersList,
                };

                foreach(var rival in declared)
                {
                    yield return rival;
                }

                if(selected is Constructor)
                {
                    yield break;
                }
            }
        }

        private static MemberType? Definition(IMistType? type)
        {
            return type is null ? null : BodyEmitter.Unaliased(type) switch
            {
                ConstructedType constructed => constructed.Definition as MemberType,
                var other => other as MemberType,
            };
        }

        private static bool IsExact(IMistType type)
        {
            var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));
            return closed is EnumType || Definition(closed) is StructType or ClassType { IsSealed: true };
        }

        private static bool MayTake(IMistType parameter, IMistType handed)
        {
            return Definition(Present(parameter)) is not { Assembly.Kind: MistAssemblyKind.Ambient } declared || declared is AbstractType
                || ReferenceEquals(declared, Definition(Present(TypeNameEmitter.Closed(handed))));
        }

        private bool IsReadFromCopy(Expression expression)
        {
            return DynamicOperands.Is(expression)
                && BodyWalker.DescendantsAndSelf(expression).OfType<Expression>().Any(read => Member(read) is var (owner, _) && IsCopied(owner) && DynamicOperands.Spells(read.Type));
        }

        private bool Exposes(object node)
        {
            return node is Expression read && Member(read) is var (owner, signature) && IsCopied(owner) && signature.Any(HoldsContainer);
        }

        private bool Releases(object node, object? member)
        {
            return node switch
            {
                InvocationExpression { Method: { DeclaringType: { } owner } } call => !IsCopied(owner) && call.Arguments.Any(IsContainer),
                NewExpression { Constructor: { } constructor } creation => !IsCopied(constructor.DeclaringType) && creation.Arguments.Any(IsContainer),
                AssignmentExpression assignment => IsContainer(assignment.Value)
                    && (assignment.Target is IndexExpression || (Member(assignment.Target) is var (owner, _) && !IsCopied(owner))),
                ImplicitConversionExpression conversion => IsContainer(conversion.Operand) && !HoldsContainer(conversion.Type),
                ReturnStatement { Value: { } value } => IsContainer(value) && member is Method method && !HoldsContainer(method.ReturnType) && method.ReturnType is UnknownType,
                _ => false,
            };
        }

        private bool IsContainer(Expression value)
        {
            return HoldsContainer(value.Type);
        }

        private bool HoldsContainer(IMistType type)
        {
            return Present(type) switch
            {
                ITupleType tuple => tuple.ElementTypes.Any(HoldsContainer),
                IFunctionType function => function.ParameterTypes.Append(function.ReturnType).Any(HoldsContainer),
                ConstructedType constructed => TypeParameterReach.Carried(constructed).Count > 0 && !IsCopied(constructed.Definition as MistType),
                _ => false,
            };
        }

        private static bool NamesAbstractView(object node)
        {
            return node switch
            {
                Expression expression => IsAbstractView(expression.Type),
                LocalDeclarationStatement declaration => IsAbstractView(declaration.Local.Type),
                _ => false,
            };
        }

        private static bool IsAbstractView(IMistType type)
        {
            return Present(TypeNameEmitter.Closed(type)) switch
            {
                ITupleType tuple => tuple.ElementTypes.Any(IsAbstractView),
                IFunctionType function => function.ParameterTypes.Append(function.ReturnType).Any(IsAbstractView),
                ConstructedType { Definition: AbstractType } constructed => TypeParameterOccurrences.BearsUnknown(constructed),
                _ => false,
            };
        }

        private static (MemberType? Owner, IEnumerable<IMistType> Signature)? Member(Expression expression)
        {
            return expression switch
            {
                FieldReferenceExpression { Field: { } field } => (field.DeclaringType, [field.Type]),
                PropertyReferenceExpression { Property: { } property } => (property.DeclaringType, [property.Type]),
                MemberAccessExpression { Member: FieldResult { Field: { } field } } => (field.DeclaringType, [field.Type]),
                MemberAccessExpression { Member: PropertyResult { Property: { } property } } => (property.DeclaringType, [property.Type]),
                InvocationExpression { Method: { } method } => (method.DeclaringType, Handed(method).Append(method.ReturnType)),
                FunctionReferenceExpression { Method: { } method } => (method.DeclaringType, Handed(method).Append(method.ReturnType)),
                NewExpression { Constructor: { } constructor } => (constructor.DeclaringType, Handed(constructor)),
                IndexExpression { Indexer: { } indexer } => (indexer.DeclaringType, [indexer.Type]),
                _ => null,
            };
        }

        private static IEnumerable<IMistType> Signatures(MemberType type)
        {
            return type.PropertiesList.Select(property => property.Type)
                .Concat((type as ConcreteType)?.FieldsList.Select(field => field.Type) ?? [])
                .Concat(Overloads(type).Concat((type as ConcreteType)?.ConstructorsList ?? []).SelectMany(overload => overload.ParametersList).Select(parameter => parameter.Type))
                .Concat(type.IndexersList.Select(indexer => indexer.Type))
                .Concat(type.MethodsList.Select(method => method.ReturnType));
        }

        private static IEnumerable<IMistType> Handed(Method method)
        {
            return method.ParametersList.Where(parameter => parameter.Modifier.IsRef || Present(parameter.Type) is IFunctionType).Select(parameter => parameter.Type);
        }
    }
}
