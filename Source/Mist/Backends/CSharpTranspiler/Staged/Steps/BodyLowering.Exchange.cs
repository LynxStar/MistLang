using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Operation LowerReplace(ReplaceExpression replace)
    {
        var type = TypeOf(replace.Slot);
        _ = Supported(type, "replacement slot");
        var incoming = Capture(replace is { IsTake: true, Value: DefaultExpression }
            ? new StorageDefault(replace.Value, type) : Entering(replace.Value, type));
        if(ExchangePlace(replace.Slot) is not { } slot)
        {
            throw new UnsupportedConstructException($"replace: location {replace.Slot.GetType().Name}");
        }

        var old = Capture(new Read(replace, slot));
        Emit(new Store(replace, slot, incoming));
        return new Copy(replace, old);
    }

    private Place? ExchangePlace(Expression expression)
    {
        return PlaceOf(expression) switch
        {
            MemberPlace { Property: not null } member => new MemberPlace(expression, member.Holder, member.Member, member.Type) { Storage = true },
            StaticPlace { Property: not null } => null,
            var place => place,
        };
    }

    private void LowerSwap(SwapExpression swap)
    {
        _ = Supported(TypeOf(swap.Left), "swap slot");
        _ = Supported(TypeOf(swap.Right), "swap slot");
        if(ExchangePlace(swap.Left) is not { } named || Snapshot(named) is not Place first
            || ExchangePlace(swap.Right) is not { } other || Snapshot(other) is not Place second)
        {
            throw new UnsupportedConstructException($"swap: locations {swap.Left.GetType().Name} and {swap.Right.GetType().Name}");
        }

        var left = Capture(new Read(swap.Left, first));
        var right = Capture(new Read(swap.Right, second));
        Emit(new Store(swap, first, right));
        Emit(new Store(swap, second, left));

        var changes = new List<Store>();
        foreach(var side in duties.SwappedAt(swap))
        {
            if(!flags.TryGetValue(side.Owner, out var target))
            {
                continue;
            }

            var held = side.Holding switch
            {
                OwnershipState.Owned => Answer(swap, true),
                OwnershipState.Unowned => Answer(swap, false),
                _ when side.Source is not null && flags.TryGetValue(side.Source, out var source) => Snapshot(new LocalValue(swap, source)),
                _ => throw new UnsupportedConstructException("swap: source ownership unavailable"),
            };
            changes.Add(new Store(swap, new LocalPlace(swap, target), held));
        }

        changes.ForEach(Emit);
    }
}