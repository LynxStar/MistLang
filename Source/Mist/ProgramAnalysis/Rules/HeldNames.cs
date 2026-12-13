using System.Collections.Immutable;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static class HeldNames
{
    // A value keeps the name it was recorded under while that name still holds it. Once the program writes that name, the value is
    // spelled by a holder that still holds it, one the use reads before the first bound; with none, the recorded name stays.
    public static IReadOnlyDictionary<Value, string> Of(Bindings bindings, IEnumerable<Value> values, IReadOnlyList<string> read)
    {
        return Of(Named(bindings, bindings.Order), values, read);
    }

    public static IReadOnlyDictionary<Value, string> ForSlot(Bindings bindings, IReadOnlyList<Value> values, Value? required, IReadOnlyList<string> read)
    {
        var named = Named(bindings, bindings.Order.Where(holder => holder is not SlotCapture));
        var names = Of(named, values, read).ToDictionary();
        var used = values.Select(value => names.GetValueOrDefault(value) ?? value.DisplayName).ToHashSet();

        foreach(var group in values.GroupBy(value => names.GetValueOrDefault(value) ?? value.DisplayName).Where(group => group.Count() > 1).ToList())
        {
            var current = group.FirstOrDefault(value => named.Contains((value, group.Key)))
                ?? (required is not null && group.Contains(required) ? required : group.Last());
            foreach(var earlier in group.Where(value => value != current))
            {
                var holding = named.Where(entry => entry.Value == earlier && !used.Contains(entry.Name)).Select(entry => entry.Name).ToList();
                var name = holding.FirstOrDefault(read.Contains) ?? holding.FirstOrDefault() ?? $"earlier value of {group.Key}";
                while(!used.Add(name))
                {
                    name = $"earlier {name}";
                }

                names[earlier] = name;
            }
        }

        return names;
    }

    private static List<(Value? Value, string Name)> Named(Bindings bindings, IEnumerable<object> holders)
    {
        return holders.SelectMany(holder => Spellings(bindings, holder, 0).Select(name => (bindings.Get(holder), name))).ToList();
    }

    private static IReadOnlyDictionary<Value, string> Of(
        List<(Value? Value, string Name)> named, IEnumerable<Value> values, IReadOnlyList<string> read)
    {
        var names = ImmutableDictionary.CreateBuilder<Value, string>();
        foreach(var value in values.Distinct())
        {
            var written = named.Where(entry => entry.Name == value.DisplayName).ToList();
            if(written.Count == 0 || written.Any(entry => ReferenceEquals(entry.Value, value)))
            {
                continue;
            }

            var holding = named.Where(entry => ReferenceEquals(entry.Value, value)).Select(entry => entry.Name).ToList();
            if(holding.Count > 0)
            {
                names[value] = holding.FirstOrDefault(read.Contains) ?? holding[0];
            }
        }

        return names.ToImmutable();
    }

    private static IEnumerable<string> Spellings(Bindings bindings, object holder, int depth)
    {
        return holder switch
        {
            LocalVariable { IsDiscard: false } local => [local.Name],
            Field field => [field.Name],
            Property property => [property.Name],
            MemberHolder { Member: string or Field or Property or TypeParameter or AbstractSlot } member when depth < 4 => bindings.Order
                .Where(receiver => ReferenceEquals(bindings.Get(receiver), member.Receiver))
                .SelectMany(receiver => Spellings(bindings, receiver, depth + 1))
                .Select(receiver => $"{receiver}.{Member(member)}"),
            _ => [],
        };
    }

    private static string Member(MemberHolder holder)
    {
        return holder.Member switch
        {
            Field field => field.Name,
            Property property => property.Name,
            TypeParameter length when Lengths.IsSized(holder.Receiver.Type) && Equals(FactReading.LengthMember(holder.Receiver.Type), length) => "Length",
            TypeParameter parameter => parameter.Name,
            AbstractSlot slot => slot.Parameter.Name,
            var member => (string)member,
        };
    }
}