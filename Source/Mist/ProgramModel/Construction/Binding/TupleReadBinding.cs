using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class TupleReadBinding(TypeSubstitution closing)
{
    private readonly Dictionary<TuplePositionType, IMistType> reads = [];

    public static bool Open(TypeParameter parameter)
    {
        return parameter.IsPack && parameter.PackLength is null;
    }

    public static bool NeedsClosing(SyntaxNode node)
    {
        return (node is MemberAccessSuffixPostfixSuffixNode access && SpreadProjectionName.TryGetIndex("Item", access.Name.Lexeme, out _))
            || node.Children().Any(NeedsClosing);
    }

    public IMistType Read(TuplePositionType position)
    {
        if(Element(closing, position) is not { } element)
        {
            return position;
        }

        reads[position] = element;
        return element;
    }

    private static IMistType? Element(TypeSubstitution receiver, TuplePositionType position)
    {
        var shape = (TupleType)receiver.Apply(position.Shape, interner: null);
        return shape.ElementTypes.Count > position.Index
            && !shape.ElementTypes.Take(position.Index + 1).Any(type => type is SpreadType)
            && TypeParameterOccurrences.In(shape.ElementTypes[position.Index]).Count == 0
                ? shape.ElementTypes[position.Index]
                : null;
    }

    // Closings of equal width share a C# declaration, but overloads and inferred locals depend on the static types read.
    public static void Bind(Method method, BuilderContext context)
    {
        var owner = method.TypeParametersList.Exists(Open) ? (object)method : method.DeclaringType!;
        var remaining = Closings(owner, context, []).ToList();
        var body = method.Body!;
        Statement? branches = null;
        do
        {
            var binding = remaining.Count == 0 ? null : new TupleReadBinding(remaining[0]);
            BodyBinder.BindDelegate(method, context, binding);
            if(binding is null || binding.reads.Count == 0)
            {
                return;
            }

            remaining.RemoveAt(0);
            _ = remaining.RemoveAll(other => binding.reads.All(pair => Element(other, pair.Key) is { } type && TypeIdentity.Same(type, pair.Value)));
            if(branches is null && remaining.Count == 0)
            {
                return;
            }

            var branch = new Block(body.Node) { Statements = body.Statements };
            branches = branches is null ? branch : new IfStatement(binding.Condition(body.Node, context), branch, branches);
        }
        while(remaining.Count > 0);

        body.Statements = [branches];
    }

    private static IEnumerable<TypeSubstitution> Closings(object owner, BuilderContext context, HashSet<object> path)
    {
        if(!path.Add(owner))
        {
            yield break;
        }

        var model = context.ProgramModel;
        var uses = owner is Method method
            ? model.GenericCalls.All().Where(call => ReferenceEquals(call.Method, method))
                .Select(call => TypeSubstitution.ForMethod(method, call.TypeArguments))
            : model.TypeInterner.ConstructedTypes.Where(type => ReferenceEquals(type.Definition, owner))
                .Select(TypeSubstitution.ForReceiver);
        foreach(var use in uses.ToList())
        {
            var parameters = use.Bindings.Values.SelectMany(TypeParameterOccurrences.In).Distinct().ToList();
            if(parameters.Count == 0)
            {
                yield return use;
                continue;
            }

            var parameter = parameters[0];
            if(((object?)parameter.DeclaringMethod ?? parameter.DeclaringType) is not { } enclosing)
            {
                continue;
            }

            foreach(var outer in Closings(enclosing, context, path))
            {
                yield return use.CloseArguments(outer, model.TypeInterner);
            }
        }

        _ = path.Remove(owner);
    }

    private Expression Condition(SyntaxNode node, BuilderContext context)
    {
        var type = context.Resolver.LookupWellKnown(WellKnownTypes.Type);
        var boolean = context.Resolver.LookupWellKnown(WellKnownTypes.Boolean);
        return reads.Select(pair => (Expression)new BinaryExpression(node,
            new TypeLiteralExpression(node, pair.Key, type), BinaryOperatorKind.Equal,
            new TypeLiteralExpression(node, pair.Value, type), boolean))
            .Aggregate((left, right) => new BinaryExpression(node, left, BinaryOperatorKind.LogicalAnd, right, boolean));
    }
}