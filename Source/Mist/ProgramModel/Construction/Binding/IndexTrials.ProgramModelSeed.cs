using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IIndexProbe
{
    IndexReadings Readings { get; }
    bool Selected { get; }
    bool Ambiguous { get; }
    IMistType? Parameter { get; }
    bool ConvertsTo(IMistType parameter);
    bool HoldsPartToMore();
    bool IsIndex { get; }
    bool IsRange { get; }
    bool MissingConstructor { get; }
    bool HasArguments { get; }
}

internal interface IIndexSite
{
    ExpressionNode Syntax { get; }
    IndexReadings Readings { get; }
    IMistType? Enclosing { get; }
    bool TargetFailed { get; }
    IMistType? Sole { get; }
    bool HasIndexers { get; }
    bool IsTuple { get; }
    bool IsLiteral { get; }
    bool FlagsTarget { get; }
    void BindTuple();
    void WithoutFlagsTarget();
    void BindEnclosing(IndexReadings? replay);
    void BindAgainst(IMistType? parameter);
    IIndexProbe? Trial(bool targeted);
    IIndexProbe? Against(IMistType parameter);
    bool Defer();
    IMistType? SelectReachable();
    void Keep(IMistType parameter);
    IMistType? Chosen { get; }
    bool Withhold();
    bool MisfitsLambda();
    bool BindFlags();
    bool Withheld { get; }
    void RequestFlags();
    void Retry();
}

internal interface IIndexReselection
{
    void Withhold();
    void ReadFlags();
}

internal static class IndexTrials
{
    public static void Bind(IIndexSite site)
    {
        if(site.IsTuple)
        {
            site.BindTuple();
            return;
        }

        if(site.IsLiteral && site.FlagsTarget)
        {
            site.WithoutFlagsTarget();
            return;
        }

        var parameter = site.Sole;
        if(site.Enclosing is IMistType enclosing && !ReferenceEquals(enclosing, parameter))
        {
            var known = site.Readings.Known(site.Syntax, enclosing);
            IndexReadings? replay = null;
            if(known is null)
            {
                replay = Positional(site, parameter);
            }

            var stands = known ?? (replay is not null);
            site.Readings.Made(site.Syntax, enclosing, stands);
            if(stands)
            {
                site.BindEnclosing(replay);
                return;
            }
        }

        if(parameter is null)
        {
            var wanted = site.Withhold();
            if(site.Chosen is null || (wanted && site.MisfitsLambda()))
            {
                if(site.BindFlags())
                {
                    return;
                }

                if(wanted)
                {
                    if(site.Withheld)
                    {
                        site.RequestFlags();
                    }
                    else
                    {
                        site.Retry();
                    }
                }
            }

            parameter = site.Chosen;
        }

        var unchosen = parameter is null && (site.Enclosing is not null || site.TargetFailed);
        if(unchosen || (parameter is not null && HoldsSwitch(site.Syntax)))
        {
            if(site.Trial(false) is IIndexProbe alone)
            {
                if(alone.IsIndex || alone.IsRange)
                {
                    site.BindAgainst(null);
                    return;
                }

                if(unchosen && site.HasIndexers)
                {
                    if(!alone.Selected && !alone.Ambiguous)
                    {
                        site.BindEnclosing(null);
                        return;
                    }

                    if(HoldsSwitch(site.Syntax))
                    {
                        parameter = alone.Parameter;
                    }
                }
            }
            else if(unchosen)
            {
                site.BindEnclosing(null);
                return;
            }
        }

        site.BindAgainst(parameter);
    }

    private static IndexReadings? Positional(IIndexSite site, IMistType? sole)
    {
        if(site.HasIndexers && site.Trial(true) is IIndexProbe trial
            && trial.Parameter is IMistType parameter && trial.ConvertsTo(parameter))
        {
            if(!trial.HoldsPartToMore() || (sole is IMistType alternative && site.Against(alternative) is null))
            {
                return trial.Readings;
            }
        }

        return null;
    }

    public static bool ChecksDestination(bool arm, bool result, bool element, bool targeted)
    {
        return arm || result || (element && targeted);
    }

    public static bool UseDeclared(int reachable)
    {
        return reachable == 0;
    }

    public static bool TryEach(IIndexSite site)
    {
        if(!site.HasIndexers || !site.Defer() || Taken(site, false) || (site.Enclosing is not null && Taken(site, true)))
        {
            return false;
        }

        if(site.SelectReachable() is IMistType parameter)
        {
            if(site.Against(parameter) is IIndexProbe trial && trial.MissingConstructor && trial.HasArguments)
            {
                return false;
            }

            site.Keep(parameter);
            return true;
        }

        return false;
    }

    private static bool Taken(IIndexSite site, bool targeted)
    {
        return site.Trial(targeted) is IIndexProbe trial && trial.Selected;
    }

    public static void Reselect(bool readsFlags, IIndexReselection selection)
    {
        if(readsFlags)
        {
            selection.ReadFlags();
        }
        else
        {
            selection.Withhold();
        }
    }

    private static bool HoldsSwitch(SyntaxNode node)
    {
        if(node is SwitchExpressionSuffixPostfixSuffixNode)
        {
            return true;
        }

        foreach(var child in node.Children())
        {
            if(child is not null && HoldsSwitch(child))
            {
                return true;
            }
        }

        return false;
    }
}