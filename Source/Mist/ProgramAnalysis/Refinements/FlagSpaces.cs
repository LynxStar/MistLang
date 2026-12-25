using System.Numerics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Refinements;

internal sealed class FlagSpaces
{
    private sealed record Value(int Id);
    private sealed record Branch(int Bit, int Low, int High);
    private readonly List<Branch> branches = [new(int.MaxValue, 0, 0), new(int.MaxValue, 1, 1)];
    private readonly Dictionary<Branch, int> unique = [];
    private readonly Dictionary<(bool And, int Left, int Right), int> combined = [];
    private readonly Dictionary<int, int> negated = [];
    private readonly BigInteger mask;
    private readonly IMistType type;

    private FlagSpaces(IMistType type, EnumType flags)
    {
        this.type = type;
        mask = flags.Packing is not null ? flags.OwnedFlags : (BigInteger.One << BitwiseOperators.Width(flags.UnderlyingType!)) - 1;
    }

    public static ValueAlgebra<object>? Of(IMistType type)
    {
        return FlagPatterns.Type(type) is { } flags ? new FlagSpaces(type, flags).Algebra() : null;
    }

    private ValueAlgebra<object> Algebra()
    {
        return new ValueAlgebra<Value>(new(1), new(0),
            (a, b) => new(Combine(true, a.Id, b.Id)), (a, b) => new(Combine(false, a.Id, b.Id)),
            a => new(Not(a.Id)), (a, b) => Combine(true, a.Id, Not(b.Id)) == 0,
            (pattern, _) => Read(pattern)).Erased();
    }

    private Value? Read(Pattern pattern)
    {
        if(pattern is TypeTestPattern { Refinement: null } test && TypeIdentity.Same(PackedStorage.Unwrap(test.NarrowedType), PackedStorage.Unwrap(type)))
        {
            return new(1);
        }

        if(pattern is not ComparisonPattern { Kind: ComparisonKind.Equal, Bound: MemberAccessExpression { Member: EnumMemberResult member } } comparison
            || !TypeIdentity.Same(PackedStorage.Unwrap(comparison.Bound.Type), PackedStorage.Unwrap(type))
            || FlagSet.Bits(member.Member) is not { } bits)
        {
            return null;
        }

        if((bits & ~mask) != 0)
        {
            return new(0);
        }

        var exact = comparison.IsExactEquality || bits.IsZero;
        var root = 1;
        for(var bit = (int)mask.GetBitLength() - 1; bit >= 0; bit--)
        {
            var flag = BigInteger.One << bit;
            if((mask & flag) != 0 && (exact || (bits & flag) != 0))
            {
                root = (bits & flag) != 0 ? Node(bit, 0, root) : Node(bit, root, 0);
            }
        }

        return new(root);
    }

    private int Node(int bit, int low, int high)
    {
        if(low == high)
        {
            return low;
        }

        var branch = new Branch(bit, low, high);
        if(!unique.TryGetValue(branch, out var id))
        {
            id = branches.Count;
            branches.Add(branch);
            unique.Add(branch, id);
        }

        return id;
    }

    private int Not(int value)
    {
        if(value < 2)
        {
            return 1 - value;
        }

        if(!negated.TryGetValue(value, out var result))
        {
            var node = branches[value];
            result = Node(node.Bit, Not(node.Low), Not(node.High));
            negated[value] = result;
        }

        return result;
    }

    private int Combine(bool and, int left, int right)
    {
        if(left > right)
        {
            (left, right) = (right, left);
        }

        if(left == right || (and && left == 0) || (!and && left == 1))
        {
            return left;
        }

        if(and && left == 1)
        {
            return right;
        }

        if(!and && left == 0)
        {
            return right;
        }

        var key = (and, left, right);
        if(!combined.TryGetValue(key, out var result))
        {
            var a = branches[left];
            var b = branches[right];
            var bit = Math.Min(a.Bit, b.Bit);
            result = Node(bit, Combine(and, a.Bit == bit ? a.Low : left, b.Bit == bit ? b.Low : right),
                Combine(and, a.Bit == bit ? a.High : left, b.Bit == bit ? b.High : right));
            combined[key] = result;
        }

        return result;
    }
}