using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

internal sealed record MethodKey(Method Declaration, IMistType Owner, ImmutableArray<IMistType> Arguments)
{
    public ImmutableArray<int> Retained { get; init; } = [];

    public ConstructedType? Contract { get; init; }

    public bool Qualified => Declaration.ImplementedClosing is not null
        || Declaration is MemberBody { Origin: Property { ImplementedClosing: not null } } or MemberBody { SetterFor: Property { ImplementedClosing: not null } };

    public int DeclarationOrder => (Declaration is MemberBody body ? body.SetterFor ?? body.Origin : Declaration) switch
    {
        Method method => method.DeclarationNode?.Span.Start ?? int.MaxValue,
        Property property => property.DeclarationNode?.Span.Start ?? int.MaxValue,
        Indexer indexer => indexer.DeclarationNode?.Span.Start ?? int.MaxValue,
        _ => int.MaxValue,
    };

    public bool NeedsAssociatedType => Declaration.ParametersList.Select(parameter => parameter.Type).Append(Declaration.ReturnType)
        .Any(type => type is ConstructedType { Definition: TypeSlot } || TypeParameterOccurrences.In(type).Any(parameter => parameter is TypeSlot));

    private object Identity => Declaration is MemberBody body ? body.Origin : Declaration;

    public static MethodKey Plain(Method method)
    {
        return new MethodKey(method, method.DeclaringType ?? throw new UnsupportedConstructException($"local function {method.Name}"), []);
    }

    public bool Equals(MethodKey? other)
    {
        return other is not null && ReferenceEquals(Identity, other.Identity)
            && Defaultability.ClosingComparer.Equals(Owner, other.Owner)
            && Defaultability.ClosingComparer.Equals(Contract, other.Contract)
            && Retained.SequenceEqual(other.Retained)
            && Arguments.SequenceEqual(other.Arguments, Defaultability.ClosingComparer);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Identity);
        hash.Add(Owner, Defaultability.ClosingComparer);
        if(Contract is not null)
        {
            hash.Add(Contract, Defaultability.ClosingComparer);
        }

        foreach(var argument in Arguments)
        {
            hash.Add(argument, Defaultability.ClosingComparer);
        }

        foreach(var index in Retained)
        {
            hash.Add(index);
        }

        return hash.ToHashCode();
    }

    public ClosedSignature Close(MemberTable? writer = null, ValueClosings? values = null)
    {
        var closing = TypeSubstitution.ForReceiver((writer?.Owner ?? Owner) as ConstructedType)
            .Extend(TypeSubstitution.ForReceiver(Contract))
            .Extend(TypeSubstitution.ForMethod(Declaration, Arguments));
        IMistType apply(IMistType type)
        {
            var closed = closing.Apply(type, interner: null);
            return values?.Canonical(closed) ?? closed;
        }

        var receiver = ProgramFacts.ExtensionReceiver(Declaration);
        var result = Declaration is Constructor ? Owner : apply(ProgramFacts.ContractResult(Declaration));
        return new ClosedSignature(this, closing, result,
            [.. receiver is null ? Array.Empty<IMistType>() : [apply(receiver.Type)],
                .. Declaration.ParametersList.Select(parameter => apply(parameter.Type)),
                .. ProgramFacts.ValueParameters(Declaration, closing).Select(ProgramFacts.Domain)], writer);
    }
}

internal sealed record ClosedSignature(
    MethodKey Key, TypeSubstitution Closing, IMistType Result, ImmutableArray<IMistType> Parameters, MemberTable? Writer);