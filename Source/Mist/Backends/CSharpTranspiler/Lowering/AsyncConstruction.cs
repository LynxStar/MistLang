using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class AsyncConstruction
{
    public static bool Applies(Constructor? constructor)
    {
        return constructor is not null && AsyncPromotion.EmitsAsync(constructor);
    }

    public static bool IsUse(Expression expression)
    {
        return expression is NewExpression creation && Applies(creation.Constructor);
    }

    public static Constructor? Chained(Constructor constructor)
    {
        return constructor.ChainedConstructor ?? (constructor is { ChainKind: ConstructorChainKind.None, Modifiers.IsStatic: false, DeclaringType: ConcreteType { BaseType: not null } type }
            ? ImplicitChains.Of(type) as Constructor : null);
    }

    public static string Suffix(Constructor constructor)
    {
        return $"{constructor.Name.Split('<')[0]}_{constructor.DeclarationNode?.Span.Start ?? 0}";
    }

    public static string Factory(Constructor constructor)
    {
        return $"__Create_{Suffix(constructor)}";
    }
}