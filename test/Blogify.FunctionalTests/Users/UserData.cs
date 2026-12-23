using Blogify.Api.Controllers.Users;

namespace Blogify.FunctionalTests.Users;

internal static class UserData
{
    public static RegisterUserRequest RegisterTestUserRequest = new("test@test.com", "test", "test", "Passw0rd-12345");
    public static RegisterUserRequest RegularUserRequest = new("regular@test.com", "regular", "user", "Passw0rd-12345");
}