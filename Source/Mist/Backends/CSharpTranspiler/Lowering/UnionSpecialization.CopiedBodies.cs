using Mist.Backends.CSharpTranspiler.Emitter;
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
    /// from the object, and picks an overload, an operator or a conversion by the object's own class. A body may therefore move such
    /// a value, test its type or read a class's stored member through it, and an operation not known to mean the same keeps the
    /// base generic. The parameter is <c>object</c> as a C# type argument, so what the copy creates or names over it, or runs
    /// closed with it, has another type at run time than the generic gives it.
    /// A plan that <paramref name="widens"/> relies on the emitter to write what is read from a copy in its declared type, so it keeps the base
    /// generic where no such type can be written. A copy that stands without relying on that is not refused for it: the program runs only with the copy.
    /// </summary>
    private sealed partial class CopiedBodies(ProgramModelClass model, UnionSpecialization plan, UnionSpecialization generic, bool opens = false, bool widens = false, IReadOnlySet<Method>? superseded = null, bool callsBounds = false)
    {
        private readonly Dictionary<MemberType, List<ConstructedType>> copied = Added(plan, generic, opens);

        private List<IMistType>? answered;

        public bool KeepMeaning()
        {
            return (opens ? KeepsOpened() : ClosesApart()) && !NamesCopy()
                && copied.All(entry => entry.Value.All(closing => Within(TypeSubstitution.ForReceiver(closing), () => AndNested(entry.Key)
                    .All(type => KeepsDeclaredTypes(type) && (!TypeParameterOccurrences.BearsUnknown(closing) || KeepsMeaning(type))))))
                && plan.methods.Keys.Where(IsCopied).All(KeepsMeaning)
                && StaticDefaults.Bodies(model).All(root => !BodyWalker.DescendantsAndSelf(root.Root).Any(NamesCopy) && KeepsMeaning(root));
        }

        private bool IsCopied(Method method)
        {
            return plan.methods.ContainsKey(method) && !generic.methods.ContainsKey(method);
        }

        private static bool KeepsMeaning(Method method)
        {
            var beside = method.DeclaringBlock?.MethodsList ?? method.DeclaringType?.MethodsList ?? [];
            return ContextBinding.TypesOf(method).Count == 0 && !method.ParametersList.Exists(parameter => parameter.IsFlattened)
                && !beside.Exists(other => !ReferenceEquals(other, method) && other.Name == method.Name
                    && other.TypeParametersList.Count == method.TypeParametersList.Count && other.ParametersList.Count == method.ParametersList.Count);
        }

        private static IEnumerable<MemberType> AndNested(MemberType type)
        {
            return type.NestedTypes.OfType<MemberType>().SelectMany(AndNested).Prepend(type);
        }

        private bool KeepsMeaning(MemberType type)
        {
            return !Signatures(type).Any(IsAbstractView) && !Stored(type).Any(each => Definition(each) is StructType && IsRespelled(each))
                && !Overloads(type).Concat((type as ConcreteType)?.ConstructorsList ?? []).Any(overload => overload.ParametersList.Any(IsPacked) || ContextBinding.TypesOf(overload as Method).Any(IsErased));
        }

        private bool KeepsMeaning(SourceRoot root)
        {
            var isCopied = IsCopied(root.Owner) || (root.Member is Method member && IsCopied(member));
            return Closings(root).Where(copy => !copy.BearsUnknown || !IsSuperseded(root.Member as Method))
                .All(copy => Within(copy.Closing, () => isCopied ? KeepsMeaningInside(root, copy.BearsUnknown) : KeepsMeaningOutside(root)));
        }

        private IEnumerable<(TypeSubstitution Closing, bool BearsUnknown)> Closings(SourceRoot root)
        {
            var owners = (Copy(root.Owner, plan.types) ?? Copy(root.Owner, copied)) is { } owner
                ? (copied.GetValueOrDefault(owner) ?? plan.types[owner]).Select(closing => (Closing: TypeSubstitution.ForReceiver(closing), BearsUnknown: TypeParameterOccurrences.BearsUnknown(closing)))
                : [(TypeSubstitution.Empty, false)];
            return root.Member is Method member && plan.methods.TryGetValue(member, out var copies)
                ? owners.SelectMany(each => copies.Select(arguments => (each.Closing.Extend(TypeSubstitution.ForParameters(plan.blocks.ParametersOf(member), arguments)),
                    each.BearsUnknown || arguments.Any(TypeParameterOccurrences.BearsUnknown))))
                : owners;
        }

        private bool KeepsMeaningOutside(SourceRoot root)
        {
            var releases = root.Member is Constructor { ChainedConstructor: { } chained } chaining && IsCopied(chained.DeclaringType) && TakesOther(chained, chaining.ChainArgumentsList);
            var views = new BoundViews(IsCopied, [root.Root]);
            return !releases && BodyWalker.DescendantsAndSelf(root.Root).All(node => !Exposes(node) && !Delivers(node) && !(widens && (views.OpensUnion(node) || RedeclaresFor(node, views))) && !Rebinds(node, value => IsReadFromCopy(value) && !(widens && IsCalledAlike(node, value))));
        }

        /// <summary>
        /// Whether the node applies an operator, a conversion or an indexer to a bound view whose own class may declare another.
        /// Its operand has no type to be written in, and the runtime binder looks such a member up on the object.
        /// </summary>
        private bool RedeclaresFor(object node, BoundViews views)
        {
            Func<MemberType, bool>? declares = node switch
            {
                BinaryExpression { Operator: not null } or UnaryExpression { Operator: not null } => type => type.OperatorsList.Count > 0,
                ImplicitConversionExpression { Operator: not null } or CastExpression { Operator: not null } => type => type.CastOperatorsList.Count > 0,
                IndexExpression { Indexer: not null } => type => type.IndexersList.Count > 0,
                _ => null,
            };
            return declares is not null && BodyWalker.ChildrenOf(node).OfType<Expression>().Where(views.Holds).Select(view => Definition(Present(view.Type))).OfType<MemberType>()
                .Any(viewed => Deriving(viewed, model).Any(type => !ReferenceEquals(type, viewed) && declares(type)));
        }

        private bool IsCalledAlike(object node, Expression value)
        {
            return node switch
            {
                InvocationExpression { Arguments.Count: 0, Method: { } method } call => ReferenceEquals(call.Receiver, value) && value is MemberAccessExpression { IsConditional: false } && HasOneMeaning(method),
                MemberAccessExpression { IsConditional: false, Member: not (FieldResult or PropertyResult) } callee => ReferenceEquals(callee.Receiver, value),
                _ => false,
            };
        }

        private bool HasOneMeaning(Method method)
        {
            return method is { DeclaringType: ClassType { Assembly.Kind: not MistAssemblyKind.Ambient }, ClrReceiver: null, ReceiverBlock: null, TypeParametersList.Count: 0, ParametersList.Count: 0 }
                && method.Modifiers is { Accessibility: Accessibility.Public, IsStatic: false, IsRef: false }
                && ContextBinding.TypesOf(method).Count == 0 && !AsyncPromotion.IsPromoted(method) && !RefStructs.Is(method.ReturnType)
                && (OptionalUnion.IsVoid(method.ReturnType) || IsExact(method.ReturnType) || IsText(method.ReturnType)) && Rivals(method).All(rival => ReferenceEquals(rival, method) || !ValuePack.AcceptsCount(rival.ParametersList, 0));
        }

        private static bool IsText(IMistType type)
        {
            return BodyEmitter.Unaliased(TypeNameEmitter.Closed(type)).FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName;
        }

        private bool KeepsMeaningInside(SourceRoot root, bool bearsUnknown)
        {
            var nodes = BodyWalker.DescendantsAndSelf(root.Root).ToList();
            var callees = nodes.OfType<InvocationExpression>().Where(RunsCopy).Select(call => call.Receiver).ToHashSet<object>(ReferenceEqualityComparer.Instance);
            return nodes.Where(node => !callees.Contains(node)).All(node => KeepsTypes(node)
                && (!bearsUnknown || (!Rebinds(node, DynamicOperands.Is) && !Closes(node) && !Releases(node, root.Member) && !Receives(node) && !NamesAbstractView(node))));
        }

        /// <summary>
        /// Whether the node calls an extension that this plan copies. The call names the copy for its closing and hands it every
        /// value at its parameter's C# type, so C# binds it at compile time, as it binds the call in the generic.
        /// </summary>
        private bool RunsCopy(object node)
        {
            var called = node switch
            {
                InvocationExpression { Receiver: MethodReferenceExpression or MemberAccessExpression { IsConditional: false } } call => call.Method,
                ExtensionPropertyAccessExpression read => ExtensionPropertyCalls.Getter(read)?.Method,
                _ => null,
            };
            return called is { ReceiverBlock: not null } && plan.blocks.CopiedParameters(called.SourceDeclaration ?? called) is not null && !StructReceivers.ByLocation(called);
        }

        private static MemberType? Copy(MistType? type, Dictionary<MemberType, List<ConstructedType>> copied)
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
            return Copy(type, copied) is not null;
        }

        private static bool Within(TypeSubstitution closing, Func<bool> holds)
        {
            using var closed = TypeNameEmitter.Substituting(closing);
            return holds();
        }

        private bool Rebinds(object node, Func<Expression, bool> isDynamic)
        {
            return BodyWalker.ChildrenOf(node).OfType<Expression>().Any(value => isBound(value) && !RunsCopy(node) && !IsMoved(node, value, isBound) && !(superseded is not null && CallsOnlyOne(node, value))) || node switch
            {
                InvocationExpression call => call.Arguments.Any(isBound) && IsRebound(call.Method, call.Arguments, call.ParameterTypes, isBound, RunsCopy(call)),
                NewExpression creation => creation.Arguments.Any(isBound) && IsRebound(creation.Constructor, creation.Arguments, creation.ParameterTypes, isBound),
                ObjectInitializerAssignment { Add: { } add } entry => isBound(entry.Value) && IsRivalled(add, [entry.Value], isBound),
                _ => false,
            };

            bool isBound(Expression value)
            {
                return value is not (ThisExpression or TypeReferenceExpression or MethodReferenceExpression) && isDynamic(value) && (DynamicOperands.Spells(value.Type) || !RunsCopy(value));
            }
        }

        private bool CallsOnlyOne(object node, Expression value)
        {
            return node switch
            {
                MemberAccessExpression callee => callee is { IsConditional: false, Member: null or MethodGroupResult },
                InvocationExpression { Receiver: MemberAccessExpression callee, Method: { } method } => ReferenceEquals(value, callee)
                    && method is { DeclaringType: ClassType, DeclaringBlock: null, ClrReceiver: null, ReceiverBlock: null, TypeParametersList.Count: 0, Modifiers: { IsStatic: false, IsRef: false } }
                    && !method.ParametersList.Exists(parameter => parameter.Modifier.IsRef || parameter.IsFlattened)
                    && Rivals(method).DistinctBy(rival => rival.SourceDeclaration ?? rival).Count() == 1,
                _ => false,
            };
        }

        private static bool IsMoved(object node, Expression value, Func<Expression, bool> isBound)
        {
            return node switch
            {
                InvocationExpression call => call.Arguments.Contains(value) || (value is MemberAccessExpression callee && !isBound(callee.Receiver)),
                MemberAccessExpression { IsConditional: false, Member: FieldResult or PropertyResult } access => access.Receiver.Type is not TypeParameter && Member(access)?.Owner is ConcreteType,
                NewExpression creation => creation.Arguments.Contains(value),
                AssignmentExpression assignment => ReferenceEquals(value, assignment.Value) || assignment.Target switch
                {
                    MemberAccessExpression access => !isBound(access.Receiver),
                    IndexExpression => false,
                    _ => true,
                },
                BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr } => true,
                BinaryExpression binary => OperatorAdmissibility.IsNumeric(binary.Left.Type) && OperatorAdmissibility.IsNumeric(binary.Right.Type),
                UnaryExpression unary => OperatorAdmissibility.IsNumeric(unary.Operand.Type),
                CastExpression cast => cast is { Operator: null, AmbiguousOperators: [], Captures: [] },
                IsPatternExpression test => IsTypeTest(test.Pattern),
                SwitchExpression choice => choice.Arms.All(arm => IsTypeTest(arm.Pattern)),
                LocalDeclarationStatement declaration => !declaration.Local.IsRef,
                ReturnStatement returned => !returned.IsRef,
                ImplicitConversionExpression { Operator: null } or TupleLiteralExpression or CoalesceExpression or LambdaExpression or SwitchArm or InterpolatedStringHole or ObjectInitializerAssignment
                    or ExpressionStatement or IfStatement or WhileStatement or ForStatement => true,
                _ => false,
            };
        }

        private static bool IsTypeTest(Pattern pattern)
        {
            return BodyWalker.DescendantsAndSelf(pattern).All(each => each is CatchAllPattern or TypeTestPattern or NegatedPattern or ConjunctionPattern or DisjunctionPattern);
        }

        private bool IsRebound(Method? method, IReadOnlyList<Expression> arguments, IReadOnlyList<IMistType>? targets, Func<Expression, bool> isBound, bool runsCopy = false)
        {
            return arguments.Any(argument => OverloadPinning.LacksType(argument) || RefStructs.Is(argument.Type))
                || (method is not null && ((!runsCopy && (method.ClrReceiver is not null || method.ReceiverBlock is not null || method.TypeParametersList.Count > 0)) || method.Modifiers.IsRef
                    || method.ParametersList.Exists(parameter => parameter.Modifier.IsRef) || RefStructs.Is(method.ReturnType)
                    || (EmittedType.IsForeign(method.DeclaringType) && arguments.Any(argument => isBound(argument) && Converts(argument.Type)))
                    || IsRivalled(method, arguments, isBound)))
                || arguments.Zip(targets ?? []).Any(passed => isBound(passed.First) && IsAbstractView(passed.Second));
        }

        private bool ReadsBound(object node)
        {
            return callsBounds && node is MemberAccessExpression { IsConditional: false, Receiver.Type: TypeParameter, Member: var member } && (member switch
            {
                MethodGroupResult group => group.Methods.All(method => method.DeclaringType is AbstractType),
                PropertyResult read => read.Property.DeclaringType is AbstractType,
                _ => false,
            });
        }

        private bool IsRivalled(Method selected, IReadOnlyList<Expression> arguments, Func<Expression, bool> isBound)
        {
            return Rivals(selected).Any(rival => !ReferenceEquals(rival, selected) && ValuePack.AcceptsCount(rival.ParametersList, arguments.Count)
                && rival.ParametersList.Zip(arguments).Index().Any(each => isBound(each.Item.Second) && !IsExact(each.Item.Second.Type) && MayTake(each.Item.First.Type, each.Item.Second.Type)
                    && !(widens && IsText(each.Item.Second.Type) && each.Index < selected.ParametersList.Count && IsText(selected.ParametersList[each.Index].Type))
                    && (each.Index >= selected.ParametersList.Count || !ConversionRelation.IsIdentity(each.Item.First.Type, selected.ParametersList[each.Index].Type))));
        }

        private IEnumerable<Method> Rivals(Method selected)
        {
            if(selected is Constructor)
            {
                return (selected.DeclaringType as ConcreteType)?.ConstructorsList ?? [];
            }

            var related = selected.DeclaringType is { } declaring ? Deriving(declaring, model).Where(type => !callsBounds || declaring is not AbstractType || type is AbstractType) : [];
            for(var type = selected.DeclaringType; type is not null; type = Definition(BaseOf(type)))
            {
                related = related.Append(type);
            }

            return related.SelectMany(type => type.MethodsList).Where(each => each.Name == selected.Name);
        }

        public static MemberType? Definition(IMistType? type)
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

        private bool MayTake(IMistType parameter, IMistType handed)
        {
            return Definition(Present(parameter)) is not { } declared || !EmittedType.IsForeign(declared) || !IsExact(declared) || Converts(handed);
        }

        private bool Converts(IMistType handed)
        {
            return !IsExact(handed) && Definition(Present(TypeNameEmitter.Closed(handed))) is { } declared
                && Deriving(declared, model).Prepend(declared).OfType<ConcreteType>().Any(type => type.CastOperatorsList.Exists(cast => cast.IsImplicit));
        }

        private bool IsSuperseded(Method? slot)
        {
            return slot is not null && superseded?.Contains(slot.SourceDeclaration ?? slot) == true;
        }

        private bool IsReadFromCopy(Expression expression)
        {
            return DynamicOperands.Is(expression)
                && BodyWalker.DescendantsAndSelf(expression).OfType<Expression>().Any(read => Member(read) is var (owner, _) && IsCopied(owner) && !IsSuperseded(Called(read)?.Callee) && DynamicOperands.Spells(read.Type));
        }

        private bool Exposes(object node)
        {
            if(node is not Expression read || Member(read) is not var (owner, result) || !IsCopied(owner))
            {
                return false;
            }

            var isTried = superseded is not null && owner is AbstractType;
            return !(isTried && (IsReadThroughKnown(read) || IsSuperseded(Called(read)?.Callee)))
                && ((!isTried && HoldsContainer(result)) || IsStructural(result) || (Called(read) is var (callee, arguments) && TakesOther(callee, arguments)));
        }

        private bool Delivers(object node)
        {
            answered ??= SupersededResults();
            return answered.Count > 0 && ValueTargets.Of(node, model.TypeInterner).Any(each => IsAbstractView(each.To)
                && Definition(Present(TypeNameEmitter.Closed(each.From))) is { } handed && answered.Exists(result => DeclaringConstruction(result, handed) is not null));
        }

        private List<IMistType> SupersededResults()
        {
            return [.. copied.SelectMany(entry => entry.Value).Where(TypeParameterOccurrences.BearsUnknown).SelectMany(closing => ((MemberType)closing.Definition).MethodsList
                .Where(IsSuperseded).SelectMany(slot => held(TypeSubstitution.ForReceiver(closing).Apply(slot.ReturnType, interner: null))))];

            static IEnumerable<IMistType> held(IMistType type)
            {
                return Present(type) is var present && present is ITupleType tuple ? tuple.ElementTypes.SelectMany(held) : present is ConstructedType ? [present] : [];
            }
        }

        private static bool IsReadThroughKnown(Expression read)
        {
            var receiver = read switch
            {
                InvocationExpression call => Operands.ReceiverOf(call),
                MemberAccessExpression access => access.Receiver,
                IndexExpression index => index.Receiver,
                _ => null,
            };
            return receiver is not null && !TypeParameterOccurrences.BearsUnknown(TypeNameEmitter.Closed(receiver.Type));
        }

        private bool TakesOther(Method callee, IReadOnlyList<Expression> arguments)
        {
            return Handed(callee).Any(HoldsContainer)
                || callee.ParametersList.Zip(arguments).Any(passed => Present(passed.First.Type) is IFunctionType function && IsStructural(function) && passed.Second is not (LambdaExpression or FunctionReferenceExpression));
        }

        private bool Closes(object node)
        {
            return Stated(node).Any(type => IsErased(type) && !(type is TypeParameter && RunsCopy(node))) || node switch
            {
                NewExpression or ArrayCreationExpression or ArrayLiteralExpression => IsRespelled(((Expression)node).Type),
                DefaultExpression { Type: not TypeParameter } absent => IsRespelled(absent.Type),
                TypeReferenceExpression reference => IsRespelled(reference.ReferencedType),
                ImplicitConversionExpression { Operator: { } op } conversion => IsConvertedByOther(op, conversion.Type, conversion.OperatorClosing),
                CastExpression { Operator: { } op } cast => IsConvertedByOther(op, cast.Type, cast.OperatorClosing),
                LocalFunctionStatement local => local.Function.ParametersList.Any(IsPacked),
                _ => false,
            };
        }

        private static IEnumerable<IMistType> Stated(object node)
        {
            return node switch
            {
                TypeLiteralExpression literal => [literal.ReferencedType],
                MemberAccessExpression access => access.TypeArguments,
                MethodReferenceExpression reference => reference.TypeArguments,
                FunctionReferenceExpression reference => [.. reference.TypeArguments, .. reference.ContextTypes, .. Extended(reference.Method.ReceiverBlock, reference.Method.BlockClosing)],
                InvocationExpression { Method: { } method } call => [.. call.ContextTypes, .. Extended(method.ReceiverBlock, method.BlockClosing)],
                ExtensionPropertyAccessExpression access => Extended(access.Block, access.BlockClosing),
                NewExpression creation => creation.ContextTypes,
                WithBlockStatement scope => [scope.KeyType],
                LocalFunctionStatement local => ContextBinding.TypesOf(local.Function),
                _ => [],
            };
        }

        private static IEnumerable<IMistType> Extended(ExtensionBlock? block, TypeSubstitution? closing)
        {
            return block?.TypeParametersList.Select(parameter => closing?.Apply(parameter, interner: null) ?? parameter) ?? [];
        }

        private bool IsConvertedByOther(CastOperator op, IMistType converted, TypeSubstitution closing)
        {
            return op.DeclaringType is { TypeParametersList.Count: > 0 } declaring && !IsCopied(declaring)
                && TypeParameterOccurrences.BearsUnknown(OperatorMethods.Owner(op, converted, closing));
        }

        private bool IsPacked(Parameter parameter)
        {
            return parameter.IsFlattened && IsRespelled(parameter.Type);
        }

        private bool IsRespelled(IMistType type)
        {
            return IsErased(type) && !IsCopied(Definition(type));
        }

        private static bool IsErased(IMistType type)
        {
            return TypeParameterReach.Carried(type).Count > 0 && TypeParameterOccurrences.BearsUnknown(TypeNameEmitter.Closed(type));
        }

        private static bool IsStructural(IMistType type)
        {
            return Present(type) is (ITupleType or IFunctionType) and var structural && TypeParameterReach.Carried(structural).Count > 0;
        }

        private bool Receives(object node)
        {
            return node switch
            {
                ForEachStatement loop => IsStructural(loop.Variable.Type),
                Expression { Type: var type } when IsErased(type) && RefStructs.Is(type) => true,
                Expression read => Member(read) is ({ } owner, _) && !IsCopied(owner) && IsStructural(read.Type),
                _ => false,
            };
        }

        private bool Releases(object node, object? member)
        {
            return ValueTargets.Of(node, model.TypeInterner).Any(each => IsStructural(each.From) && Present(each.To) is UnknownType) || node switch
            {
                InvocationExpression { Method.DeclaringType: { } owner } call => !IsCopied(owner)
                    && (call.Arguments.Any(IsContainer) || call.Method.ParametersList.Zip(call.ParameterTypes ?? []).Any(passed => passed.First.Modifier.IsRef && IsErased(passed.Second))),
                NewExpression { Constructor: { } constructor } creation => !IsCopied(constructor.DeclaringType) && creation.Arguments.Any(IsContainer),
                AssignmentExpression assignment => IsContainer(assignment.Value)
                    && (assignment.Target is IndexExpression || (Member(assignment.Target) is var (owner, _) && !IsCopied(owner))),
                ImplicitConversionExpression conversion => IsContainer(conversion.Operand) && !HoldsContainer(conversion.Type) && !IsStructural(conversion.Type),
                ReturnStatement { Value: { } value } => IsContainer(value) && member is Method method && !HoldsContainer(method.ReturnType) && method.ReturnType is UnknownType,
                _ => false,
            };
        }

        private bool IsContainer(Expression value)
        {
            return HoldsContainer(value.Type) || IsStructural(value.Type);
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

        private bool NamesAbstractView(object node)
        {
            return node switch
            {
                Expression expression => IsAbstractView(expression.Type),
                LocalDeclarationStatement declaration => IsAbstractView(declaration.Local.Type),
                _ => false,
            };
        }

        private bool IsAbstractView(IMistType type)
        {
            return Present(TypeNameEmitter.Closed(type)) switch
            {
                ITupleType tuple => tuple.ElementTypes.Any(IsAbstractView),
                IFunctionType function => function.ParameterTypes.Append(function.ReturnType).Any(IsAbstractView),
                ConstructedType { Definition: AbstractType definition } constructed => TypeParameterOccurrences.BearsUnknown(constructed) && !(superseded is not null && IsCopied(definition)),
                _ => false,
            };
        }

        public static (MemberType? Owner, IMistType Result)? Member(Expression expression)
        {
            return expression switch
            {
                FieldReferenceExpression { Field: { } field } => (field.DeclaringType, field.Type),
                PropertyReferenceExpression { Property: { } property } => (property.DeclaringType, property.Type),
                MemberAccessExpression { Member: FieldResult { Field: { } field } } => (field.DeclaringType, field.Type),
                MemberAccessExpression { Member: PropertyResult { Property: { } property } } => (property.DeclaringType, property.Type),
                IndexExpression { Indexer: { } indexer } => (indexer.DeclaringType, indexer.Type),
                _ => Called(expression) is var (callee, _) ? (callee.DeclaringType, callee.ReturnType) : null,
            };
        }

        private static (Method Callee, IReadOnlyList<Expression> Arguments)? Called(Expression expression)
        {
            return expression switch
            {
                InvocationExpression { Method: { } method } call => (method, call.Arguments),
                FunctionReferenceExpression { Method: { } method } => (method, []),
                NewExpression { Constructor: { } constructor } creation => (constructor, creation.Arguments),
                _ => null,
            };
        }

        private static IEnumerable<IMistType> Stored(MemberType type)
        {
            return type.PropertiesList.Select(property => property.Type).Concat((type as ConcreteType)?.FieldsList.Select(field => field.Type) ?? []);
        }

        private static IEnumerable<IMistType> Signatures(MemberType type)
        {
            return Stored(type)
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