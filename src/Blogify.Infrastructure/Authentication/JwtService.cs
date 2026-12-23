using System.Net.Http.Json;
using Blogify.Application.Abstractions.Authentication;
using Blogify.Domain.Abstractions;
using Blogify.Infrastructure.Authentication.Models;
using Microsoft.Extensions.Options;

namespace Blogify.Infrastructure.Authentication;

internal sealed class JwtService(HttpClient httpClient, IOptions<KeycloakOptions> keycloakOptions)
    : IJwtService
{
    private static readonly Error AuthenticationFailed = new(
        "Keycloak.AuthenticationFailed",
        "Failed to acquire access token due to authentication failure",
        ErrorType.AuthenticationFailed);

    private static readonly Error Unavailable = new(
        "Keycloak.Unavailable",
        "The identity provider could not process the request",
        ErrorType.Unavailable);

    private readonly KeycloakOptions _keycloakOptions = keycloakOptions.Value;

    public async Task<Result<string>> GetAccessTokenAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var authRequestParameters = new KeyValuePair<string, string>[]
            {
                new("client_id", _keycloakOptions.AuthClientId),
                new("client_secret", _keycloakOptions.AuthClientSecret),
                new("scope", "openid email"),
                new("grant_type", "password"),
                new("username", email),
                new("password", password)
            };

            using var authorizationRequestContent = new FormUrlEncodedContent(authRequestParameters);

            using var response = await httpClient.PostAsync(
                _keycloakOptions.TokenUrl,
                authorizationRequestContent,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                // Only 400/401 are an answer about the credentials; anything else is a provider problem.
                return Result.Failure<string>(
                    response.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.Unauthorized
                        ? AuthenticationFailed
                        : Unavailable);
            }

            var authorizationToken = await response.Content.ReadFromJsonAsync<AuthorizationToken>(cancellationToken);

            return authorizationToken is null
                ? Result.Failure<string>(AuthenticationFailed)
                : Result.Success(authorizationToken.AccessToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or Polly.CircuitBreaker.BrokenCircuitException
                                  or Polly.Timeout.TimeoutRejectedException)
        {
            return Result.Failure<string>(Unavailable);
        }
    }
}