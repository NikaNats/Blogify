namespace Blogify.Application.Abstractions.Authentication;

/// <summary>
///     The identity provider refused the registration data itself (e.g. its password policy). The same request can
///     never succeed, so callers must treat this as a permanent failure rather than a transient one.
/// </summary>
public sealed class IdentityRejectedException(string message) : Exception(message);
