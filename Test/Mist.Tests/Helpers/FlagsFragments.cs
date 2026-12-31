using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class FlagsFragments
{
    public BindingFragments Fragments { get; } = new();

    public HandBuiltModel Built => Fragments.Built;

    public EnumType Access { get; }

    public EnumType Share { get; }

    public IMistType Integer => Built.Type("Int32");

    public IMistType Text => Built.Type("String");

    public FlagsFragments()
    {
        Fragments.Register(Built.Type("Array<,>"));
        Access = Flags("Access");
        Share = Flags("Share");
        _ = Fragments.Local("read", Access);
        _ = Fragments.Local("write", Access);
        _ = Fragments.Local("shared", Share);
        _ = Fragments.Local("number", Integer);
        _ = Fragments.Local("maybe", Optional(Access));
    }

    public IReadOnlyList<string> Errors => [.. Fragments.Diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number.Value)];

    public IMistType Array(IMistType element)
    {
        return Fragments.Builder.Resolver.ConstructArray(element, null);
    }

    public IMistType Optional(IMistType type)
    {
        return Union(type, Built.Type("Void"));
    }

    public IMistType Union(params IMistType[] members)
    {
        return Built.Interner.GetOrCreateUnionType(members);
    }

    public Expression Bind(ExpressionNode expression, IMistType? target = null)
    {
        using(Fragments.Binding.PushTargetType(target))
        {
            return ExpressionBinder.BindExpression(expression, Fragments.Binding, Fragments.Builder);
        }
    }

    private EnumType Flags(string name)
    {
        var flags = HandBuiltModel.Enum(name, Integer);
        flags.IsFlags = true;
        Fragments.Register(flags);
        return flags;
    }
}