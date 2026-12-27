using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class ConstructionLowering
{
    [ThreadStatic]
    private static HashSet<Parameter>? projectedParameters;

    [ThreadStatic]
    private static HashSet<object>? projectedReturns;

    [ThreadStatic]
    private static HashSet<LocalVariable>? projectedLocals;

    public static bool TracksProjectedParameter(Parameter parameter)
    {
        return projectedParameters?.Contains(parameter) == true || (parameter.Modifier.IsRef && TracksStackOwner(parameter.Type));
    }

    public static bool TracksProjectedLocal(LocalVariable local)
    {
        return projectedLocals?.Contains(local) == true || (local.IsRef && TracksStackOwner(TypeNameEmitter.Closed(local.Type)));
    }

    private static void DiscoverProjections(ProgramModel.Model.ProgramModel model)
    {
        projectedParameters = new(ReferenceEqualityComparer.Instance);
        projectedReturns = new(ReferenceEqualityComparer.Instance);
        projectedLocals = new(ReferenceEqualityComparer.Instance);
        var aliases = new List<(LocalVariable Local, Expression Source)>();
        var arguments = new List<(Parameter Parameter, Expression Source)>();
        var returns = new List<(object Member, Expression Source)>();
        var types = EmittedSources.Types(model).OfType<ConcreteType>().ToList();
        var dispatch = types
            .SelectMany(type => ContextCalls.Answers(EmissionFlow.Graphs.Clones, type, model.TypeInterner))
            .Where(answer => answer.Abstract.Assembly.HasMistSource && !answer.Slot.IsSupplied)
            .Select(answer => (Slot: AsyncPromotion.Declaration(answer.Slot), Body: AsyncPromotion.Declaration(answer.Answer.Member)))
            .Distinct().ToList();
        var returnedDispatch = dispatch.Select(answer => (Slot: (object)answer.Slot, Body: (object)answer.Body))
            .Concat(types.SelectMany(type => ContextCalls.PropertyAnswers(EmissionFlow.Graphs.Clones, type, model.TypeInterner))
                .Where(answer => answer.Abstract.Assembly.HasMistSource)
                .Select(answer => (Slot: answer.Slot.Member, Body: answer.Member.Member)))
            .Where(answer => CanReturnProjection(answer.Slot) && CanReturnProjection(answer.Body))
            .Distinct().ToList();
        foreach(var source in EmittedSources.Bodies(model))
        {
            if(source.Member is { } member && Getter(member)?.ExpressionBody is { } expression
                && ReferenceEquals(source.Root, expression) && CanReturnProjection(member))
            {
                returns.Add((member, expression));
            }

            if(source.Member is Constructor { ChainedConstructor: { Body: not null } chained } constructor
                && ReferenceEquals(source.Root, constructor.Body))
            {
                collectArguments(chained, constructor.ChainArgumentsList);
            }

            collect(source.Root, source.Member);
        }

        int previous;
        do
        {
            previous = projectedReturns.Count + projectedParameters.Count + projectedLocals.Count;
            foreach(var (local, source) in aliases.Where(alias => Projects(alias.Source)))
            {
                _ = projectedLocals.Add(local);
            }

            foreach(var (parameter, source) in arguments.Where(argument => Projects(argument.Source)))
            {
                _ = projectedParameters.Add(parameter);
            }

            foreach(var (member, source) in returns.Where(result => Projects(result.Source)))
            {
                _ = projectedReturns.Add(member);
            }

            foreach(var (slot, body) in dispatch)
            {
                foreach(var (input, target) in slot.ParametersList.Zip(body.ParametersList))
                {
                    if(projectedParameters.Contains(input) && CanPassProjection(target))
                    {
                        _ = projectedParameters.Add(target);
                    }
                }
            }

            foreach(var (slot, body) in returnedDispatch.Where(answer => projectedReturns.Contains(answer.Slot) || projectedReturns.Contains(answer.Body)))
            {
                _ = projectedReturns.Add(slot);
                _ = projectedReturns.Add(body);
            }
        }
        while(previous != projectedReturns.Count + projectedParameters.Count + projectedLocals.Count);

        void collect(object node, object? member)
        {
            switch(node)
            {
                case LocalFunctionStatement function:
                    member = function.Function;
                    break;
                case LambdaExpression or AsyncBlockExpression:
                    member = null;
                    break;
                case LocalDeclarationStatement { Local: { IsRef: true } local, Initializer: { } value } when !Carries(local.Type):
                    aliases.Add((local, value));
                    break;
                case RefRebindStatement { Local: { } local, Source: var value } when !Carries(local.Type):
                    aliases.Add((local, value));
                    break;
                case ReturnStatement { IsRef: true, Value: { } value } when member is not null && CanReturnProjection(member):
                    returns.Add((member, value));
                    break;
                case InvocationExpression { Method: { } called } call when AsyncPromotion.Declaration(called) is var declaration
                    && (declaration.Body is not null
                        || declaration is { DeclaringType: AbstractType { Assembly.HasMistSource: true }, Modifiers.IsStatic: false, IsSupplied: false }):
                    collectArguments(declaration, call.Arguments);
                    break;
                case NewExpression { Constructor: { } selected } creation when AsyncPromotion.Declaration(selected) is Constructor { Body: not null } constructor:
                    collectArguments(constructor, creation.Arguments);
                    break;
            }

            foreach(var child in BodyWalker.ChildrenOf(node))
            {
                collect(child, member);
            }
        }

        void collectArguments(Method declaration, IReadOnlyList<Expression> inputs)
        {
            for(var i = 0; i < inputs.Count; i++)
            {
                var slot = ValuePack.SlotOf(declaration.ParametersList, inputs.Count, i);
                if(slot < declaration.ParametersList.Count && CanPassProjection(declaration.ParametersList[slot]))
                {
                    arguments.Add((declaration.ParametersList[slot], inputs[i]));
                }
            }
        }
    }

    private static bool CanPassProjection(Parameter parameter)
    {
        return parameter.Modifier is { IsRef: true, IsReadonly: false } && !Carries(parameter.Type);
    }

    private static bool CanReturnProjection(object member)
    {
        return member switch
        {
            Method { Modifiers.IsRef: true } method => !Carries(method.ReturnType),
            _ => GetterModifiers(member).IsRef && Getter(member) is not null && !Carries(AccessorType(member)),
        };
    }

    private static bool Projects(Expression value)
    {
        return BodyEmitter.LocationOperand(value) switch
        {
            MemberAccessExpression { IsConditional: false, Member: FieldResult { Field: { Modifiers.IsStatic: false, DeclaringType: StructType } }, Receiver: var owner }
                => Carries(owner.Type) || IsStackOwner(owner.Type) || Projects(owner),
            FieldReferenceExpression { Field: { Modifiers.IsStatic: false, DeclaringType: StructType owner } } => TracksOwner(owner),
            BackingFieldReferenceExpression backing => TracksStructProperty(backing.Property),
            LocalReferenceExpression { Local: var local } => TracksProjectedLocal(local) || (local.Parameter is { } parameter && TracksProjectedParameter(parameter)),
            InvocationExpression { Method: { } method } => projectedReturns?.Contains(AsyncPromotion.Declaration(method)) == true,
            Expression access when AsyncAccessors.Member(access) is { } member => projectedReturns?.Contains(member) == true,
            _ => false,
        };
    }
}