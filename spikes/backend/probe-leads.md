# Suspected wrong-output cases (leads, none executed)

Each lead comes from reading two or more helpers that answer the same question differently. The program shapes are sketches written by a reader, not tested Mist. `second reader` is a checker who re-read the code; `confirmed` there means the code reads as described, not that a program fails.

## L00 control: conversion order in a tuple switch (already reproduced on 040dea3ea)

`UnitHoisting.RunsCode` (Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.EmptySpreads.cs:86) leaves out casts and implicit conversions with a user-defined operator. Program: a class `Runner` holding a lambda, with `Go()` and `explicit operator int` both calling it; `var x = 1; var r = new Runner(() => { x = 2; return 5; });` then `(x, r.Go()) switch { (1,5) => "read before", (2,5) => "read after", _ => "other" }` against the same switch written `(x, (int)r)`. Observed: `method call: read before`, `conversion:  read after`. Expected: both `read before`. Use it to check your harness.

## L01 d_q_effects/default-stable (weight 5)

**Claim.** IsStable treats every capture-free default(T) as safe to leave in place, while the exit checks treat default(T) as running T's field initializers.

Helpers: UnitHoisting.IsStable (also MayStore, HasOperandEffect, RunsCode, none of which list DefaultExpression) versus StatementExits.Leaves/DefaultLeaves and LocalLifetimes.MayThrow. BodyEmitter.EvaluatesNothing also leaves default out.

Shape:
```
public class Counter { public int Id = Log.Num("c", 1); }
Keep(default(Counter), box, Bump());   // box gets an inserted clone
```
Caller path to both: yes, by reading. Spills returns no step for a stable operand, so when Bump() moves into a temporary the default stays behind in the call.

If IsStable is wrong: Bump() runs before Counter's initializer, so the effects appear in the wrong order. samples/DefaultKeyword/Main.mist has field initializers that leave a trail, which indicates default(T) can run program code.

**Code.** Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs:290; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs:785; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.PlaceOperands.cs:87; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.ArgumentClones.cs:183; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.EmptySpreads.cs:86; Source/Mist/ProgramAnalysis/Flow/StatementExits.cs:100

**Second reader: confirmed.** IsStable accepts any DefaultExpression without captures, whatever its type, and Spills then emits no step. StatementExits walks T's storage initializers; LocalLifetimes.MayThrow is coarser, deciding by type only. A class default is emitted as a factory call. The wrong order follows from reading; I did not run it.

## L02 d_q_effects/pattern-getter-operand (weight 5)

**Claim.** HasOperandEffect and MayStore never look inside patterns, so a getter run by an `is` or switch pattern is not counted, while RunsCode, PlaceReads and StatementExits count it.

Node kinds: PropertySubpattern and ListPattern. Operands() yields only the scrutinee of an is-pattern, and the scrutinee, guards and results of a switch.

Shape, where Next's getter changes box:
```
Keep(box, probe is { Next: 1 });   // no effect seen
Keep(box, probe.Next == 1);        // effect seen
```
and for owned places:
```
Show(h.Inner, h is { Renewed: true });
```
Caller path to both: yes, by reading (ArgumentCloneBoundary :114 and PlaceDeferral :48). Whether Stage 5 admits the owned-place shape was not checked.

If the lenient answer is wrong: the inserted clone of box is taken after the getter has changed it, or the owned place is read before the getter runs. The two spellings above could then give different results.

**Code.** Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.Operands.cs:54; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.Operands.cs:68; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.ArgumentClones.cs:114; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.ArgumentClones.cs:183; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.PlaceOperands.cs:48; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.PlaceOperands.cs:87

**Second reader: confirmed.** Both helpers recurse only through Operands(), which yields the scrutinee for `is`, and the scrutinee plus arm operands for a switch, never subpatterns. PlaceReads and StatementExits count pattern getters. RunsCode counts them only when the getter is not flagged auto. Whether Stage 5 admits the example programs was not checked.

## L03 d_q_effects/formatting-tostring (weight 5)

**Claim.** MayStore, HasOperandEffect and RunsCode ignore the user ToString run by interpolation and string `+`, while PlaceReads.MayChange, FormattingCallbacks and PurityJudge count it.

Node kinds: InterpolatedStringExpression holes, and Binary or Compound `+` on string with a null Operator.

Shapes:
```
Keep(box, $"{probe}");              // probe.ToString changes box
var r = (n, $"{probe}") switch { (0, _) => "a", _ => "b" };  // ToString calls a lambda that writes n
```
Caller path to both: the callers are reached (ArgumentCloneBoundary :114, ChangesLater :82). Whether a ToString that writes such state passes the ownership and purity rules is unknown.

If the lenient answer is wrong: the clone sees the changed box. In the second shape ChangesLater returns false, so the tuple element is not copied and the switch reads the later value of n.

**Code.** Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.PlaceOperands.cs:87; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.ArgumentClones.cs:183; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.EmptySpreads.cs:86; Source/Mist/ProgramAnalysis/FormattingCallbacks.cs:36; Source/Mist/ProgramAnalysis/FormattingCallbacks.cs:37; Source/Mist/Backends/CSharpTranspiler/Lowering/PlaceReads.cs:45

**Second reader: confirmed.** None of the three lists interpolation or a string `+` with a null Operator; two only recurse into the hole or operand expressions. PlaceReads.MayChange follows FormattingCallbacks.Sites to the formatters, and PurityJudge judges both forms. Compound assignment is still counted by MayStore and HasOperandEffect as a write. Whether such a ToString passes Stage 5 was not checked.

## L04 d_q_effects/plainread-implicit-op (weight 5)

**Claim.** BodyEmitter.IsPlainRead looks through an implicit conversion without checking for a user operator, while HasOperandEffect, MayStore and ReadsAgain do check.

This is a different helper from the already-known RunsCode item.

Node kind: ImplicitConversionExpression with a non-supplied Operator over a local or field.

Shapes:
```
public static implicit operator Vec<4>(Raw r) { Log.Note("convert"); return ...; }
var total = Sum(raw);        // Sum reads a hidden length from its argument

var ring = new Ring<size>(); // size is a user type with an implicit operator to int
```
In the second shape the captured value is built with ImplicitConversions.At, which can select a user operator.

Caller path to both: IsPlainRead is reached from about 22 call sites, including Evaluates and SlotBindings. Whether the front end accepts these two shapes is unknown.

If the lenient answer is wrong: the value is written into the C# more than once without a temporary, so the operator's code runs more than once and may give two different answers.

**Code.** Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SlotValues.cs:606; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureLocals.cs:234; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.BoundCalls.cs:157; Source/Mist/Backends/CSharpTranspiler/Lowering/ConstructionLowering.MarkedSources.cs:59; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.ArgumentClones.cs:189; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.PlaceOperands.cs:95

**Second reader: confirmed.** IsPlainRead recurses into the operand of every ImplicitConversionExpression without reading Operator, though the node carries the user operator called. HasOperandEffect, MayStore and ReadsAgain all test it. Evaluates and SlotBindings rely on IsPlainRead. Whether the front end accepts the example shapes, or the operator actually runs twice, was not checked.

## L05 d_q_effects/abstract-getter-auto (weight 5)

**Claim.** RunsGetter and RunsCode say an abstract type's `get;` property runs no code because it is flagged auto, while PatternCalls.GetterOf and PlaceReads.Answers count its implementations.

Condition: `Getter.IsAuto: false` is used to mean "runs code". A bodyless getter on an abstract type is built with isAuto: true. StructWrites disagrees with itself: ByMember handles abstract properties first, ByGetter goes straight to the IsAuto shortcut.

Shape:
```
public abstract IProbe { int Next { get; } }
public class Probe : IProbe { public int Next { get { Log.Note("read"); return 1; } } }
var r = p switch { { Next: 1 } => "one", { Next: 2 } => "two", _ => "other" };
```
Caller path to both: RunsGetter is reached for this subpattern (RepeatsRead through MemberReads :72, and WaitsForTest). Whether the arms are then tested separately, so that the getter runs twice, was not fully traced: unknown.

If the lenient answer is wrong: the getter can run once per arm, or before an earlier test that should have stopped it.

**Code.** Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SlotSubpatterns.cs:85; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.EmptySpreads.cs:90; Source/Mist/ProgramModel/Construction/Members/PropertyBuilder.cs:126; Source/Mist/ProgramAnalysis/PatternCalls.cs:9; Source/Mist/Backends/CSharpTranspiler/Lowering/PlaceReads.cs:134; Source/Mist/Backends/CSharpTranspiler/Lowering/StructWrites.cs:31

**Second reader: partly.** Holds for property subpatterns: a bodyless abstract getter is built auto, so RunsGetter and RunsCode skip it. But RunsCode still counts an ordinary member access to it. PatternCalls.GetterOf returns the declared property whatever its kind; it does not look up implementations. Only PlaceReads.Answers does. StructWrites' ByMember/ByGetter difference is real.

## L06 d_q_effects/list-count-runscode (weight 4)

**Claim.** UnitHoisting.RunsCode does not count a list pattern's Count or indexer read, while PlaceReads, StructWrites and StatementExits do.

Node kind: ListPattern over a user collection.

Shape, where Bag.Count's getter calls a lambda that writes n:
```
var r = (n, bag is [1, ..]) switch { (0, true) => "a", _ => "b" };
```
Caller path to both: yes to ChangesLater through BodyEmitter.TupleScrutinees.cs:20. The full shape was not compiled.

If the lenient answer is wrong: the first tuple element is not copied and is read after the write.

**Code.** Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.EmptySpreads.cs:86; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.EmptySpreads.cs:82; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.OrderedReads.cs:31; Source/Mist/Backends/CSharpTranspiler/Lowering/PlaceReads.cs:135; Source/Mist/Backends/CSharpTranspiler/Lowering/StructWrites.cs:136; Source/Mist/ProgramAnalysis/Flow/StatementExits.cs:93

**Second reader: confirmed.** RunsCode has no ListPattern case, and BodyWalker yields only the pattern's elements, so its Count or indexer read never appears as another counted node. The other three use PatternCalls.Of. ChangesLater also asks StructWrites.To, but that covers only patterns testing the same struct local. Reached from tuple scrutinees; the example was not compiled.

## L07 d_q_effects/concat-vs-interp-leave (weight 3)

**Claim.** StatementExits.Leaves says string `+` with a user type can never throw but the same text written as an interpolated string can; FormattingCallbacks treats both alike.

Node kind: BinaryExpression Add with a null Operator and a String result.

Shape:
```
Take(new Handle(), "x" + probe);      // counted as unable to leave
Take(new Handle(), $"x{probe}");      // counted as able to leave
```
Caller path to both: yes. HeldOperands asks CanLeave for the later argument.

If the lenient answer is wrong: when probe.ToString throws, the owned Handle already evaluated is not dropped. The effect in the running program was not checked.

**Code.** Source/Mist/ProgramAnalysis/Flow/StatementExits.cs:80; Source/Mist/ProgramAnalysis/Flow/StatementExits.cs:94; Source/Mist/ProgramAnalysis/FormattingCallbacks.cs:36; Source/Mist/ProgramAnalysis/FormattingCallbacks.cs:37; Source/Mist/ProgramAnalysis/Flow/HeldOperands.cs:30

**Second reader: confirmed.** Leaves answers false for any BinaryExpression with a null Operator, and true for any interpolation with a hole. FormattingCallbacks.Sites lists both. HeldOperands.Exposed asks CanLeave about later operands. The false answer covers the `+` node itself; its operands are still judged separately. The effect on a running program was not checked.

## L08 d_q_place/capture-place-ref-property (weight 4)

**Claim.** The capture-ordering helpers Place and RunsInPlace treat only a ref-returning InvocationExpression as something to leave in place, while LocationResult and ReturnsLocation also include ref-returning properties and indexers.

Disagreement: PropertyReferenceExpression, or MemberAccessExpression with a PropertyResult, whose property returns by ref, used as a value-type receiver.

Shape:
```
struct Counter { public int N; public void Grow<T>() { N = N + 1; } }
class Holder { Counter c; public ref Counter Slot => ref c; public int Size => Next(); }
holder.Slot.Grow<Buffer<holder.Size>>();   // a capture that runs code and that the call does not consume
```
Lead calls Place(receiver, Reading.Receiver). A ref-returning call gets an InPlace step. A ref-returning property matches none of the special cases and falls to line 243, which adds an ordinary step. AtStatement then writes `Counter t = holder.Slot;` (line 511), or Evaluating writes `holder.Slot switch { var t => ... }`, and the call runs on t.

Reaches both: unknown. The code path is there by reading, but it needs a capture of the same call that no hidden argument consumes, and I did not confirm such a program passes Stage 5.

If wrong: the write goes to a copy and is lost. On the separate SlotBindings path the same receiver is safe, because RoutedReceiverLocation at BoundCalls.cs:113 accepts it as a direct location before RunsInPlace is asked.

**Code.** Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureSequence.cs:217; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureSequence.cs:243; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureSequence.cs:271; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CompoundAssignment.cs:261; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureLocals.cs:508; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureLocals.cs:468

**Second reader: partly.** True for ref properties: in Place a value receiver falls to the ordinary step at line 243, and RunsInPlace returns false. Overstated for indexers: Place handles IndexExpression separately, stepping only its receiver and index, never the whole element, so it is not copied; it just gets no InPlace marker. Whether a valid program reaches the property copy was not confirmed.

## L09 d_q_place/packed-shortcut (weight 3)

**Claim.** IsDirectLocation answers true for any path LenderStorage recognises before it asks NotALocation, and LenderStorage has no packed-field check, so the two disagree on packed fields.

Disagreement: FieldReferenceExpression, BackingFieldReferenceExpression or a field MemberAccessExpression that names a field of a packed struct.

Shape:
```
packed struct Header { public Mode mode; public Level level; }
Tune(ref h.level);        // explicit ref
Inspect(h.level);         // parameter lends by location without a ref keyword
```
Reaches both: no for an explicit ref, because PositionAnalyzer.JudgeReference uses NotALocation and reports it. Unknown for a parameter or receiver lent by location without the keyword.

If the lenient answer is wrong: PlanLocation returns Direct and the emitter writes a C# ref to something that is not a field, which C# would reject. ReferenceReceivers.IsDirect, the Stage 5 version of the same question, does go through NotALocation.

**Code.** Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.LentLocations.cs:407; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.LentLocations.cs:411; Source/Mist/ProgramAnalysis/StorageLocations.cs:21; Source/Mist/ProgramAnalysis/Ownership/LenderStorage.cs:14; Source/Mist/ProgramModel/PackedComponents.cs:28; Source/Mist/ProgramAnalysis/Rules/PositionAnalyzer.cs:368

**Second reader: confirmed.** LenderStorage.Of accepts field paths with no packed check, and IsDirectLocation returns true on that before reaching NotALocation, whose first test refuses packed fields. Explicit ref arguments are refused in Stage 5. JudgeLocationLend checks readonly storage, not NotALocation, but I did not confirm that a packed component can be lent by location without the keyword.

## L10 d_q_writes/d_q_writes-1 (weight 5)

**Claim.** StructWrites judges a struct member that changes itself through an extension method or extension property as not writing, while AsyncReceiverWrites and ValueWrites both follow the extension's receiver.

Helpers: StructWrites.ByMember/ByGetter vs AsyncReceiverWrites.Of and ValueWrites.By.
Node kind: InvocationExpression or ExtensionPropertyAccessExpression whose member has a DeclaringBlock.
Why: StructWrites pushes the extension member and walks it with local = null. In that mode Owns accepts ThisExpression and own fields, but a LocalReferenceExpression only when it equals null. The extension receiver is a named local, so `self.n += 1` is never seen as a write.
Shape:
```
owned struct Counter
{
    public int n;
    public void Bump() { this.Raise(); }
}
extension(Counter self)
{
    void Raise() { self.n += 1; }
}
(flag switch { true => a, _ => b }).Bump();
```
Caller path: yes for StructWrites (LendsCalledReceiver -> LendsSelectedReceiver -> ByMember). AsyncReceiverWrites judges the same kind of member when it is promoted to async; whether one member reaches both was not traced.
Effect if the lenient answer is wrong: the selection is emitted as a C# value rather than a location, so Bump changes a copy and a or b keeps its old n. ByGetter has the same gap for getters tested by patterns. StructWritesTests has no extension case (Test/Mist.Tests/Backend/StructWritesTests.cs:23-39). Not executed.

**Code.** Source/Mist/Backends/CSharpTranspiler/Lowering/StructWrites.cs:78; Source/Mist/Backends/CSharpTranspiler/Lowering/StructWrites.cs:118; Source/Mist/Backends/CSharpTranspiler/Lowering/StructWrites.cs:122; Source/Mist/Backends/CSharpTranspiler/Lowering/StructWrites.cs:198; Source/Mist/ProgramModel/Construction/Scaffolding/ExtensionBuilder.cs:64; Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncReceiverWrites.cs:107

**Second reader: partly.** Holds for extension methods and extension getters: they are pushed and walked with local null, and the named receiver local never matches in Owns. Assigning to an extension property on this does count as a write (Stores). AsyncReceiverWrites follows the receiver by its inferred Borrowed level on owned value types, not by walking the body. Not executed.

## L11 d_q_writes/d_q_writes-3 (weight 4)

**Claim.** HostedArguments counts only an instance method call as a write to a constructor parameter's struct, while StructWrites also counts getters, indexers, clones and getters run by patterns.

Helpers: HostedArguments.WrittenReceivers vs StructWrites.Run.
Node kinds missing from the first: MemberAccessExpression to a property, IndexExpression with a user indexer, and property patterns.
Shape:
```
public Derived(Counter c)
    : base(c.Next + (flag switch { ... }), c.n)
{ }
```
where Next is a getter that raises n and the first argument needs statements.
Caller path: yes for HostedArguments, through StatementHost. The two helpers do not judge the same expression through a shared call; they answer the same question for different emission paths.
Effect: the hosted static method takes c by value instead of by ref, so the getter's write stays in that method and the second argument and the constructor body read the old n. Not executed. Whether Stage 5 refuses a writing getter on this parameter was not checked.

**Code.** Source/Mist/Backends/CSharpTranspiler/Emitter/HostedArguments.cs:55; Source/Mist/Backends/CSharpTranspiler/Emitter/HostedArguments.cs:48; Source/Mist/Backends/CSharpTranspiler/Emitter/HostedArguments.cs:29; Source/Mist/Backends/CSharpTranspiler/Emitter/StatementHost.cs:139; Source/Mist/Backends/CSharpTranspiler/Emitter/StatementHost.cs:156; Source/Mist/Backends/CSharpTranspiler/Lowering/StructWrites.cs:114

**Second reader: partly.** The gap is real: WrittenReceivers matches only instance InvocationExpression, so getters, indexers, clones and pattern getters are missed, while StructWrites.Run follows them. But 'only' is overstated: Written also counts assignments, compound assignments, exchanges, and ref or out arguments through UnseenWrites.Stores. Whether Stage 5 refuses such a getter was not checked.

## L12 d_q_writes/d_q_writes-4 (weight 4)

**Claim.** WritesTestedCopy looks only at the getters named directly in a property pattern, while NarrowedWrites also follows nested property patterns.

Condition: a PropertyPattern whose own members are fields but whose nested pattern runs a writing getter. The two also differ on lists: WritesTestedCopy answers true for any list pattern on a value type, NarrowedWrites answers per element.
Shape:
```
var text = holder.Outer switch
{
    { Part: { Next: 1 } } => "one",
    { Part: { Next: 2 } } => "two",
    _ => "other",
};
```
with Part a struct field and Next a getter that raises a counter.
Caller path: yes, ObserveRepeatedReads calls both (lines 31 and 33). NarrowedWrites is asked only about patterns that narrow the type, so it does not cover for the other in every case.
Effect: the repeated-read form can be chosen for a scrutinee C# would test on a copy, so the getter may change the original instead, or the number of writes seen by later arms may differ. Not executed; ObserveArmTests also filters and was not fully traced.

**Code.** Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ObservedArms.cs:126; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ObservedArms.cs:130; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ObservedArms.cs:105; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ObservedArms.cs:115; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ObservedArms.cs:31; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ObservedArms.cs:33

**Second reader: confirmed.** WritesTestedCopy's PropertyPattern case checks only its own subpatterns' getters and never descends into them; NarrowedWrites recurses. However, NarrowedWrites reports a getter only once some enclosing pattern has narrowed the type, so in the claim's un-narrowed example neither reports the nested getter. The wrong-output effect was not established.

## L13 d_q_writes/d_q_writes-5 (weight 4)

**Claim.** A writing getter reached through `?.` has no rule that lends the stored payload, while a method reached through `?.` does.

Helpers: LendsConditionalReceiver takes only InvocationExpression; LendsPropertyReceiver requires IsConditional: false.
Shape:
```
this.opt?.Bump();        // keeps the write
var v = this.opt?.Next;  // Next is a getter that raises n
```
Caller path: unknown for the getter. BodyEmitter.cs:3548 falls through to a plain `?.` when neither rule applies, but earlier cases in the emitter (for example 1400-1413) were not all traced, and Stage 5 may refuse a writing getter here.
Effect if it reaches line 3548: C# runs the getter on the copy Nullable<T> hands out, so the stored struct keeps its old value. Method calls had this defect until MIST-3904 (commit a90d6bb15), which changed only the call form.

**Code.** Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ConditionalCalls.cs:34; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ConditionalCalls.cs:46; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SelectedReceivers.cs:78; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SelectedReceivers.cs:80; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:3548

**Second reader: confirmed.** LendsConditionalReceiver takes only InvocationExpression, and LendsPropertyReceiver requires IsConditional false. The other emitter users of the payload-lending helpers found by search handle calls or field chains. An ordinary conditional getter reaches EmitMemberAccess and is written with plain '?.'. Earlier special cases and a possible Stage 5 refusal were not fully traced; nothing executed.

## L14 d_q_await/else-if-body-held-task (weight 5)

**Claim.** DropInsertion.Nested skips an 'else if' branch, so AsyncCallGraph.ReleasesTask does not make the method async, while the emitter writes an await for a task held by a local in that branch.

Helpers: ReleasesTask (through ReleasedBindings and Nested) versus the emitter's ReleaseLocal. Nested yields ElseBranch only when it is a Block, but the binder makes an 'else if' an IfStatement. ContainsAwait sees the branch because it walks all children. Shape: static void Run(bool a, bool b) { if (a) { Print(1); } else if (b) { Task<int> t = async Work(); Print(2); } }. t is initialized and never reassigned or passed on, so TaskHolders.Following returns null and the release is a plain await when blockingAwaits is false, as it is in an ordinary sync method body. Real caller path reaches both: yes, by reading. If the lenient one is wrong: `await t;` in a C# method without `async`, which C# rejects. Any other await source that promotes the method hides it. Not compiled.

**Code.** Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs:490; Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs:463; Source/Mist/ProgramModel/Construction/Binding/StatementBinder.cs:500; Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncCallGraph.cs:40; Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncCallGraph.cs:127; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.LentLocations.cs:83

**Second reader: confirmed.** Nested yields ElseBranch only when it is a Block, while the binder produces an IfStatement. The emitter walks the else-if body, gets AtExit from the initializer fallback, and Completion writes `await t;` because blockingAwaits is false. The binder records task drops only for calls to Drop, so it does not promote the method either. By reading; not compiled.

## L15 d_q_await/for-body-held-task (weight 5)

**Claim.** DropInsertion.Nested has no ForStatement case, so a task held by a local in a 'for' body does not make the method async, while the emitter writes an await for it.

Helpers: ReleasesTask versus the emitter's ReleaseLocal (and ContainsAwait/AwaitsAtExit, which do see the body). While, foreach, with, if and plain else bodies are visited; for is not. Shape: static void Run() { for (int i = 0; i < 3; i += 1) { Task<int> t = async Work(i); Print(i); } }. The same walk feeds the async-block check and the loop at AsyncCallGraph.cs:168 that registers a struct's async Drop, so those miss a for body too. A task declared in the for initializer is also missed. Real caller path reaches both: yes, by reading. If wrong: `await` in a non-async C# method. A grep of samples and tests found no covering case, but the search was not exhaustive. Not compiled.

**Code.** Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs:490; Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs:472; Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncCallGraph.cs:40; Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncCallGraph.cs:127; Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncCallGraph.cs:168; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.LentLocations.cs:88

**Second reader: confirmed.** Nested has no ForStatement case, so ReleasedBindings misses the body. EmitLoop emits that body through EmitBlock, and the unfollowed task gets a plain await. One detail is overstated: an initializer task the plan does not follow is missed by promotion, but the emitter writes no release for it either. By reading; not compiled.

## L16 d_q_await/lift-async-drop (weight 4)

**Claim.** AsyncLifts.NeedsAwait ignores values whose Drop is async, while the emitter can write an await for their release inside the lifted lambda.

Helpers: NeedsAwait versus AwaitsHeldDrop/AwaitsEndingValue. Condition: a temporary inside the lifted operand has an async Drop. Shape, in an async method: Task<int> t = async Open().Read(); where Open() returns a type with an async Drop. Lift emission sets blockingAwaits to false but leaves awaitsCleanup and the owed list from the enclosing method, because WithCleanupAwaits is never entered for a lift. Real caller path reaches both: yes, by reading. If wrong: `await` inside a non-async Task.Run lambda, which C# rejects. When AwaitsHeldDrop answers false, the release might be added to the enclosing method's owed list instead; that path was not traced.

**Code.** Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncLifts.cs:8; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:1264; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:548; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.FreshReceivers.cs:42; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.PatternOwners.cs:264; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.OwedReleases.cs:56

**Second reader: confirmed.** NeedsAwait never looks at drops of temporaries. A fresh receiver makes EmitScopedLift run EmitOwning, whose releases ask AwaitsHeldDrop. The lift resets only blockingAwaits, so awaitsCleanup stays true from the async method and an await can be written. When that check is false, OwedDrop uses the enclosing owed list instead. By reading; not compiled.

## L17 d_q_await/lift-restated-default (weight 3)

**Claim.** NeedsAwait asks AsyncPromotion.IsPromoted about the called method, while CompletesPromoted asks QualifiedCall.RunsPromoted, which also counts a restated default's call on 'this' that lands on the type's own promoted member.

Node kind: InvocationExpression on 'this' while an abstract type's default body is written again on a struct. Shape: an abstract type with a default body containing Task<int> t = async Compute(); and a struct whose own sync Compute drops a task. NeedsAwait sees the abstract member; the call emitter sees the struct's promoted one. RequiresSpecialAwait and AsyncCallGraph.Scan also use the called method only. Real caller path reaches both: unknown (not traced end to end). If wrong: `await` inside a non-async lambda.

**Code.** Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncLifts.cs:17; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:1195; Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs:192; Source/Mist/Backends/CSharpTranspiler/Emitter/TypeEmitter.cs:452

**Second reader: confirmed.** The two checks differ as stated. IsPromoted is false for an abstract type's method, while RunsPromoted also accepts the type's own promoted answer during restating, and the emitter then writes an await when not blocking. The implicit-this form counts too. I did not trace a whole program to that point, so the resulting broken C# is unproven.

## L18 d_q_await/assignment-target-getter (weight 3)

**Claim.** ContainsAwait and the walkers built on BodyWalker count the getter of a plain assignment's target, while NeedsAwait, the promotion pass and ReferenceReceivers skip it because only the setter runs.

Node kind: AssignmentExpression whose Target is a property or indexer with a promoted getter and a plain setter. (The BodyWalker line cited is in its child table; the assignment row lists Target and Value.) Shape, in an async method: frozen Pt p = items[0]; this.Count = 3; Print(p.X); where Count's getter calls something that drops a task. Real caller path reaches both: yes, by reading. ContainsAwait is the stricter one here, so the cost is an extra copy or a refused lease.

**Code.** Source/Mist/ProgramAnalysis/BodyWalker.cs:160; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.Leases.cs:596; Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncCallGraph.cs:258; Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncLifts.cs:8; Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncAccessors.cs:28; Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncReceiverLoans.cs:273

**Second reader: confirmed.** ContainsAwait walks BodyWalker children, including the assignment target, and CompletesPromoted then sees a promoted getter. RefReadsResumed does the same through DescendantsAndSelf. EvaluatedChildren and ReferenceReceivers skip the target node. The `frozen` example would not show it, because that lease is a FrozenCopy; a located `borrowed` struct or a ref local could.

## L19 d_switch/SW1 (weight 5)

**Claim.** The one-switch-per-arm path re-reads a tested property in each arm for held subjects and for some statement guards, which appears to break the spec's read-once rule.

EmitSequentialArms prints a separate `switch (subject) { case P: ... }` per arm, so C# cannot reuse a member read between arms. The cells that would share the read are planned only when SwitchNeedsHandoff is false (532, 536). When there is also no located storage, a guard must own a binding, or the subject must be a reference type with an arm that owns a call result (532-535). Two ordinary cases miss this. (a) A subject that is a fresh value of a type with a release: HoldsScrutinee is true for any such temporary (PatternBindings.cs:207-210), so SwitchNeedsHandoff is true and nothing is observed. (b) A class subject whose guard needs statements, such as a propagating call, with no owned pattern binding: TryPlan returns false (SwitchGuardMethod.cs:54), the sequential path is taken, and neither observation condition holds. With `{ P: 1 }` then `{ P: 2 }`, P's getter is printed in both tests. Requirement 8 criterion 6 says each property path is read once per switch evaluation, on first demand. This comes from reading the code. I did not compile a program to confirm it, and I did not search the tests for one that accepts the repeat.

**Code.** Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.PatternOwners.cs:532; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.PatternOwners.cs:536; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.PatternOwners.cs:583; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchArms.cs:92; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchGuardMethod.cs:54; Source/Mist/ProgramAnalysis/Flow/PatternBindings.cs:207

**Second reader:** none.

## L20 d_gen_other/stamp-cutoff (weight 4)

**Claim.** StampInstantiations stops silently at 16 rounds or 256 closings per parameter, and a default it misses becomes the CLR zero, which looks like a wrong-output path.

Read, not executed. The emitted `MistDefault<T>.Value` uses a registered factory, then `MistStamp.Default(typeof(T))`, then `default(T)`. If the closing list was cut, the last branch runs and `new T[k]` holds zeros although the struct declares a non-zero default. Definite-assignment 4.1b requires the declared value. Two shapes could reach it: more than 256 distinct closings of one stampable parameter, or a chain of more than 16 forwarding generics whose edges are read callee first, since each round then binds one more link. A unit test pins the 256 cut for a self-growing family. I found no diagnostic at the cut. The same list feeds StorageLimits, ZeroedFactories, AbsentClosings and StaticStorageReach, so a cut can also hide a refusal there.

**Code.** Source/Mist/Backends/CSharpTranspiler/Lowering/StampInstantiations.cs:26; Source/Mist/Backends/CSharpTranspiler/Lowering/StampInstantiations.cs:105; Source/Mist/Backends/CSharpTranspiler/Lowering/StampInstantiations.cs:115; Source/Mist/Backends/CSharpTranspiler/Lowering/StampInstantiations.cs:271; Source/Mist/Backends/CSharpTranspiler/Lowering/StorageStamping.cs:218; specs/definite-assignment/requirements.md:85

**Second reader:** none.

## L21 d_gen_slots/defaults (weight 4)

**Claim.** DefaultClosings lists the closed forms of structs with declared defaults so a registry can supply them, and it drops closings past fixed limits without a diagnostic.

Mist rule: `new T[k]` in a generic body starts each element from the struct's declared default (definite-assignment Requirement 4.1b, as quoted in design.md:1843).
C# gap: a C# array of a struct starts as all zeros, and a shared generic body does not know T's default.
Emits: nothing itself. StampInstantiations feeds StorageStamping, which prints `MistDefault<T>`, a holder that asks registered factories by CLR type.
Consults: SlotSensitivity, ClosingFills, CopiedArguments, StampInstantiations, StorageStamping, EnclosingWitnesses, UnionSpecialization, TypeParameterReach.
Consulted by: StampInstantiations and JointClosings.
Refuses: nothing. Limits are 256 closings per declaration, 4,096 pairs and nesting depth 6, with StampInstantiations adding its own 256 and 16 rounds. `Joined` returns null when a limit was hit; `Of` does not report it. A type with no registration reads `default(T)` in the emitted holder. So a program over a limit could print zeros instead of the declared default. This is from reading only; no program was run, and other registration paths (StampInstantiations.Candidates) may cover some cases.
It is also a second whole-program instantiation finder beside UnionSpecialization, MonomorphSet and StampInstantiations.
(a) Partly. The registry would mostly go, since each copy could write the default directly. The list of closings is what such an emitter would need, and self-nesting generics still have no finite list.
(b) No for the registry, if that backend emits copies or passes the default. It is a .NET shared-body workaround.

**Code.** Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultClosings.cs:13; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultClosings.cs:31; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultClosings.cs:74; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultClosings.cs:104; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultClosings.cs:149; Source/Mist/Backends/CSharpTranspiler/Lowering/StampInstantiations.cs:28

**Second reader:** none.

## L22 d_struct/S4 (weight 4)

**Claim.** KeptDefaults documents a case where a copied ancestor body silently runs the derived struct's answer instead of the ancestor's default, against the no-overriding rule.

AncestorsCalling exists because 'struct inheritance overrides nothing', so an ancestor body that calls a default on itself must keep running that default.

KeptDefaults.Refused skips the kept copy where C# cannot hold it. Its doc comment says that then 'the absorbed body runs the struct's own answer rather than have a valid program refused'. The conditions are:
- an async default that needs the receiver's location
- a ref struct whose default uses `this` as a value
- a default calling a slot whose answer needs a cell

No diagnostic is raised in this path. By reading, that gives different output from the static-dispatch rule. I did not run a program to confirm it.

**Code.** Source/Mist/Backends/CSharpTranspiler/Lowering/KeptDefaults.cs:11; Source/Mist/Backends/CSharpTranspiler/Lowering/KeptDefaults.cs:24; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs:157; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs:442; Source/Mist/Backends/CSharpTranspiler/Lowering/AbsorbedOverloads.cs:10; specs/struct-inheritance/requirements.md:5

**Second reader:** none.

## L23 d_gen_limits/G8 (weight 4)

**Claim.** Two different closings whose argument names sanitize to the same identifier are treated as one copy.

Found by reading only; not reproduced. Copies are deduplicated on their generated name, and Identifier replaces every character that is not a letter or digit with an underscore. So closings over the character values '+' and '-', or over types A_B.C and A.B_C, would produce one name, and the second closing would be dropped and spelled as the first. The value parameter must be on the carrier route, not value-routed, for the character case. DependentCarrierNames and OverloadNames both encode such characters distinctly; this path does not. Copying every generic would route all closings through this naming.

**Code.** Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:884-894; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:918-925; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:506-511; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:1094-1102; Source/Mist/Backends/CSharpTranspiler/Lowering/DependentCarrierNames.cs:274-288; Source/Mist/Backends/CSharpTranspiler/Emitter/OverloadNames.cs:28-31

**Second reader:** none.
