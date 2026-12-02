namespace FinWell.Domain;

/// <summary>Violation of a financial invariant or invalid domain input.</summary>
public sealed class DomainException(string message) : Exception(message);
