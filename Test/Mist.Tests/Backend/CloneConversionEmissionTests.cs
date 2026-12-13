namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class CloneConversionEmissionTests
{
    private readonly CloneConversionDeclarations declarations = new();

    [Fact]
    public void ACastToTheNewtype_ReadsTheSourcesPrivateAndProtectedMembersThroughAccessors()
    {
        var emitted = declarations.Emit("Jaguar");

        Assert.Contains("public static explicit operator global::Probe.Jaguar(global::Probe.Tiger @this)", emitted);
        Assert.Contains("global::MistǀReceiver<int>.Rebind(ref global::Probe.Jaguar.made, global::Probe.Jaguar.made + 1);", emitted);
        Assert.Contains("new global::Probe.Jaguar(__In_Probe_Tiger_Doubled(@this) + __In_Probe_Cat_lives(@this))", emitted);
        Assert.Contains("copy.Name = @this.Name;", emitted);
        Assert.Contains("private static extern ref int __In_Probe_Cat_lives(global::Probe.Cat __target);", emitted);
    }

    [Fact]
    public void ACastToTheSource_ConstructsItAndWritesItsPrivateStateThroughAccessors()
    {
        var emitted = declarations.Emit("Jaguar");

        Assert.Contains("public static explicit operator global::Probe.Tiger(global::Probe.Jaguar @this)", emitted);
        Assert.Contains("global::MistǀReceiver<int>.Rebind(ref __Out_Probe_Tiger_made(null), __Out_Probe_Tiger_made(null) + 1);", emitted);
        Assert.Contains("__Out_Probe_Tiger_new(@this.Doubled() + @this.lives)", emitted);
        Assert.Contains(
            "__Out_Initialized(new global::Probe.Tiger(@this.Name), __initialized0 => { __Out_Probe_Tiger_stripes(__initialized0) = __Out_Probe_Tiger_stripes(copy); })",
            emitted);
        Assert.Contains("UnsafeAccessorKind.Constructor)]", emitted);
    }

    [Fact]
    public void AConstructedSourcesPrivateState_IsReachedThroughAHolderOverItsDefinitionsParameters()
    {
        var emitted = declarations.Emit("IntCell");

        Assert.Contains("new global::Probe.IntCell(__In_Probe_Cell_Access<int>.__content(@this), global::Probe.IntCell.made)", emitted);
        Assert.Contains("private static class __In_Probe_Cell_Access<T>", emitted);
        Assert.Contains("public static extern ref T __content(global::Probe.Cell<T> __target);", emitted);
    }

    [Fact]
    public void ACastToAConstructedSource_SpellsItsStaticsAndConstructorOnTheConstruction()
    {
        var emitted = declarations.Emit("IntCell");

        Assert.Contains("global::MistǀReceiver<int>.Rebind(ref global::Probe.Cell<int>.Cloned, global::Probe.Cell<int>.Cloned + 1);", emitted);
        Assert.Contains("global::MistǀReceiver<int>.Rebind(ref __Out_Probe_Cell_Access<int>.__made(null), __Out_Probe_Cell_Access<int>.__made(null) + 1);", emitted);
        Assert.Contains("return __Out_Probe_Cell_Access<int>.__new(@this.content, __Out_Probe_Cell_Access<int>.__made(null));", emitted);
        Assert.Contains("public static extern global::Probe.Cell<T> __new(T content, int serial);", emitted);
    }

    [Fact]
    public void AGenericNewtype_NamesEachDirectionsHolderApartAndDeclaresBothOutsideItself()
    {
        var emitted = declarations.Emit("Celled<>");
        var clone = emitted[..emitted.IndexOf("file static class", StringComparison.Ordinal)];

        Assert.Contains("public static explicit operator global::Probe.Celled<C>(global::Probe.Cell<C> @this)", clone);
        Assert.Contains("new global::Probe.Celled<C>(__Probe_Celled_1__In_Probe_Cell_Access<C>.__content(@this), global::Probe.Celled<C>.made)", clone);
        Assert.Contains("return __Probe_Celled_1__Out_Probe_Cell_Access<C>.__new(@this.content, __Probe_Celled_1__Out_Probe_Cell_Access<C>.__made(null));", clone);
        Assert.DoesNotContain("static class", clone);
        Assert.Contains("file static class __Probe_Celled_1__In_Probe_Cell_Access<T>", emitted);
        Assert.Contains("file static class __Probe_Celled_1__Out_Probe_Cell_Access<T>", emitted);
        Assert.Contains("public static extern global::Probe.Cell<T> __new(T content, int serial);", emitted);
    }

    [Fact]
    public void AConditionalAccessThroughAnOptionalConstruction_CallsTheHolderAtItsArguments()
    {
        var emitted = declarations.Emit("IntSpot");

        Assert.Contains("(int?)__Out_Probe_Spot_Access<int>.__spots(", emitted);
        Assert.DoesNotContain("Access<T>.__spots", emitted);
    }

    [Fact]
    public void AHolderOverAConstrainedDefinition_RepeatsItsConstraints()
    {
        var emitted = declarations.Emit("WordSorted");
        var holder = emitted[emitted.IndexOf("private static class __In_Probe_Sorted_Access<T>", StringComparison.Ordinal)..];

        Assert.StartsWith("where T : global::Probe.IShow", holder[(holder.IndexOf('\n') + 1)..].TrimStart());
    }

    [Fact]
    public void AConditionalAccessToAnUnreachableMember_NarrowsItsReceiverBeforeTheAccessor()
    {
        var emitted = declarations.Emit("Ocelot");

        Assert.Matches(@"int\? read = \(maybe is \{ \} (__reached\d+) \? \(int\?\)__Out_Probe_Lynx_spots\(\1\) : null\);", emitted);
        Assert.Matches(@"__Out_When\(maybe, (__reached\d+) => __Out_Probe_Lynx_Bump\(\1\)\);", emitted);
        Assert.Contains("private static extern void __Out_Probe_Lynx_Bump(global::Probe.Lynx __target);", emitted);
    }

    [Fact]
    public void ACoalescingWriteThroughAComputedProperty_ReadsAndWritesThroughItsAccessors()
    {
        var emitted = declarations.Emit("Ocelot");

        Assert.Contains(
            "__In_Coalesced(@this, (object?)null, (__t, __k) => __In_Probe_Lynx_get_Note(__t), (__t, __k, __v) => __In_Probe_Lynx_set_Note(__t, __v), () => \"self\");",
            emitted);
    }

    [Fact]
    public void AGenericMethod_IsCalledThroughAGenericAccessor()
    {
        var emitted = declarations.Emit("Ocelot");

        Assert.Contains("new global::Probe.Ocelot(__In_Probe_Lynx_Echo<int>(@this, __In_Probe_Lynx_spots(@this)))", emitted);
        Assert.Contains("private static extern T __In_Probe_Lynx_Echo<T>(global::Probe.Lynx __target, T value);", emitted);
        Assert.Contains("private static extern string __In_Probe_Lynx_Shown<U>(global::Probe.Lynx __target, U item)", emitted);
        Assert.Contains("    where U : global::Probe.IShow;", emitted);
    }

    [Fact]
    public void AnIndexer_IsReadAndWrittenThroughItsItemAccessors()
    {
        var emitted = declarations.Emit("Ocelot");

        Assert.Contains("copy[1] = __In_Probe_Lynx_get_Item(@this, 1) + 10;", emitted);
        Assert.Contains("__Out_Probe_Lynx_set_Item(copy, 1, (@this[1] + 10));", emitted);
        Assert.Contains("private static extern void __Out_Probe_Lynx_set_Item(global::Probe.Lynx __target, int index, int value);", emitted);
    }

    [Fact]
    public void AWriteThroughASetOnlyIndexer_DeclaresNoGetter()
    {
        var emitted = declarations.Emit("Caracal");

        Assert.Contains("__Out_Probe_Serval_set_Item(copy, 1, 2);", emitted);
        Assert.DoesNotContain("get_Item", emitted);
    }

    [Fact]
    public void AMethodGroup_IsALambdaOverItsAccessorWithAnExplicitReceiverBoundOnce()
    {
        var emitted = declarations.Emit("Ocelot");

        Assert.Contains("global::System.Func<int> three = ((global::System.Func<int>)(() => __In_Probe_Lynx_Three(@this)));", emitted);
        Assert.Contains("global::System.Func<int> copyThree = __Out_Bound(copy, __t => (global::System.Func<int>)(() => __Out_Probe_Lynx_Three(__t)));", emitted);
        Assert.Contains("global::System.Func<int> three = @this.Three;", emitted);
    }

    [Fact]
    public void ACloneOfASelfTypedSlot_IsTheConversionItselfAndGuardsAnAbsentOperand()
    {
        var emitted = declarations.Emit("Chain");

        Assert.Matches(@"new global::Probe\.Chain\(@this\.Item, \(@this\.Next is \{ \} (__converted\d+) \? \(global::Probe\.Chain\)\(\1\) : null\)\)", emitted);
        Assert.Matches(@"new global::Probe\.Link\(@this\.Item, \(@this\.Next is \{ \} (__converted\d+) \? \(global::Probe\.Link\)\(\1\) : null\)\)", emitted);
        Assert.DoesNotContain(".Clone()", emitted[emitted.IndexOf("explicit operator", StringComparison.Ordinal)..]);
    }

    [Fact]
    public void ATestNamingTheResultWithinAConversion_TestsForTheOperandAndCastsWhatItBinds()
    {
        var emitted = declarations.Emit("Twig<>");
        var clone = emitted[..emitted.IndexOf("file static class", StringComparison.Ordinal)];

        Assert.Contains("if (@this.Next is global::Probe.Branch<T> next)", clone);
        Assert.Contains("new global::Probe.Twig<T>(@this.Item, ((global::Probe.Twig<T>)(next)))", clone);
        Assert.Contains("if (@this.Next is global::Probe.Twig<T> next)", clone);
        Assert.Contains("new global::Probe.Branch<T>(@this.Item, ((global::Probe.Branch<T>)(next)))", clone);
        Assert.Contains("file static class __Probe_Twig_1__In_Probe_Branch_Access<T>", emitted);
    }

    [Fact]
    public void AConversionNoCastCalls_IsNotEmitted()
    {
        Assert.DoesNotContain("explicit operator", declarations.Emit("Puma"));
    }

    [Fact]
    public void ACastOfACloneOfALiteralClosing_ReadsTheSlotAtTheClosingInBothDirections()
    {
        var emitted = declarations.Emit("Score");

        Assert.Equal(3, emitted.Split("long step = ((long)3);").Length - 1);
        Assert.DoesNotContain("TN.Value", emitted);
        Assert.Contains("return __Out_Probe_Tally_Access<Const_3>.__new(@this.count + step);", emitted);
    }
}