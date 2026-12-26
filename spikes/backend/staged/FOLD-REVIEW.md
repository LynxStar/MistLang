# Review of the folding rule with programs

After MIST-4591 put all folding of temporaries into `TemporaryFolding.cs`, four read-only reviewers each read the rule under one lens and wrote small programs meant to make folding change what a program prints. Each program was then run three ways: the standard pipeline, the staged pipeline at `bd1cb549a` (before the rule), and the staged pipeline at `50eab2ab5` (after).

| Lens | Programs |
| --- | --- |
| A write between a read and its use | `FoldWriteAlias`, `FoldWriteShortCircuit`, `FoldWriteStruct` |
| Struct copies and receivers | `FoldStructElementIndex`, `FoldStructFieldHolder`, `FoldStructInheritedBump`, `FoldStructReceiverCopy`, `FoldStructSelfArgument` |
| Conditional, repeated and throwing evaluation | `FoldControlEagerParts`, `FoldControlLazyArguments`, `FoldControlLoopTests`, `FoldControlObservedSwitch`, `FoldControlThrowBetween` |
| Waits, releases, constructors, run-time values | `FoldOwnedAwaitedReads`, `FoldOwnedCarrierBetweenSwaps`, `FoldOwnedCopyBetweenCalls`, `FoldOwnedDelegationSwapped` |

## Results

- No reviewer found a fold that changes an answer by reading the rule.
- Of 20 programs written, 17 compile and run on the staged pipeline. All 17 print the same before and after folding.
- 16 of the 17 also print what the standard pipeline prints.
- Three are not kept here: one was not a valid program (`MIST0237`), and two are refused by the staged pipeline (`representation of unknown`).

## One defect, in the lowering and not in folding

`FoldStructSelfArgument` prints `direct: 55` on the staged pipeline, before and after folding. The standard pipeline prints `direct: 45`, which is right.

```
public int Direct()
{
    return Program.Join(this, Bump());
}
```

`this` is passed by value, so `Join` must get the struct as it was before `Bump` ran. The lowering fixes a read by copying a named local into a temporary at the moment it is read, but the copy covers parameters, declared locals and counters only. A struct's own `this` is not copied, so the argument is read after `Bump` changed it.

The reviewer predicted this from reading `Snapshot` in `BodyLowering.cs`. Until it is fixed, the expected output of this program is the standard pipeline's.
