using Trex.Domain.Governance;

namespace Trex.Application.Governance;

/// <summary>
/// Action metadata supplied by the trusted tool registry, never by model output. The class
/// determines policy and approval requirements.
/// </summary>
public sealed record TrustedAction
{
    private TrustedAction(string name, ActionClass actionClass)
    {
        Name = name;
        Class = actionClass;
    }

    public string Name { get; }

    public ActionClass Class { get; }

    public static TrustedAction Create(string name, ActionClass actionClass)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name, nameof(name));
        if (!Enum.IsDefined(actionClass))
        {
            throw new ArgumentException("Unknown action class.", nameof(actionClass));
        }

        var trimmed = name.Trim();
        if (trimmed.Length > 200)
        {
            throw new ArgumentException("Action name is too long.", nameof(name));
        }

        return new TrustedAction(trimmed, actionClass);
    }
}