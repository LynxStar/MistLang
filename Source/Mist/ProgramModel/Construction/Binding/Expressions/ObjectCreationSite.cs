using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class ObjectCreationSite(
    SyntaxNode node,
    ArgumentListNode? written,
    PropertyInitializerBlockNode? initializer,
    BindingContext ctx,
    BuilderContext context,
    IReadOnlyList<Constructor>? candidates = null,
    SlotValueBinder? values = null) : IObjectCreationSite
{
    private static readonly HashSet<string> Scalars = [.. WellKnownTypes.PrimitiveTypes
        .Except([WellKnownTypes.Decimal, WellKnownTypes.String, WellKnownTypes.Regex]).Select(type => type.FullyQualifiedName)];

    private ArgumentBinder.BoundArguments bound;
    private OverloadChoice<Constructor> choice = null!;
    private IReadOnlyList<IMistType>? parameterTypes;
    private IReadOnlyList<Expression> converted = [];
    private IReadOnlyList<ObjectInitializerAssignment> assignments = [];

    internal (ArgumentBinder.BoundArguments Bound, OverloadChoice<Constructor> Choice) Result => (bound, choice);

    public IMistType Nested(QualifiedIdentifierNode name, TypeArgumentListNode list, ObjectCreationNestedNode nested)
    {
        return context.Resolver.WithValues(values!, () => context.Resolver.ResolveNestedGeneric(name, list, nested, ctx.Scope, node));
    }

    public IMistType Generic(QualifiedIdentifierNode name, TypeArgumentListNode list)
    {
        var typeName = QualifiedNameHelper.Build(name);
        return context.Resolver.WithValues(values!, () => context.Resolver.ResolveGenericDefinition(typeName, list, ctx.Scope, node));
    }

    public IReadOnlyList<IMistType> Pack(IMistType definition, TypeArgumentListNode list)
    {
        return context.Resolver.BindPack(definition, context.Resolver.ResolveTypeArguments(list, ctx.Scope, definition, values!), node);
    }

    public IMistType Expand(ITypeAlias alias, IReadOnlyList<IMistType> arguments)
    {
        return context.Resolver.ExpandAlias((TypeAlias)alias, arguments, node, ctx.Scope);
    }

    public IConstructedType? Enclosing(IMistType definition)
    {
        return context.Resolver.EnclosingConstruction(definition, ctx.Scope);
    }

    public void Record(IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing)
    {
        context.ProgramModel.ConstructorConstraintClosures.RecordType(definition, arguments, node, (ConstructedType?)enclosing, ctx.Scope);
    }

    public IMistType Close(IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing)
    {
        return context.Resolver.Construct(definition, arguments, ctx.Scope, (ConstructedType?)enclosing);
    }

    public IMistType Single(QualifiedIdentifierNode name)
    {
        var resolved = context.Resolver.ResolveNamed(name, null, ctx.Scope, node);
        return PackPosition.AsSingleType(resolved, ctx.Scope, node, context.Diagnostics);
    }

    public bool IsError(IMistType value)
    {
        return value is ErrorType;
    }

    public IMistType MissingType()
    {
        return ErrorType.Instance;
    }

    public IMistType? Expected => ctx.TargetType;

    public bool TargetFailed => ctx.TargetTypeIsFailed;

    public bool Rejected(IMistType value)
    {
        return PriorFailure.RejectedNewtype(value);
    }

    public bool RefuseRefinement(IMistType value)
    {
        return RefinementClosings.RefuseCreation(value, node, context.Diagnostics);
    }

    public void ReportAbstract(IMistType value)
    {
        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.AbstractConstructed, node, null, DiagnosticSnapshot.Type(value));
    }

    public void ReportMissing()
    {
        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.TargetTypedNewNeedsTargetType, node, null);
    }

    public void ReportTarget(IMistType value)
    {
        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.TargetTypeNotConstructible, node, null, DiagnosticSnapshot.Type(value));
    }

    public bool Built(IFailureValue result)
    {
        return result is NewExpression;
    }

    public bool Admits(IMistType value, IFailureValue result)
    {
        return ShapeConstruction.Admits(value, ((NewExpression)result).Arguments, context.ProgramModel.TypeInterner);
    }

    public bool HasEvidence(IFailureValue result)
    {
        return ((NewExpression)result).ParameterTypes is not null;
    }

    public bool ArgumentFailed(IFailureValue result)
    {
        return ((NewExpression)result).Arguments.Any(PriorFailure.Of);
    }

    public IFailureValue Error(IFailureValue? child)
    {
        return new ErrorExpression(node, child is null ? [] : [(Expression)child]);
    }

    public void Accessible(IMistType value)
    {
        candidates = ReceiverAccess.Creatable(ExpressionBinder.ConstructorsOf(value), ctx.Scope);
    }

    public void Constrained(ITypeParameter parameter)
    {
        (bound, choice) = TypeParameterConstruction.Bind((TypeParameter)parameter, written, node, ctx, context);
    }

    public bool Supplied => candidates is not null;

    public void Candidates(IMistType value)
    {
        candidates = ExpressionBinder.ConstructorsOf(value);
    }

    public void BindArguments(IMistType value)
    {
        bound = ArgumentBinder.Bind(written, candidates!, ctx, context, value as ConstructedType);
    }

    public IMistType Unrefined(IMistType value)
    {
        return ConversionRelation.Unrefined(value);
    }

    public bool Scalar(IConcreteType value)
    {
        return Scalars.Contains(value.FullyQualifiedName);
    }

    public bool SourceRejected(IMistType definition)
    {
        return definition is Newtype { SourceRejected: true };
    }

    public bool HasCandidates => candidates!.Count != 0;

    public bool Runtime(IMistType value, IConcreteType definition)
    {
        var answer = RuntimeConstructorJudgment.Select(value, (ConcreteType)definition, bound.Arguments, bound.WrittenRef, written, node, ctx, context);
        if(answer is not { } result)
        {
            return false;
        }

        WithArguments(result.Arguments);
        choice = result.Choice;
        return true;
    }

    public void Choose(IMistType value)
    {
        var result = ArrayArguments.Choose(bound.Arguments, written, ctx, context, (tried, retypesArrays) => OverloadResolution.Select(
            candidates!, tried, value as ConstructedType, null, context.ProgramModel.TypeInterner,
            bound.WrittenRef, lambdas: new LambdaTrials(ctx, context), contextual: new ContextualExpressionTrials(ctx, context),
            constructTask: context.Resolver.ConstructTask, retypesArrays: retypesArrays, readsEnums: !ctx.Enums.IsWithheld));
        WithArguments(result.Arguments);
        choice = result.Choice;
    }

    public IConstructor? Selected => choice.Selected;

    public void RetainDeclared(IConcreteType definition)
    {
        Retain(definition, candidates!);
    }

    public IConcreteType? CloneSource(IConcreteType definition)
    {
        return ((ConcreteType)definition).CloneSource;
    }

    public int Count => bound.Arguments.Count;

    public bool Proven(IConcreteType wrapped)
    {
        return context.ProgramModel.TypeInterner.Describe(bound.Arguments[0]).To(wrapped).IsProven;
    }

    public string GenericValueTask => WellKnownTypes.ValueTaskGeneric.FullyQualifiedName;

    public void Unselected(bool wrongArity)
    {
        choice = new OverloadChoice<Constructor> { Selected = null, NoArityMatch = wrongArity };
    }

    public void RetainImplicit(IConcreteType definition, bool parameterless)
    {
        var implicitConstructor = new Constructor(definition.Name, (ConcreteType)definition, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = (ConcreteType)definition,
        };
        Retain(definition, parameterless ? [implicitConstructor] : []);
    }

    private void Retain(IConcreteType definition, IReadOnlyList<Constructor> declared)
    {
        choice.FailureExpression = OverloadFailure.Retain(
            choice, declared, bound.Arguments, $"constructor '{MistType.StripArity(definition.Name)}'", node, context.Diagnostics);
    }

    public bool Failed => choice.FailureExpression is not null;

    public void Settle()
    {
        WithArguments(ArgumentBinder.Settle(bound.Arguments, choice.Form, choice.Substitution, ctx, context));
    }

    private void WithArguments(IReadOnlyList<Expression> arguments)
    {
        bound = bound with { Arguments = arguments };
    }

    public bool HasInitializer => initializer is not null;

    public IFailureValue? Regex(IMistType value)
    {
        return LiteralBinder.AsRegexLiteral(bound.Arguments[0], value);
    }

    public void SubstituteParameters()
    {
        parameterTypes = choice.Selected?.ParametersList.ConvertAll(
            parameter => choice.Substitution.Apply(parameter.Type, context.ProgramModel.TypeInterner));
    }

    public void ConvertArguments()
    {
        converted = ImplicitConversions.AtParameters(bound.Arguments, choice.Form, context.ProgramModel.TypeInterner, (ctx.Scope, context));
    }

    public void OwnArguments(IConstructor? selected)
    {
        converted = OwnedProvenance.AtParameters(context.ProgramModel.Clones, converted, ((Constructor?)selected)?.ParametersList);
    }

    public void BindInitializer(IMistType value)
    {
        assignments = ObjectInitializerBinder.Bind(initializer, value, ctx, context);
    }

    public IFailureValue Creation(IMistType value, IConstructor? selected)
    {
        var constructor = (Constructor?)selected;
        return new NewExpression(node, value, converted, constructor, assignments, parameterTypes, choice.Form)
        {
            ContextTypes = ContextBinding.TypesOf(constructor, contextType => choice.Substitution.Apply(contextType, context.ProgramModel.TypeInterner)),
            Captures = values?.Captures ?? [],
            WrittenRef = bound.WrittenRef,
            EmptySpreads = bound.EmptySpreads,
        };
    }

    public IFailureValue Deferred(IFailureValue creation)
    {
        return new ErrorExpression(node, [(Expression)creation], choice.FailureExpression!.DeferredDiagnostic);
    }
}