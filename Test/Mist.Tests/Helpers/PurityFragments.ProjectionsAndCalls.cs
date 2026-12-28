using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PurityFragments
{
    public enum LentFrom
    {
        Field,
        Call,
        Owned,
    }

    public IReadOnlyList<Diagnostic> FrozenLocalDeclaredOver(bool owned)
    {
        var ext = Input("ext", box);
        var mine = new LocalVariable("b", box) { Ownership = OwnershipKind.Owned };
        var f = new LocalVariable("f", box) { Ownership = OwnershipKind.Frozen };
        var statements = new List<Statement>();

        if(owned)
        {
            statements.Add(new LocalDeclarationStatement(mine, Fresh(box)));
        }

        statements.Add(new LocalDeclarationStatement(f, Ref(owned ? mine : ext)));
        statements.Add(new ReturnStatement(Access(Ref(f), n, 37), Integer));
        var count = Method(probe, "Count", Integer, PureStatic, HandBuiltModel.Block([.. statements]), owned ? [] : [ext]);
        return Judge(new PurityAnalyzer(), count);
    }

    public IReadOnlyList<Diagnostic> FrozenParameterLent(LentFrom from)
    {
        var holder = HandBuiltModel.Class("Holder");
        var items = Field(holder, "Items", box, isReadonly: true);
        var xs = Input("xs", box, OwnershipKind.Frozen);
        var size = Method(probe, "Size", Integer, PureStatic, Returning(Access(Ref(xs), n)), xs);
        var x = Input("x", box);
        var id = Method(probe, "Id", box, PureStatic, Returning(Ref(x)), x);
        var h = Input("h", holder);
        var mine = new LocalVariable("mine", box) { Ownership = OwnershipKind.Owned };

        var body = from switch
        {
            LentFrom.Field => Returning(Call(size, null, 0, Access(Ref(h), items, 37))),
            LentFrom.Call => Returning(Call(size, null, 0, Call(id, null, 37, Access(Ref(h), items)))),
            _ => HandBuiltModel.Block(
                new LocalDeclarationStatement(mine, Fresh(box)),
                new ReturnStatement(Call(size, null, 0, Ref(mine, 37)), Integer)),
        };

        var count = Method(probe, "Count3", Integer, PureStatic, body, h);
        return Judge(new PurityAnalyzer(), count);
    }

    public IReadOnlyList<Diagnostic> FrozenParameterLentAReadonlyReference()
    {
        box.Modifiers = box.Modifiers with { IsOwned = true };
        var input = new LocalVariable("source", box)
        {
            IsRef = true,
            IsReadonly = true,
            Parameter = new Parameter("source", box, new ParameterModifier(true, true, OwnershipKind.Unrestricted)),
        };
        var frozen = Input("frozen", box, OwnershipKind.Frozen);
        var size = Method(probe, "Size", Integer, PureStatic, Returning(Access(Ref(frozen), n)), frozen);
        var reader = Method(probe, "Read", Integer, PureStatic, Returning(Call(size, null, 0, Ref(input, 37))), input);

        return Judge(new PurityAnalyzer(), reader);
    }

    public IReadOnlyList<Diagnostic> WithFrozenReceiver(OwnershipKind tier)
    {
        box.Modifiers = box.Modifiers with { IsOwned = true };
        var get = Method(box, "Get", Integer, Pure, Returning(new FieldReferenceExpression(Node(), n)));
        get.DeclaredThisTier = ThisTier.Frozen;
        var b = Input("b", box, tier);
        var c = new LocalVariable("c", box);

        var body = tier is OwnershipKind.Frozen
            ? Returning(Call(get, Ref(b), 37))
            : HandBuiltModel.Block(new LocalDeclarationStatement(c, Ref(b)), new ReturnStatement(Call(get, Ref(c), 37), Integer));

        var read = Method(probe, "Read", Integer, PureStatic, body, b);
        return Judge(new PurityAnalyzer(), read);
    }

    public IReadOnlyList<Diagnostic> FrozenReceiverFunctionReference(bool owned)
    {
        box.Modifiers = box.Modifiers with { IsOwned = owned };
        var get = Method(box, "Get", Integer, Pure, Returning(new FieldReferenceExpression(Node(), n)));
        get.DeclaredThisTier = ThisTier.Frozen;
        var b = Input("b", box);
        var f = new LocalVariable("f", Function(pure: true, Integer));
        var reference = new FunctionReferenceExpression(Node(37), Ref(b), get, f.Type);
        var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block(new LocalDeclarationStatement(f, reference)), b);

        return Judge(new PurityAnalyzer(), main);
    }

    public IReadOnlyList<Diagnostic> TieredParameterErasedByPureFunctionTypeConversion(OwnershipKind tier)
    {
        var xs = Input("xs", box, tier);
        var size = Method(probe, "Size", Integer, PureStatic, Returning(Access(Ref(xs), n)), xs);
        var f = new LocalVariable("f", Function(pure: true, Integer, box));
        var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block(
            new LocalDeclarationStatement(f, new FunctionReferenceExpression(Node(37), new TypeReferenceExpression(Node(), probe), size, f.Type))));
        return Judge(new PurityAnalyzer(), main);
    }

    public IReadOnlyList<Diagnostic> ParamsArrayPassed(bool expanded)
    {
        var xs = Input("xs", ArrayOf(Integer));
        xs.Parameter!.IsFlattened = true;
        var sum = Method(probe, "Sum", Integer, PureStatic, Returning(Literal(Integer, 0L)), xs);
        var ext = Input("ext", ArrayOf(Integer));
        var call = expanded ? Call(sum, null, 0, Literal(Integer, 1L), Literal(Integer, 2L)) : Call(sum, null, 0, Ref(ext, 37));
        var forward = Method(probe, "Forward", Integer, PureStatic, Returning(call), ext);
        return Judge(new PurityAnalyzer(), forward);
    }

    public IReadOnlyList<Diagnostic> PatternBindingReassignedKeepsItsScrutineeOrigin()
    {
        var ext = Input("ext", box);
        var mine = new LocalVariable("mine", box);
        var b = new LocalVariable("b", box);
        var poke = Method(probe, "Poke", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(mine, Fresh(box)),
            new ExpressionStatement(new IsPatternExpression(Node(), Ref(mine), new TypeTestPattern(Node(), box, b), boolean)),
            new ExpressionStatement(Assign(Ref(b), Ref(ext))),
            new ExpressionStatement(Assign(Access(Ref(b), n, 37), Literal(Integer, 1L))),
            new ReturnStatement(Literal(Integer, 0L), Integer)), ext);
        return Judge(new PurityAnalyzer(), poke);
    }

    public IReadOnlyList<Diagnostic> RefReturnOnAnOwnedReceiverPointsIntoAFrozenArgument()
    {
        var cellular = HandBuiltModel.Class("Slot");
        var fresh = PureConstructor(cellular);
        var lent = Input("b", box, OwnershipKind.Frozen);
        var at = Method(cellular, "At", Integer, Public with { IsRef = true }, Returning(Access(Ref(lent), n)), lent);
        var src = Input("src", box, OwnershipKind.Frozen);
        var c = new LocalVariable("c", cellular);
        var r = new LocalVariable("r", Integer) { IsRef = true };
        var poke = Method(probe, "Poke", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(c, new NewExpression(Node(), cellular, [], fresh, [], [])),
            new LocalDeclarationStatement(r, Call(at, Ref(c), 0, Ref(src))),
            new ExpressionStatement(Assign(Ref(r, 37), Literal(Integer, 1L))),
            new ReturnStatement(Literal(Integer, 1L), Integer)), src);
        return Judge(new PurityAnalyzer(), poke);
    }

    public IReadOnlyList<Diagnostic> NewtypeCopyConversionReadsMutableStorage()
    {
        var gauge = HandBuiltModel.Class("R");
        gauge.Modifiers = Public with { IsReadonly = true };
        gauge.PropertiesList.Add(new Property("X", Integer, Public)
        {
            DeclaringType = gauge,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        });
        var copy = HandBuiltModel.Newtype("NR", gauge);
        var conversion = new CastOperator(copy, new Parameter("value", gauge), false, Static) { CopiesClone = true };
        var r = Input("r", gauge);
        var cast = new CastExpression(Node(37), Ref(r), copy, [new ConversionFunction(conversion, gauge, copy)], copy);
        var snap = Method(probe, "Snap", copy, PureStatic, Returning(cast), r);
        return Judge(new PurityAnalyzer(), snap);
    }

    public IReadOnlyList<Diagnostic> LocalReadonlyObjectInitializer(bool fromThis)
    {
        var holder = HandBuiltModel.Class("Holder");
        var items = Field(holder, "Items", box, ownership: OwnershipKind.Owned);
        var fresh = PureConstructor(holder);
        var ext = Input("ext", box);
        Expression source = fromThis ? Access(new ThisExpression(Node(), holder), items, 37) : Ref(ext, 37);
        var entry = new ObjectInitializerAssignment(Node(), "Items", source, box, member: new FieldResult(items, holder, []));
        var wrap = Method(holder, "Wrap", holder, LocalReadonly, Returning(new NewExpression(Node(), holder, [], fresh, [entry], [])), ext);
        return Judge(new PurityAnalyzer(), wrap);
    }

    public IReadOnlyList<Diagnostic> TypePatternUnboxedStructCopiedIntoAnOwnLocal()
    {
        var bump = Contract("IBump");
        var shape = HandBuiltModel.Struct("S");
        shape.BaseAbstractTypes.Add(bump);
        var x = Field(shape, "X", Integer);
        var b = Input("b", bump);
        var t = new LocalVariable("t", shape);
        var copy = new LocalVariable("s", shape);
        var read = Method(probe, "Read", Integer, PureStatic, HandBuiltModel.Block(
            new ExpressionStatement(new IsPatternExpression(Node(), Ref(b), new TypeTestPattern(Node(37), shape, t), boolean)),
            new LocalDeclarationStatement(copy, Ref(t)),
            new ReturnStatement(Access(Ref(copy), x), Integer)), b);
        return Judge(new PurityAnalyzer(), read);
    }

    public IReadOnlyList<Diagnostic> ReadonlyStructLocalCapturedByAPureLambda(bool mutates)
    {
        var counter = HandBuiltModel.Struct("S");
        var x = Field(counter, "X", Integer);
        var fresh = PureConstructor(counter);
        var bump = Method(counter, "Bump", Integer, Local, HandBuiltModel.Block(
            new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), x), Literal(Integer, 1L))),
            new ReturnStatement(new FieldReferenceExpression(Node(), x), Integer)));
        var peek = Method(counter, "Peek", Integer, LocalReadonly, Returning(new FieldReferenceExpression(Node(), x)));
        var s = new LocalVariable("s", counter) { IsReadonly = true };
        var step = Function(pure: true, Integer);
        var f = new LocalVariable("f", step);
        var lambda = new LambdaExpression(Node(), [], Call(mutates ? bump : peek, Ref(s), 37), null, false, step);
        var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block(
            new LocalDeclarationStatement(s, new NewExpression(Node(), counter, [], fresh, [], [])),
            new LocalDeclarationStatement(f, lambda)));
        return Judge(new PurityAnalyzer(), main);
    }

    public IReadOnlyList<Diagnostic> StaticConstructorBody(bool writesOwnStatic)
    {
        var util = HandBuiltModel.Class("Util");
        var runs = Field(util, "Runs", Integer, isStatic: true);
        util.ConstructorsList.Add(new Constructor("Util", util, [], Static)
        {
            DeclaringType = util,
            Body = HandBuiltModel.Block(writesOwnStatic ? new ExpressionStatement(Assign(StaticRead(runs), Literal(Integer, 1L))) : WriteStatic(ticks)),
        });
        var twice = Method(util, "Twice", Integer, PureStatic, Returning(Literal(Integer, 2L)));
        var use = Method(probe, "Use", Integer, PureStatic, Returning(Call(twice, null, 37)));
        return Judge(new PurityAnalyzer(), use);
    }

    public IReadOnlyList<Diagnostic> ImplicitChainToParamsOnlyBaseConstructor()
    {
        var root = HandBuiltModel.Class("Base");
        var ns = Input("ns", ArrayOf(Integer));
        ns.Parameter!.IsFlattened = true;
        root.ConstructorsList.Add(new Constructor("Base", root, [ns.Parameter], Public) { DeclaringType = root, Body = HandBuiltModel.Block(WriteStatic(ticks)) });
        var derived = HandBuiltModel.Class("Derived", root);
        var constructor = new Constructor("Derived", derived, [], Pure) { DeclaringType = derived, DeclarationNode = Node(37), Body = HandBuiltModel.Block() };
        derived.ConstructorsList.Add(constructor);
        return model.Analyze(new PurityAnalyzer(), constructor.Body, [], derived, constructor);
    }

    private (ClassType Row, Indexer Indexer, Property Count) Row()
    {
        var row = HandBuiltModel.Class("Row");
        _ = PureConstructor(row);
        var count = new Property("Count", Integer, Public)
        {
            DeclaringType = row,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(Integer, 2L), Integer)) },
        };
        row.PropertiesList.Add(count);
        var indexer = new Indexer(Integer, [new Parameter("i", Integer)], Pure) { DeclaringType = row, Getter = new PropertyAccessor { Body = Returning(Literal(Integer, 1L)) } };
        row.IndexersList.Add(indexer);
        return (row, indexer, count);
    }

    public IReadOnlyList<Diagnostic> IndexFromEndRunsCountGetterUnjudged()
    {
        var (row, indexer, count) = Row();
        var r = new LocalVariable("r", row);
        var index = new IndexExpression(Node(37), Ref(r), Literal(Integer, 1L), Integer) { Indexer = indexer, FromEnd = new CountedIndexer(indexer, Integer, count) };
        var last = Method(probe, "Last", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(r, Fresh(row)),
            new ReturnStatement(index, Integer)));
        return Judge(new PurityAnalyzer(), last);
    }

    public IReadOnlyList<Diagnostic> ListPatternRunsCountAndIndexerGettersUnjudged()
    {
        var (row, indexer, count) = Row();
        var r = new LocalVariable("r", row);
        var pattern = new ListPattern(Node(37), [], row) { Reads = new CountedIndexer(indexer, Integer, count) };
        var starts = Method(probe, "Starts", boolean, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(r, Fresh(row)),
            new ReturnStatement(new IsPatternExpression(Node(), Ref(r), pattern, boolean), boolean)));
        return Judge(new PurityAnalyzer(), starts);
    }

    public IReadOnlyList<Diagnostic> ForeachCallsEnumeratorDispose()
    {
        var disposable = new AbstractType("IDisposable", "System", new Scope(null), null, null);
        var enumerator = HandBuiltModel.Class("Enumerator");
        enumerator.BaseAbstractTypes.Add(disposable);
        _ = PureConstructor(enumerator);
        var moveNext = Method(enumerator, "MoveNext", boolean, Local, Returning(Literal(boolean, false)));
        var current = new Property("Current", Integer, LocalReadonly) { DeclaringType = enumerator, Getter = new PropertyAccessor { IsAuto = true } };
        enumerator.PropertiesList.Add(current);
        _ = Method(enumerator, "Dispose", unit, Public, HandBuiltModel.Block(WriteStatic(ticks)));
        var sequence = HandBuiltModel.Class("Seq");
        _ = PureConstructor(sequence);
        var getEnumerator = Method(sequence, "GetEnumerator", enumerator, Pure, Returning(Fresh(enumerator)));
        var s = new LocalVariable("s", sequence);
        var loop = new ForEachStatement(new LocalVariable("x", Integer), Ref(s, 37), HandBuiltModel.Block())
        {
            GetEnumerator = getEnumerator,
            MoveNext = moveNext,
            Current = current,
        };
        var sum = Method(probe, "Sum", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(s, Fresh(sequence)),
            loop,
            new ReturnStatement(Literal(Integer, 0L), Integer)));
        return Judge(new PurityAnalyzer(), sum, sequence, enumerator);
    }

    public IReadOnlyList<Diagnostic> ForeachOverAnUnrecordedGetEnumerator()
    {
        var sequence = HandBuiltModel.Class("Bag2");
        _ = PureConstructor(sequence);
        var b = new LocalVariable("b", sequence);
        var sum = Method(probe, "Sum", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(b, Fresh(sequence)),
            new ForEachStatement(new LocalVariable("x", Integer), Ref(b, 37), HandBuiltModel.Block()),
            new ReturnStatement(Literal(Integer, 0L), Integer)));
        return Judge(new PurityAnalyzer(), sum);
    }

    public IReadOnlyList<Diagnostic> InterpolationDispatchesToIFormattableToString()
    {
        var formattable = new AbstractType("IFormattable", "System", new Scope(null), null, null);
        var formatted = new ClassType("Boxed", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>(37));
        formatted.BaseAbstractTypes.Add(formattable);
        return PureMethodInterpolates(formatted);
    }

    public IReadOnlyList<Diagnostic> StringConcatenationFormatsATypeParameter()
    {
        var parameter = new TypeParameter("T", 0, probe.Scope, probe);
        var o = Input("o", parameter);
        var concatenation = new BinaryExpression(Node(), Literal(Text, "v="), BinaryOperatorKind.Add, Ref(o, 37), Text);
        var show = Method(probe, "Show", Text, PureStatic, Returning(concatenation), o);
        show.TypeParametersList.Add(parameter);
        return Judge(new PurityAnalyzer(), show);
    }

    public IReadOnlyList<Diagnostic> ConstructorContextClause(bool chained)
    {
        var seeded = HandBuiltModel.Class("Seeded");
        var reading = new Constructor("Seeded", seeded, [], Pure) { DeclaringType = seeded, Body = HandBuiltModel.Block() };
        reading.ContextBindingsList.Add(new ContextBinding(Integer, "n"));
        seeded.ConstructorsList.Add(reading);

        if(!chained)
        {
            var direct = Method(probe, "Direct", seeded, PureStatic, Returning(new NewExpression(Node(37), seeded, [], reading, [], [])));
            return Judge(new PurityAnalyzer(), direct);
        }

        var derived = HandBuiltModel.Class("Derived", seeded);
        var chaining = new Constructor("Derived", derived, [], Pure)
        {
            DeclaringType = derived,
            DeclarationNode = Node(37),
            Body = HandBuiltModel.Block(),
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = reading,
        };
        derived.ConstructorsList.Add(chaining);
        return model.Analyze(new PurityAnalyzer(), chaining.Body, [], derived, chaining);
    }

    public IReadOnlyList<Diagnostic> EnumVariantReadRunsMemberValueInitializers()
    {
        var seeds = HandBuiltModel.Class("Seeds");
        var loud = Method(seeds, "Loud", Integer, Static, HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(Integer, 7L), Integer)));
        var level = HandBuiltModel.Enum("Level", Integer);
        var low = new EnumMember("Low", false, Call(loud, null, 0));
        level.MembersList.Add(low);
        var read = new MemberAccessExpression(Node(37), new TypeReferenceExpression(Node(), level), "Low", level, member: new EnumMemberResult(low, level));
        var check = Method(probe, "Check", level, PureStatic, Returning(read));
        return Judge(new PurityAnalyzer(), check);
    }

    private static NewExpression Fresh(ConcreteType type)
    {
        var constructor = type.ConstructorsList.Find(candidate => !candidate.Modifiers.IsStatic) ?? PureConstructor(type);
        return new NewExpression(Node(), type, [], constructor, [], []);
    }
}