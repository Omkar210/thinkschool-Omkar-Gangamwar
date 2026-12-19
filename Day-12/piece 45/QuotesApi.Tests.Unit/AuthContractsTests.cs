using System.Text.Json;
using FluentAssertions;
using QuotesApi.Contracts;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// The JSON names of the auth contracts are part of the API (OAuth 2 / RFC 6749 snake_case).
/// Serialized with the same Web defaults ASP.NET Core minimal APIs use.
/// </summary>
public class AuthContractsTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public void LoginResponse_Serialized_UsesSnakeCaseNames()
    {
        var response = new LoginResponse("access", "refresh", 900);

        JsonElement json = JsonSerializer.SerializeToElement(response, Web);

        json.GetProperty("access_token").GetString().Should().Be("access");
        json.GetProperty("refresh_token").GetString().Should().Be("refresh");
        json.GetProperty("expires_in").GetInt32().Should().Be(900);
    }

    [Fact]
    public void RefreshRequest_DeserializedFromSnakeCase_ReadsTheToken()
    {
        const string body = """{ "refresh_token": "abc" }""";

        RefreshRequest? request = JsonSerializer.Deserialize<RefreshRequest>(body, Web);

        request!.RefreshToken.Should().Be("abc");
    }

    [Fact]
    public void CreateCollectionRequest_WithOldOwnerIdField_IgnoresIt()
    {
        // Older clients still send ownerId; it must not break them, and it must not be used.
        const string body = """{ "name": "Favourites", "ownerId": "someone-else" }""";

        CreateCollectionRequest? request = JsonSerializer.Deserialize<CreateCollectionRequest>(body, Web);

        request!.Name.Should().Be("Favourites");
    }
}
