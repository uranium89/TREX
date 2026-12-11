using System.Globalization;

namespace Trex.Domain.Scope;

/// <summary>Inclusive TCP/UDP port range. A null range on a rule means all ports.</summary>
public readonly record struct PortRange
{
    private PortRange(int from, int to)
    {
        From = from;
        To = to;
    }

    public int From { get; }

    public int To { get; }

    public static PortRange Create(int from, int to)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(from, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(from, 65535);
        ArgumentOutOfRangeException.ThrowIfLessThan(to, from);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(to, 65535);
        return new PortRange(from, to);
    }

    public bool Contains(int port) => port >= From && port <= To;

    public override string ToString() =>
        From == To
            ? From.ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{From}-{To}");
}