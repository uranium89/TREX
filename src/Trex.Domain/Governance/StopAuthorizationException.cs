namespace Trex.Domain.Governance;

/// <summary>Raised when an actor is not allowed to stop or clear work.</summary>
public sealed class StopAuthorizationException : Exception
{
    public StopAuthorizationException(string message)
        : base(message)
    {
    }
}