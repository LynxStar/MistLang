using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed partial class StorageWriteSummaryTests
{
    public enum Held
    {
        Writer,
        WriterOfInt,
        Harmless,
        Primitive,
        Optional,
        NotDefaultable,
    }

    [Theory]
    [InlineData(Held.Writer, true)]
    [InlineData(Held.WriterOfInt, false)]
    [InlineData(Held.Harmless, false)]
    [InlineData(Held.Primitive, false)]
    [InlineData(Held.Optional, false)]
    [InlineData(Held.NotDefaultable, false)]
    public void ADefaultExpressionWritesWhatTheDefaultItBuildsWrites(Held held, bool expected)
    {
        var types = new HeldTypes(this);
        var outer = new Generic("Outer", "U");
        var make = outer.Method("Make", [], Body(new DefaultExpression(Node(), types.Closed(held, outer.T))));

        var writes = Gather([.. types.All, outer]);

        Assert.Equal(expected ? Set(outer.T) : Set(), writes[(make, StorageAccess.Read)]);
    }

    [Theory]
    [InlineData(Held.Writer, false, true)]
    [InlineData(Held.Writer, true, true)]
    [InlineData(Held.WriterOfInt, false, false)]
    [InlineData(Held.Harmless, false, false)]
    [InlineData(Held.Harmless, true, false)]
    [InlineData(Held.Primitive, false, false)]
    [InlineData(Held.Optional, false, false)]
    public void StorageLeftToItsDefaultWritesForTheDefaultAndForEveryDeclaredConstructor(Held held, bool isProperty, bool expected)
    {
        var types = new HeldTypes(this);
        var implicitly = holding("Implicit");
        var declared = holding("Declared");
        var constructor = declared.Constructor([], Body());

        var writes = Gather([.. types.All, implicitly, declared]);

        Assert.Equal(expected ? Set(implicitly.T) : Set(), writes[(implicitly.Type, StorageAccess.Read)]);
        Assert.Equal(expected ? Set(declared.T) : Set(), writes[(constructor, StorageAccess.Read)]);

        Generic holding(string name)
        {
            var holder = new Generic(name, "H");
            var type = types.Closed(held, holder.T);
            _ = isProperty ? (object)holder.AutoProperty("Inner", type, isStatic: false) : holder.Field("Inner", type);
            return holder;
        }
    }

    [Fact]
    public void StorageWithAnInitializerOrOfATypeWithoutADefaultBuildsNone()
    {
        var types = new HeldTypes(this);
        var initialized = new Generic("Initialized", "I");
        initialized.Field("Inner", types.Closed(Held.Writer, initialized.T)).Initializer = Local("given", types.Closed(Held.Writer, initialized.T));
        var initializedConstructor = initialized.Constructor([], Body());
        var assigned = new Generic("Assigned", "A");
        _ = assigned.Field("Inner", types.Closed(Held.NotDefaultable, assigned.T));
        var assignedConstructor = assigned.Constructor([], Body());

        var writes = Gather([.. types.All, initialized, assigned]);

        Assert.Empty(writes[(initializedConstructor, StorageAccess.Read)]);
        Assert.Empty(writes[(assignedConstructor, StorageAccess.Read)]);
    }

    [Theory]
    [InlineData(Held.Writer, true)]
    [InlineData(Held.WriterOfInt, false)]
    [InlineData(Held.Harmless, false)]
    public void ATypeBindingWritesWhatTheBoundTypesDefaultWrites(Held bound, bool expected)
    {
        var types = new HeldTypes(this);
        var holder = new Generic("Holder", "H");
        _ = holder.Field("Shape", new AbstractType("Shape", "Probe", new Scope(null), null, null));
        Block(holder, new DefaultBindingEntry("Shape", types.Closed(bound, holder.T), [], new DefaultTypeBindingDefaultFieldInitializerNode()));

        var writes = Gather([.. types.All, holder]);

        Assert.Equal(expected ? Set(holder.T) : Set(), writes[(holder.Type, StorageAccess.Read)]);
    }

    [Fact]
    public void AWrittenEntryReplacesTheDefaultOfTheStorageItNames()
    {
        var types = new HeldTypes(this);
        var holder = new Generic("Holder", "H");
        var type = types.Closed(Held.Writer, holder.T);
        _ = holder.Field("Inner", type);
        Block(holder, new DefaultValueEntry("Inner", Local("given", type)));

        var writes = Gather([.. types.All, holder]);

        Assert.Empty(writes[(holder.Type, StorageAccess.Read)]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADefaultBlockBesideAConstructorWritesForTheDefaultAlone(bool binds)
    {
        var types = new HeldTypes(this);
        var both = new Generic("Both", "B");
        var constructor = both.Constructor([], Body());
        var slot = new FieldReferenceExpression(Node(), both.Value);
        _ = both.Field("Shape", new AbstractType("Shape", "Probe", new Scope(null), null, null));
        Block(
            both,
            new DefaultBindingEntry("Shape", types.Closed(binds ? Held.Writer : Held.Harmless, both.T), [], new DefaultTypeBindingDefaultFieldInitializerNode()),
            new DefaultValueEntry("Count", binds ? HandBuiltModel.Literal(Int32, 0) : Assign(slot, slot)));
        var outer = new Generic("Outer", "U");
        var closed = Interner.GetOrCreateConstructedType(both.Type, [outer.T]);
        var defaults = outer.Method("Defaults", [], Body(new DefaultExpression(Node(), closed)));
        var constructs = outer.Method("Constructs", [], Body(New(both, outer.T, constructor)));

        var writes = Gather([.. types.All, both, outer]);

        Assert.Equal(Set(outer.T), writes[(defaults, StorageAccess.Read)]);
        Assert.Empty(writes[(constructs, StorageAccess.Read)]);
    }

    [Theory]
    [InlineData(Held.Writer, false, true)]
    [InlineData(Held.Writer, true, true)]
    [InlineData(Held.WriterOfInt, false, false)]
    [InlineData(Held.Harmless, false, false)]
    [InlineData(Held.Harmless, true, false)]
    [InlineData(Held.Primitive, false, false)]
    public void AConstructionOfATypeParameterRunsWhatTheTypeACallerClosesItWithRuns(Held held, bool declaresConstructor, bool expected)
    {
        var types = new HeldTypes(this);
        if(declaresConstructor)
        {
            foreach(var type in types.All)
            {
                _ = type.Constructor([], Body());
            }
        }

        var helper = new Generic("Helper", "Z");
        var make = helper.Method("Make", [], null);
        var built = BindingFragments.Parameter(make, "U");
        make.Body!.Statements = Body(new NewExpression(Node(), built, [], constructor: null, [], parameterTypes: null)).Statements;
        var twice = helper.Method("Twice", [], null);
        var handed = BindingFragments.Parameter(twice, "V");
        twice.Body!.Statements = Body(Call(Callee(This(helper.Type), make, handed), make)).Statements;
        var outer = new Generic("Outer", "T");
        var closed = types.Closed(held, outer.T);
        var direct = outer.Method("Direct", [], Body(Call(Callee(This(helper.Type), make, closed), make)));
        var through = outer.Method("Through", [], Body(Call(Callee(This(helper.Type), twice, closed), twice)));

        var writes = Gather([.. types.All, helper, outer]);

        Assert.Equal(expected ? Set(outer.T) : Set(), writes[(direct, StorageAccess.Read)]);
        Assert.Equal(expected ? Set(outer.T) : Set(), writes[(through, StorageAccess.Read)]);
        Assert.Empty(writes[(make, StorageAccess.Read)]);
    }

    private static void Block(Generic owner, params DefaultEntry[] entries)
    {
        owner.Type.DefaultBlock = new DefaultBlock(entries, new DefaultBlockDeclarationNode());
    }

    private sealed class HeldTypes
    {
        private readonly StorageWriteSummaryTests tests;

        private readonly Generic writer = new("Writer", "W");

        private readonly Generic harmless = new("Harmless", "P");

        private readonly Generic notDefaultable = new("NotDefaultable", "N");

        public HeldTypes(StorageWriteSummaryTests tests)
        {
            this.tests = tests;
            writer.Count.Initializer = Assign(new FieldReferenceExpression(Node(), writer.Value), new FieldReferenceExpression(Node(), writer.Value));
            harmless.Count.Initializer = HandBuiltModel.Literal(tests.Int32, 7);
            notDefaultable.Count.Initializer = Assign(
                new FieldReferenceExpression(Node(), notDefaultable.Value), new FieldReferenceExpression(Node(), notDefaultable.Value));
            _ = notDefaultable.Field("Shape", new AbstractType("Shape", "Probe", new Scope(null), null, null));
        }

        public Generic[] All => [writer, harmless, notDefaultable];

        public IMistType Closed(Held held, IMistType argument)
        {
            return held switch
            {
                Held.Writer => Close(writer, argument),
                Held.WriterOfInt => Close(writer, tests.Int32),
                Held.Harmless => Close(harmless, argument),
                Held.Primitive => tests.Int32,
                Held.Optional => new UnionType([Close(writer, argument), tests.fragments.Built.Type("Void")]),
                Held.NotDefaultable => Close(notDefaultable, argument),
                _ => throw new ArgumentOutOfRangeException(nameof(held)),
            };
        }

        private IMistType Close(Generic type, IMistType argument)
        {
            return tests.Interner.GetOrCreateConstructedType(type.Type, [argument]);
        }
    }
}