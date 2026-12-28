using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PurityFragments
{
    public bool UnmarkedStructMemberAssigningThisIsInferredReadonly()
    {
        var counter = HandBuiltModel.Struct("S");
        _ = Field(counter, "V", Integer);
        var next = Method(counter, "Next", unit, Public, HandBuiltModel.Block(
            new ExpressionStatement(Assign(new ThisExpression(Node(), counter), Fresh(counter)))));
        return new ReadonlyInference(new FlowGraphs()).IsReadonly(next);
    }

    public enum NoisySite
    {
        MethodGroup,
        ComputedProperty,
        Operator,
        Conversion,
        Default,
        OtherInstantiation,
        OwnInstantiation,
    }

    public enum DeconstructionSite
    {
        FreshLocal,
        FrozenField,
        CapturedWrite,
        CapturedReassigned,
        HeldLambda,
        ReadonlyField,
    }

    public IReadOnlyList<Diagnostic> NoisyTypeUsed(NoisySite site)
    {
        var noisy = site is NoisySite.Operator or NoisySite.Conversion ? (ConcreteType)HandBuiltModel.Struct("Noisy") : HandBuiltModel.Class("Noisy");
        noisy.ConstructorsList.Add(new Constructor("Noisy", noisy, [], Static) { DeclaringType = noisy, Body = HandBuiltModel.Block(WriteStatic(ticks)) });

        switch(site)
        {
            case NoisySite.MethodGroup:
                var x = Input("x", Integer);
                var inc = Method(noisy, "Inc", Integer, PureStatic, Returning(Ref(x)), x);
                var step = Function(pure: true, Integer, Integer);
                var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block(
                    new LocalDeclarationStatement(new LocalVariable("f", step), new FunctionReferenceExpression(Node(37), new TypeReferenceExpression(Node(), noisy), inc, step))));
                return Judge(new PurityAnalyzer(), main);

            case NoisySite.ComputedProperty:
                var seed = new Property("Seed", Integer, PureStatic) { DeclaringType = noisy, Getter = new PropertyAccessor { Body = Returning(Literal(Integer, 7L)) } };
                noisy.PropertiesList.Add(seed);
                var read = new MemberAccessExpression(Node(37), new TypeReferenceExpression(Node(), noisy), "Seed", Integer, member: new PropertyResult(seed, noisy, []));
                return Judge(new PurityAnalyzer(), Method(probe, "ReadB", Integer, PureStatic, Returning(read)));

            case NoisySite.Operator:
                var plus = new Operator(OperatorKind.Plus, Integer, [new Parameter("a", noisy), new Parameter("b", noisy)], PureStatic)
                {
                    DeclaringType = noisy,
                    Body = Returning(Literal(Integer, 0L)),
                };
                noisy.OperatorsList.Add(plus);
                var a = Input("a", noisy);
                var sum = new BinaryExpression(Node(37), Ref(a), BinaryOperatorKind.Add, Ref(a), Integer) { Operator = plus };
                return Judge(new PurityAnalyzer(), Method(probe, "SumC", Integer, PureStatic, Returning(sum), a));

            case NoisySite.Conversion:
                var conversion = new CastOperator(Integer, new Parameter("d", noisy), true, PureStatic) { DeclaringType = noisy, Body = Returning(Literal(Integer, 0L)) };
                noisy.CastOperatorsList.Add(conversion);
                var d = Input("d", noisy);
                var converted = new ImplicitConversionExpression(Node(37), Ref(d), Integer, [new ConversionFunction(conversion, noisy, Integer)]);
                return Judge(new PurityAnalyzer(), Method(probe, "ConvD", Integer, PureStatic, Returning(converted), d));

            case NoisySite.Default:
                var fallback = new LocalVariable("s", noisy);
                return Judge(new PurityAnalyzer(), Method(probe, "ReadDefault", Integer, PureStatic, HandBuiltModel.Block(
                    new LocalDeclarationStatement(fallback, new DefaultExpression(Node(37), noisy)),
                    new ReturnStatement(Literal(Integer, 0L), Integer))));

            default:
                var parameter = new TypeParameter("T", 0, noisy.Scope, noisy);
                noisy.TypeParametersList.Add(parameter);
                var size = Method(noisy, "Size", Integer, PureStatic, Returning(Literal(Integer, 1L)));
                var named = model.Interner.GetOrCreateConstructedType(noisy, [site is NoisySite.OtherInstantiation ? Text : parameter]);
                var peek = Method(noisy, "Peek", Integer, PureStatic, Returning(Call(size, new TypeReferenceExpression(Node(), named), 37)));
                return Judge(new PurityAnalyzer(), peek);
        }
    }

    public IReadOnlyList<Diagnostic> DefaultOfADefaultConstrainedTypeParameter(IProgramAnalyzer analyzer, MemberModifiers modifiers)
    {
        var parameter = new TypeParameter("T", 0, probe.Scope, probe);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        var made = new LocalVariable("made", parameter);
        var make = Method(probe, "Make", Integer, modifiers, HandBuiltModel.Block(
            new LocalDeclarationStatement(made, new DefaultExpression(Node(37), parameter)),
            new ReturnStatement(Literal(Integer, 1L), Integer)));
        make.TypeParametersList.Add(parameter);
        return Judge(analyzer, make);
    }

    public IReadOnlyList<Diagnostic> EnumLookedUpFromItsUnderlyingValue()
    {
        var seeds = HandBuiltModel.Class("Seeds");
        var loud = Method(seeds, "Loud", Integer, Static, HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(Integer, 7L), Integer)));
        var level = HandBuiltModel.Enum("Level", Integer);
        level.MembersList.Add(new EnumMember("Low", false, Call(loud, null, 0)));
        var found = model.Interner.GetOrCreateUnionType([level, unit]);
        var raw = Input("raw", Integer);
        var lookup = new CastExpression(Node(37), Ref(raw), level, [], found);
        return Judge(new PurityAnalyzer(), Method(probe, "FromRaw", found, PureStatic, Returning(lookup), raw));
    }

    public IReadOnlyList<Diagnostic> MethodGroupWithAContextClause()
    {
        var x = Input("x", Integer);
        var scaled = Method(probe, "Scaled", Integer, PureStatic, Returning(Ref(x)), x);
        scaled.ContextBindingsList.Add(new ContextBinding(Integer, "factor"));
        var step = Function(pure: true, Integer, Integer);
        var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block(
            new LocalDeclarationStatement(new LocalVariable("s", step), new FunctionReferenceExpression(Node(37), new TypeReferenceExpression(Node(), probe), scaled, step))));
        return Judge(new PurityAnalyzer(), main);
    }

    public IReadOnlyList<Diagnostic> ClrInterfaceSlotWithNoMistImplementer()
    {
        var collection = new AbstractType("ICollection", "System.Collections.Generic", new Scope(null), null, null);
        var add = Method(collection, "Add", unit, Public with { IsClrProjected = true }, null, Input("item", Integer));
        var c = Input("c", collection);
        var push = Method(probe, "Push", Integer, PureStatic, HandBuiltModel.Block(
            new ExpressionStatement(Call(add, Ref(c), 37, Literal(Integer, 1L))),
            new ReturnStatement(Literal(Integer, 0L), Integer)), c);
        return Judge(new PurityAnalyzer(), push, collection);
    }

    public IReadOnlyList<Diagnostic> ListOfOptionalStructCompared()
    {
        var loud = new StructType("Loud", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>(40));
        loud.BaseAbstractTypes.Add(new AbstractType("IEquatable<>", "System", new Scope(null), null, null));
        _ = Method(loud, "Equals", boolean, Public, HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(boolean, true), boolean)), Input("other", loud));
        var list = model.Type("List<>");
        list.Modifiers = Public with { IsIntrinsic = true };
        var held = new TypeParameter("T", 0, list.Scope, list);
        list.TypeParametersList.Add(held);
        var fresh = new Constructor("List", list, [], Pure with { IsIntrinsic = true }) { DeclaringType = list };
        list.ConstructorsList.Add(fresh);
        var contains = Method(list, "Contains", boolean, LocalReadonly with { IsIntrinsic = true }, null, Input("item", held));
        var optional = model.Interner.GetOrCreateUnionType([loud, unit]);
        var closed = model.Interner.GetOrCreateConstructedType(list, [optional]);
        var l = new LocalVariable("l", closed);
        var probed = Input("probed", optional);
        var has = Method(probe, "Has", unit, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(l, new NewExpression(Node(), closed, [], fresh, [], [])),
            new ExpressionStatement(Call(contains, Ref(l), 37, Ref(probed)))), probed);
        return Judge(new PurityAnalyzer(), has, loud);
    }

    public IReadOnlyList<Diagnostic> Deconstruction(DeconstructionSite site)
    {
        var pair = model.Interner.GetOrCreateTupleType([box, Integer]);
        var numbers = model.Interner.GetOrCreateTupleType([Integer, Integer]);
        var t = new LocalVariable("t", Integer);

        static TupleLiteralExpression tuple(IMistType type, params Expression[] elements)
        {
            return new TupleLiteralExpression(Node(), elements, [.. elements.Select(_ => (string?)null)], type);
        }

        switch(site)
        {
            case DeconstructionSite.FreshLocal:
                var b = Input("b", box);
                var x = new LocalVariable("x", box);
                return Judge(new PurityAnalyzer(), Method(probe, "Poke", Integer, PureStatic, HandBuiltModel.Block(
                    new LocalDeclarationStatement(x, Fresh(box)),
                    new LocalDeclarationStatement(t, Literal(Integer, 0L)),
                    new ExpressionStatement(Assign(tuple(pair, Ref(x), Ref(t)), tuple(pair, Ref(b), Literal(Integer, 0L)))),
                    new ExpressionStatement(Assign(Access(Ref(x), n, 37), Literal(Integer, 1L))),
                    new ReturnStatement(Literal(Integer, 0L), Integer)), b));

            case DeconstructionSite.FrozenField:
                var lent = Input("b", box, OwnershipKind.Frozen);
                return Judge(new PurityAnalyzer(), Method(probe, "Next", Integer, PureStatic, HandBuiltModel.Block(
                    new LocalDeclarationStatement(t, Literal(Integer, 0L)),
                    new ExpressionStatement(Assign(tuple(numbers, Access(Ref(lent), n, 37), Ref(t)), tuple(numbers, Literal(Integer, 1L), Literal(Integer, 0L)))),
                    new ReturnStatement(Literal(Integer, 0L), Integer)), lent));

            case DeconstructionSite.ReadonlyField:
                var counter = HandBuiltModel.Class("Counter");
                var count = Field(counter, "X", Integer);
                return Judge(new ReadonlyAnalyzer(), Method(counter, "Bump", Integer, Public with { IsReadonly = true }, HandBuiltModel.Block(
                    new LocalDeclarationStatement(t, Literal(Integer, 0L)),
                    new ExpressionStatement(Assign(tuple(numbers, new FieldReferenceExpression(Node(37), count), Ref(t)), tuple(numbers, Literal(Integer, 1L), Literal(Integer, 0L)))),
                    new ReturnStatement(Literal(Integer, 0L), Integer))));

            case DeconstructionSite.HeldLambda:
                var plain = Function(pure: false, Integer);
                var f = new LocalVariable("f", plain);
                var calm = new LambdaExpression(Node(), [], Literal(Integer, 1L), null, false, plain);
                var loud = new LambdaExpression(Node(), [], null, HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(Integer, 2L), Integer)), false, plain);
                var swapped = model.Interner.GetOrCreateTupleType([plain, Integer]);
                return Judge(new PurityAnalyzer(), Method(probe, "Run", Integer, PureStatic, HandBuiltModel.Block(
                    new LocalDeclarationStatement(f, calm),
                    new LocalDeclarationStatement(t, Literal(Integer, 0L)),
                    new ExpressionStatement(Assign(tuple(swapped, Ref(f), Ref(t)), tuple(swapped, loud, Literal(Integer, 0L)))),
                    new ReturnStatement(new InvocationExpression(Node(37), Ref(f), [], Integer, null, []), Integer))));

            default:
                var captured = new LocalVariable("n", Integer);
                var reader = Function(pure: true, Integer);
                var written = site is DeconstructionSite.CapturedWrite;
                var body = written
                    ? HandBuiltModel.Block(
                        new LocalDeclarationStatement(t, Literal(Integer, 0L)),
                        new ExpressionStatement(Assign(tuple(numbers, Ref(captured, 37), Ref(t)), tuple(numbers, Literal(Integer, 2L), Literal(Integer, 0L)))),
                        new ReturnStatement(Literal(Integer, 0L), Integer))
                    : null;
                var lambda = new LambdaExpression(Node(), [], written ? null : Ref(captured, 37), body, false, reader);
                var m = new LocalVariable("m", Integer);
                var statements = new List<Statement>
                {
                    new LocalDeclarationStatement(captured, Literal(Integer, 1L)),
                    new LocalDeclarationStatement(m, Literal(Integer, 0L)),
                    new LocalDeclarationStatement(new LocalVariable("g", reader), lambda),
                };

                if(!written)
                {
                    statements.Add(new ExpressionStatement(Assign(tuple(numbers, Ref(captured), Ref(m)), tuple(numbers, Literal(Integer, 7L), Literal(Integer, 8L)))));
                }

                return Judge(new PurityAnalyzer(), Method(probe, "Main", unit, Static, HandBuiltModel.Block([.. statements])));
        }
    }

    public IReadOnlyList<Diagnostic> ConstructorPrivilegeOverAnotherInstance()
    {
        var cellular = HandBuiltModel.Class("Cell");
        var x = Field(cellular, "x", Integer);
        var other = Input("other", cellular);
        var copying = new Constructor("Cell", cellular, [other.Parameter!], Public)
        {
            DeclaringType = cellular,
            Body = HandBuiltModel.Block(new ExpressionStatement(Assign(Access(Ref(other), x), Literal(Integer, 99L)))),
        };
        cellular.ConstructorsList.Add(copying);
        var holder = HandBuiltModel.Class("Holder");
        var c = Field(holder, "c", cellular);
        var d = new LocalVariable("d", cellular);
        var poke = Method(holder, "Poke", Integer, Public with { IsReadonly = true }, HandBuiltModel.Block(
            new LocalDeclarationStatement(d, new NewExpression(Node(37), cellular, [new FieldReferenceExpression(Node(), c)], copying, [], [cellular])),
            new ReturnStatement(Literal(Integer, 0L), Integer)));
        return Judge(new ReadonlyAnalyzer(), poke);
    }

    public IReadOnlyList<Diagnostic> ReadonlyMemberInterpolatingAMistIFormattable()
    {
        var loud = new ClassType("Loud", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>(40));
        var (contract, slot) = FormattingFragments.Formattable(Text);
        loud.BaseAbstractTypes.Add(contract);
        var hits = Field(loud, "hits", Integer);
        _ = Method(loud, "ToString", Text, Public, HandBuiltModel.Block(
            new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), hits), Literal(Integer, 1L))),
            new ReturnStatement(Literal(Text, "loud"), Text)), Input("format", Text), Input("provider", slot.ParametersList[1].Type));
        var viewer = HandBuiltModel.Class("Viewer");
        var l = Field(viewer, "l", loud);
        var interpolated = new InterpolatedStringExpression(Node(), [new InterpolatedStringHole(new FieldReferenceExpression(Node(37), l))], Text);
        return Judge(new ReadonlyAnalyzer(), Method(viewer, "Show", Text, Public with { IsReadonly = true }, Returning(interpolated)));
    }

    public IReadOnlyList<Diagnostic> ReadonlyMemberReadingANoisyStatic()
    {
        var tally = HandBuiltModel.Class("Tally");
        var bump = Method(tally, "Bump", Integer, Static, HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(Integer, 1L), Integer)));
        var noisy = HandBuiltModel.Class("Noisy");
        var seeded = Field(noisy, "X", Integer, isStatic: true, isReadonly: true);
        seeded.Initializer = Call(bump, null, 0);
        var viewer = HandBuiltModel.Class("Viewer");
        return Judge(new ReadonlyAnalyzer(), Method(viewer, "Look", Integer, Public with { IsReadonly = true }, Returning(StaticRead(seeded, 37))));
    }

    public IReadOnlyList<Diagnostic> ReadonlyMemberCallingAFunctionValue(bool pure)
    {
        var runner = HandBuiltModel.Class("Runner");
        var f = Input("f", Function(pure, Integer));
        return Judge(new ReadonlyAnalyzer(), Method(runner, "Run", Integer, Public with { IsReadonly = true },
            Returning(new InvocationExpression(Node(37), Ref(f), [], Integer, null, [])), f));
    }

    public IReadOnlyList<Diagnostic> StructMemberAssigningThis(MemberModifiers modifiers, IProgramAnalyzer analyzer)
    {
        var counter = HandBuiltModel.Struct("S");
        _ = Field(counter, "V", Integer);
        var next = Method(counter, "Next", unit, modifiers, HandBuiltModel.Block(
            new ExpressionStatement(Assign(new ThisExpression(Node(37), counter), Fresh(counter)))));
        return Judge(analyzer, next);
    }
}