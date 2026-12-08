using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed class AsyncSlotValues(IReadOnlyList<object> nodes)
{
    private readonly Dictionary<LocalVariable, Expression> initializers = Initializers(nodes);

    public bool Tracks(LocalVariable local)
    {
        return initializers.ContainsKey(local);
    }

    public IMistType Source(Expression value)
    {
        while(true)
        {
            switch(value)
            {
                case LocalReferenceExpression reference when initializers.TryGetValue(reference.Local, out var initializer):
                    value = initializer;
                    break;
                case ImplicitConversionExpression { Operator: null } convert when Erased(convert.TargetType):
                    value = convert.Operand;
                    break;
                case CastExpression { Operator: null } cast when Erased(cast.TargetType):
                    value = cast.Operand;
                    break;
                case AsExpression cast when Erased(cast.TargetType):
                    value = cast.Operand;
                    break;
                default:
                    return value.Type;
            }
        }
    }

    public static bool Erased(IMistType type)
    {
        return type is UnknownType || type.FullyQualifiedName is "System.Object" or "System.ValueType";
    }

    private static Dictionary<LocalVariable, Expression> Initializers(IReadOnlyList<object> nodes)
    {
        var initializers = nodes.OfType<LocalDeclarationStatement>()
            .Where(declaration => !declaration.Local.IsRef && declaration.Initializer is not null && Erased(declaration.Local.Type))
            .ToDictionary(declaration => declaration.Local, declaration => declaration.Initializer!);
        if(initializers.Count > 0)
        {
            var written = UnseenWrites.CapturedWrites([], nodes).OfType<LocalVariable>()
                .Concat(nodes.OfType<AssignmentExpression>().SelectMany(Deconstructions.Pairs).Select(pair => pair.Target)
                    .OfType<LocalReferenceExpression>().Select(reference => reference.Local));
            foreach(var local in written)
            {
                _ = initializers.Remove(local);
            }
        }

        return initializers;
    }
}