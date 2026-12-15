using System;
using System.Globalization;
using System.Reflection;
using Dalamud.Plugin.Services;

namespace Proteus.Services;

/// <summary>
/// An <see cref="IPluginLog"/> that hands each line, rendered, to an action, or drops it when there is none: the refit
/// IPC (<see cref="SingleRefit"/>) logs through an action, and the Studio's shoe and glove planning it shares
/// (<see cref="KeepEnds.StudioPlan"/>) through a plugin log. Positional holes (<c>{0}</c>, <c>{1:F1}</c>) are filled in;
/// a line that does not render goes as written. Public and unsealed, as <see cref="DispatchProxy"/> requires.
/// </summary>
public class ActionPluginLog : DispatchProxy
{
    private Action<string>? line;

    internal static IPluginLog To(Action<string>? line)
    {
        var log = Create<IPluginLog, ActionPluginLog>();
        ((ActionPluginLog)(object)log).line = line;
        return log;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (line != null && method != null && args != null && method.ReturnType == typeof(void)
            && Array.FindIndex(method.GetParameters(), p => p.Name == "messageTemplate") is var at and >= 0
            && args[at] is string template)
            line(Render(template, at + 1 < args.Length ? args[at + 1] as object?[] : null));
        return method?.ReturnType is { IsValueType: true } type && type != typeof(void) ? Activator.CreateInstance(type) : null;
    }

    private static string Render(string template, object?[]? values)
    {
        try
        {
            return values is { Length: > 0 } ? string.Format(CultureInfo.InvariantCulture, template, values) : template;
        }
        catch (FormatException)
        {
            return template;
        }
    }
}
