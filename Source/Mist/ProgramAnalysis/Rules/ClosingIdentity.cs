using System.Runtime.CompilerServices;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class ClosingIdentity
{
    private readonly Dictionary<IMistType, int> types = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TypeSubstitution, int> substitutions = [];
    private readonly Dictionary<Shape, int> identities = [];

    public int Of(Scope declaration, IReadOnlyList<IMistType> arguments)
    {
        return Intern(new Shape(declaration, [.. Arguments(arguments)]));
    }

    public int OfArguments(IEnumerable<IMistType> arguments)
    {
        return Intern(new Shape(typeof(IMistType[]), [.. Arguments(arguments)]));
    }

    public int Of(IMistType type)
    {
        if(!types.TryGetValue(type, out var identity))
        {
            identity = Intern(ShapeOf(type));
            types.Add(type, identity);
        }

        return identity;
    }

    public int Of(TypeSubstitution substitution)
    {
        if(!substitutions.TryGetValue(substitution, out var identity))
        {
            var bindings = substitution.Bindings;
            // A rebound pack can have a whole-pack binding outside this map.
            identity = bindings.Keys.Any(parameter => parameter.IsPack)
                ? Intern(new Shape(substitution, []))
                : Intern(new Shape(typeof(TypeSubstitution), [.. bindings
                    .Select(pair => (Parameter: Of(pair.Key), Argument: Of(pair.Value)))
                    .OrderBy(pair => pair.Parameter)
                    .Cast<object>()]));
            substitutions.Add(substitution, identity);
        }

        return identity;
    }

    public bool Same(IMistType left, IMistType right)
    {
        return Of(left) == Of(right);
    }

    private Shape ShapeOf(IMistType type)
    {
        return type switch
        {
            ConstructedType construction => new Shape(typeof(ConstructedType),
                [construction.Definition, construction.Enclosing is { } enclosing ? Of(enclosing) : null, .. Arguments(construction.TypeArguments)]),
            LiftedType { Value: TypePackValue pack } lifted => new Shape(typeof(TypePackValue),
                [Of(lifted.Type), .. Arguments(pack.Elements)]),
            LiftedType lifted => new Shape(typeof(LiftedType), [Of(lifted.Type), lifted.Value]),
            RefinementArgument refinement => new Shape(typeof(RefinementArgument), [Of(refinement.Domain), Of(refinement.Refinement)]),
            UnknownValueType unknown => new Shape(typeof(UnknownValueType), [Of(unknown.Domain)]),
            UnionType union => new Shape(typeof(UnionType), [.. union.Constituents.Select(Of).Order().Cast<object>()]),
            ITupleType tuple => new Shape(typeof(TupleType), [.. Arguments(tuple.ElementTypes)]),
            FunctionType function => new Shape(typeof(FunctionType),
                [function.IsPure, Of(function.ReturnType), .. Arguments(function.ParameterTypes)]),
            AnonymousType anonymous => new Shape(typeof(AnonymousType),
                [.. anonymous.Fields.SelectMany(field => new object[] { field.Name, Of(field.Type) })]),
            RefinedType refined => new Shape(typeof(RefinedType),
                [refined.Declaration, Of(refined.BaseType), .. Arguments(TypeSubstitution.NamedDependents(refined.Predicate).Distinct()
                    .Select(parameter => refined.Closing.GetValueOrDefault(parameter) ?? parameter))]),
            _ => new Shape(type, []),
        };
    }

    private IEnumerable<object> Arguments(IEnumerable<IMistType> arguments)
    {
        return arguments.Select(argument => (object)Of(argument));
    }

    private int Intern(Shape shape)
    {
        if(!identities.TryGetValue(shape, out var identity))
        {
            identity = identities.Count;
            identities.Add(shape, identity);
        }

        return identity;
    }

    private readonly struct Shape(object head, object?[] parts) : IEquatable<Shape>
    {
        private readonly object head = head;
        private readonly object?[] parts = parts;

        public bool Equals(Shape other)
        {
            return ReferenceEquals(head, other.head) && parts.AsSpan().SequenceEqual(other.parts);
        }

        public override bool Equals(object? obj)
        {
            return obj is Shape other && Equals(other);
        }

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(RuntimeHelpers.GetHashCode(head));
            foreach(var part in parts)
            {
                hash.Add(part);
            }

            return hash.ToHashCode();
        }
    }
}