using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Trex.Domain.Graph;

/// <summary>
/// Deterministic identifiers owned by application code. Models never choose asset or graph ids.
/// </summary>
public static class GraphIdentity
{
    public static Guid Create(params string[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);

        var builder = new StringBuilder();
        foreach (var part in parts)
        {
            var value = part ?? string.Empty;
            builder.Append(value.Length.ToString(CultureInfo.InvariantCulture));
            builder.Append(':');
            builder.Append(value);
            builder.Append('\n');
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return new Guid(hash.AsSpan(0, 16));
    }
}