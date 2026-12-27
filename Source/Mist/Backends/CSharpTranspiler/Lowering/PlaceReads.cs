using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The fields and elements read to find a place, and whether code may store to one of them. A slot or a function value may
/// run any body of the program that could answer it, and code with no source here stores to nothing the program declares.
/// </summary>
internal static class PlaceReads
{
    public static IEnumerable<Expression> Before(Expression place)
    {
        return Operands.Unwrapped(place) switch
        {
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver }
                => TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(receiver.Type)) ? Before(receiver) : Of(receiver),
            IndexExpression index => Of(index.Receiver).Concat(Of(index.Index)),
            _ => [],
        };
    }

    public static IEnumerable<Expression> Of(Expression value)
    {
        var at = Operands.Unwrapped(value);
        var within = at switch
        {
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver } => Of(receiver),
            IndexExpression index => Of(index.Receiver).Concat(Of(index.Index)),
            _ => [],
        };
        return at is IndexExpression || FieldOf(at) is { Modifiers.IsReadonly: false } ? within.Prepend(at) : within;
    }

    public static bool MayChange(IReadOnlyList<Expression> reads, Expression value)
    {
        var fields = reads.Select(FieldOf).OfType<Field>().ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var types = reads.Select(read => read.Type).Concat(fields.OfType<Field>().Select(field => field.DeclaringType).OfType<IMistType>()).ToList();
        var formatting = new FormattingCallbacks();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<object>([value]);
        while(pending.TryPop(out var member))
        {
            if(!seen.Add(member))
            {
                continue;
            }

            foreach(var root in ReferenceEquals(member, value) ? [value] : ReadonlyInference.Roots(member))
            {
                foreach(var node in BodyWalker.DescendantsAndSelf(root))
                {
                    if(UnseenWrites.Stores(node, EmissionFlow.Graphs.Compounds).Any(store => replaces(store.Target, member)))
                    {
                        return true;
                    }

                    foreach(var run in Run(node).Concat(FormattingCallbacks.Sites(node).SelectMany(site => formatting.Reach(EmissionFlow.Graphs.Clones, site.Type)).Select(step => step.Formatter)).OfType<object>())
                    {
                        pending.Push(run);
                    }
                }

                foreach(var exit in PurityJudge.ExitDropEffects(EmissionFlow.Graphs, root, member))
                {
                    pending.Push(exit.Drop);
                }
            }
        }

        return false;

        bool replaces(Expression target, object member)
        {
            var at = Operands.Unwrapped(target);
            return at switch
            {
                FieldReferenceExpression or MemberAccessExpression { Member: FieldResult } => fields.Contains(FieldOf(at)!) && !Constructs(member, at),
                LocalReferenceExpression { Local: var local } => (local.IsRef || (local.Parameter is { } parameter && LendingConvention.PassesLocation(parameter))) && isRead(at.Type),
                IndexExpression { Indexer: null } => reads.Any(read => read is IndexExpression) && isRead(at.Type),
                ThisExpression => isRead(at.Type),
                _ => BodyEmitter.ReturnsLocation(at) && isRead(at.Type),
            };
        }

        bool isRead(IMistType stored)
        {
            var type = Requirement.Unrefined(stored);
            return types.Select(Requirement.Unrefined).Any(read => type is TypeParameter || read is TypeParameter
                || PurityJudge.DefinitionOf(read).FullyQualifiedName == PurityJudge.DefinitionOf(type).FullyQualifiedName);
        }
    }

    private static bool Constructs(object member, Expression target)
    {
        return member is Constructor { Modifiers.IsStatic: false } or ConcreteType
            && target is FieldReferenceExpression { Field.Modifiers.IsStatic: false } or MemberAccessExpression { Receiver: ThisExpression };
    }

    private static Field? FieldOf(Expression storage)
    {
        return storage switch
        {
            FieldReferenceExpression field => field.Field,
            MemberAccessExpression { Member: FieldResult found } => found.Field,
            _ => null,
        };
    }

    private static IEnumerable<object> Run(object node)
    {
        object?[] called = node switch
        {
            InvocationExpression { Method: { } method } call => [.. Answers(method), .. method.Body is null && call.Arguments.Any(PassesFunction) ? FunctionValues() : []],
            InvocationExpression => [.. FunctionValues()],
            FunctionReferenceExpression function => [.. Answers(function.Method)],
            NewExpression creation => [PurityJudge.ConstructorOf(creation)],
            IndexExpression index => [.. StructWrites.Members(index).SelectMany(Answers), .. Accessors(index.Indexer)],
            Expression expression when AsyncAccessors.Member(expression) is { } accessed => [.. Answers(accessed)],
            Expression expression when AsyncOperators.Called(expression) is { } applied => [.. Answers(applied)],
            CloneExpression clone => [PurityJudge.CloneOf(clone.Type)],
            ObjectInitializerAssignment entry => [entry.Add, .. Accessors((entry.Member as PropertyResult)?.Property)],
            ForEachStatement loop => [loop.GetEnumerator, loop.MoveNext, loop.Current?.Getter, ClrCallbacks.DisposeOf(loop)],
            PropertySubpattern part => [.. PatternCalls.GetterOf(part) is { } getter ? Answers(getter) : []],
            ListPattern list => [.. PatternCalls.Of(list).SelectMany(Answers)],
            _ => [],
        };
        return called.OfType<object>().Select(member => member is Method method ? AsyncPromotion.Declaration(method) : member);
    }

    private static bool PassesFunction(Expression argument)
    {
        return argument is not LambdaExpression && Requirement.Unrefined(argument.Type) is IFunctionType;
    }

    private static IEnumerable<object> Accessors(object? member)
    {
        return member switch
        {
            Property property => new object?[] { property.Getter, property.Setter }.OfType<object>(),
            Indexer indexer => new object?[] { indexer.Getter, indexer.Setter }.OfType<object>(),
            { } method => [method],
            null => [],
        };
    }

    private static IEnumerable<object> Answers(object member)
    {
        IEnumerable<object> answers = member switch
        {
            Method { DeclaringType: AbstractType } slot => Members().OfType<Method>().Where(method => method.Name == slot.Name && method.ParametersList.Count == slot.ParametersList.Count),
            Property { DeclaringType: AbstractType } slot => Members().OfType<Property>().Where(property => property.Name == slot.Name),
            Indexer { DeclaringType: AbstractType } => Members().OfType<Indexer>(),
            _ => [],
        };
        return answers.Prepend(member).SelectMany(Accessors);
    }

    private static IEnumerable<object> Members()
    {
        return EmissionFlow.Graphs.Bodies.Select(body => body.Member).OfType<object>().Distinct();
    }

    private static IEnumerable<object> FunctionValues()
    {
        return EmissionFlow.Graphs.Bodies.SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root)).SelectMany(node => node switch
        {
            LambdaExpression lambda => [lambda],
            FunctionReferenceExpression function => Answers(function.Method),
            _ => [],
        });
    }
}